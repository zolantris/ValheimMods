import assert from "node:assert/strict";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { describe, it } from "vitest";
import {
  type AgentsInventory,
  buildEgpuCommandArgs,
  buildMagicPacket,
  checkAllAgentsStatus,
  collectWorkerCandidates,
  type DiscoveredOllamaWorker,
  discoverOllamaWorkers,
  formatStatusTable,
  isLocalEgpuEndpoint,
  loadAgentsConfig,
  loadAgentsModels,
  parseCliArgs,
  parseMacAddress,
  primeAgents,
  resolvePreferredModels,
  runDelegatedAiScript,
  runEgpuCommand,
  runWorkStealingPool,
  selectModelForWorker,
  sendWakeOnLan,
  unloadAgentsModels,
  waitForAgentOnline,
  wakeRemoteAgents,
} from "../ai-agents.ts";

describe("ai-agents inventory, health check, and Wake-on-LAN", () => {
  it("parses valid MAC addresses across common separators and rejects invalid ones", () => {
    assert.deepEqual(
      parseMacAddress("a4:fc:14:17:4a:83"),
      Buffer.from([0xa4, 0xfc, 0x14, 0x17, 0x4a, 0x83]),
    );
    assert.deepEqual(
      parseMacAddress("B0-82-E2-AE-3C-85"),
      Buffer.from([0xb0, 0x82, 0xe2, 0xae, 0x3c, 0x85]),
    );
    assert.throws(() => parseMacAddress("invalid-mac"), /Invalid MAC address/);
    assert.throws(
      () => parseMacAddress("aa:bb:cc:dd:ee"),
      /Invalid MAC address/,
    );
  });

  it("builds a valid 102-byte IEEE 802.3 Wake-on-LAN magic packet", () => {
    const packet = buildMagicPacket("aa:bb:cc:dd:ee:ff");
    assert.equal(packet.length, 102);
    assert.deepEqual(packet.subarray(0, 6), Buffer.alloc(6, 0xff));
    const expectedMac = Buffer.from([0xaa, 0xbb, 0xcc, 0xdd, 0xee, 0xff]);
    for (let i = 0; i < 16; i += 1) {
      assert.deepEqual(packet.subarray(6 + i * 6, 12 + i * 6), expectedMac);
    }
  });

  it("loads inventory config and applies default settings", () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "ai-agents-"));
    try {
      const cfgPath = path.join(tmpDir, "ai-agents.local.json");
      fs.writeFileSync(
        cfgPath,
        JSON.stringify({
          agents: [
            {
              endpoints: [{ name: "primary", url: "http://10.0.0.2:11434" }],
              host: "10.0.0.2",
              id: "node-a",
            },
          ],
        }),
        "utf8",
      );

      const loaded = loadAgentsConfig(cfgPath);
      assert.equal(loaded.defaults.wolPort, 9);
      assert.equal(loaded.defaults.healthPath, "/api/tags");
      assert.equal(loaded.agents.length, 1);
      assert.equal(loaded.agents[0].id, "node-a");
    } finally {
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });

  it("throws a clear message when inventory file does not exist", () => {
    const missing = path.join(os.tmpdir(), `missing-agents-${Date.now()}.json`);
    assert.throws(() => loadAgentsConfig(missing), /ai-agents\.example\.json/);
  });

  it("checks online, offline, HTTP error, and disabled agents", async () => {
    const inventory: AgentsInventory = {
      agents: [
        {
          endpoints: [
            { name: "primary", role: "primary", url: "http://10.0.0.1:11434/" },
          ],
          host: "10.0.0.1",
          id: "online-node",
          name: "Online Node",
        },
        {
          endpoints: [{ name: "primary", url: "http://10.0.0.2:11434" }],
          host: "10.0.0.2",
          id: "http-err-node",
        },
        {
          endpoints: [{ name: "primary", url: "http://10.0.0.3:11434" }],
          host: "10.0.0.3",
          id: "offline-node",
        },
        {
          enabled: false,
          endpoints: [{ name: "primary", url: "http://10.0.0.4:11434" }],
          host: "10.0.0.4",
          id: "disabled-node",
        },
      ],
      defaults: {
        broadcast: "10.255.255.255",
        healthPath: "/api/tags",
        healthTimeoutMs: 500,
        wolPort: 9,
      },
    };

    const mockFetch = async (input: string | URL | Request) => {
      const url = String(input);
      if (url.includes("10.0.0.1")) {
        return new Response(
          JSON.stringify({ models: [{ name: "a" }, { name: "b" }] }),
          {
            status: 200,
          },
        );
      }
      if (url.includes("10.0.0.2")) {
        return new Response("fail", { status: 503 });
      }
      throw new Error("ECONNREFUSED");
    };

    const results = await checkAllAgentsStatus(inventory, {
      fetchFn: mockFetch,
    });
    assert.equal(results.length, 4);
    assert.equal(results[0].online, true);
    assert.equal(results[0].endpoints[0].modelCount, 2);
    assert.equal(results[1].online, false);
    assert.equal(results[1].endpoints[0].error, "HTTP 503");
    assert.equal(results[2].online, false);
    assert.match(results[2].endpoints[0].error || "", /ECONNREFUSED/);
    assert.equal(results[3].enabled, false);
    assert.equal(results[3].online, false);

    const formatted = formatStatusTable(results);
    assert.match(formatted, /\[ONLINE\].*online-node/);
    assert.match(formatted, /\[OFFLINE\].*offline-node/);
    assert.match(formatted, /\[DISABLED\].*disabled-node/);
  });

  it("sends Wake-on-LAN packet using primary or fallback MAC", async () => {
    const sent: Array<{ port: number; broadcast: string; length: number }> = [];
    const sendFn = async (packet: Buffer, port: number, broadcast: string) => {
      sent.push({ broadcast, length: packet.length, port });
      return packet.length;
    };

    const agent = {
      endpoints: [],
      id: "mac-studio",
      name: "Mac Studio",
      wol: {
        broadcast: "100.255.255.255",
        enabled: true,
        fallbackMac: "be:90:10:88:70:df",
        mac: "a4:fc:14:17:4a:83",
        port: 9,
      },
    };
    const defaults = {
      broadcast: "255.255.255.255",
      healthPath: "/api/tags",
      healthTimeoutMs: 1000,
      wolPort: 9,
    };

    const primary = await sendWakeOnLan(agent, defaults, { sendFn });
    assert.equal(primary.mac, "a4:fc:14:17:4a:83");
    assert.equal(primary.bytesSent, 102);

    const fallback = await sendWakeOnLan(agent, defaults, {
      sendFn,
      useFallbackMac: true,
    });
    assert.equal(fallback.mac, "be:90:10:88:70:df");
    assert.equal(sent.length, 2);
  });

  it("sends Wake-on-LAN to both Ethernet (bound localAddress) and Wi-Fi targets and survives partial failure", async () => {
    const sent: Array<{
      port: number;
      broadcast: string;
      localAddress?: string;
      mac: string;
    }> = [];
    const sendFn = async (
      packet: Buffer,
      port: number,
      broadcast: string,
      localAddress?: string,
    ) => {
      const mac = [...packet.subarray(6, 12)]
        .map((b) => b.toString(16).padStart(2, "0"))
        .join(":");
      sent.push({ broadcast, localAddress, mac, port });
      return packet.length;
    };

    const agent = {
      endpoints: [],
      id: "mac-studio",
      name: "Mac Studio 64GB",
      wol: {
        broadcast: "10.10.10.255",
        enabled: true,
        fallbackMac: "be:90:10:88:70:df",
        localAddress: "10.10.10.20",
        mac: "a4:fc:14:17:4a:83",
        port: 9,
        targets: [
          {
            broadcast: "10.10.10.255",
            localAddress: "10.10.10.20",
            mac: "a4:fc:14:17:4a:83",
            name: "ethernet-10gbe",
            port: 9,
          },
          {
            broadcast: "100.255.255.255",
            mac: "be:90:10:88:70:df",
            name: "wifi",
            port: 9,
          },
        ],
      },
    };
    const defaults = {
      broadcast: "100.255.255.255",
      healthPath: "/api/tags",
      healthTimeoutMs: 1000,
      wolPort: 9,
    };

    const res = await sendWakeOnLan(agent, defaults, { sendFn });
    assert.equal(res.attempts?.length, 2);
    assert.deepEqual(sent, [
      {
        broadcast: "10.10.10.255",
        localAddress: "10.10.10.20",
        mac: "a4:fc:14:17:4a:83",
        port: 9,
      },
      {
        broadcast: "100.255.255.255",
        localAddress: undefined,
        mac: "be:90:10:88:70:df",
        port: 9,
      },
    ]);

    // If 10GbE bind fails on another machine, Wi-Fi packet still sends cleanly.
    const partialRes = await sendWakeOnLan(agent, defaults, {
      sendFn: async (packet, _port, _broadcast, localAddress) => {
        if (localAddress === "10.10.10.20") {
          throw new Error("EADDRNOTAVAIL");
        }
        return packet.length;
      },
    });
    assert.equal(partialRes.mac, "be:90:10:88:70:df");
    assert.equal(partialRes.attempts?.length, 1);
    assert.equal(partialRes.errors?.length, 1);
  });

  it("collects and deduplicates worker candidates across env, inventory, and local scan", () => {
    const inventory: AgentsInventory = {
      agents: [
        {
          endpoints: [
            { name: "primary", url: "http://100.13.37.62:11434/" },
            { name: "egpu", url: "http://100.13.37.62:11435" },
          ],
          id: "win-primary",
        },
        {
          endpoints: [{ name: "primary", url: "http://100.13.37.54:11434" }],
          id: "mac-studio",
        },
        {
          enabled: false,
          endpoints: [{ name: "primary", url: "http://100.13.37.99:11434" }],
          id: "disabled-box",
        },
      ],
      defaults: {
        broadcast: "100.255.255.255",
        healthPath: "/api/tags",
        healthTimeoutMs: 2000,
        wolPort: 9,
      },
    };

    const candidates = collectWorkerCandidates({
      env: {
        AI_OLLAMA_HOSTS: "http://100.13.37.54:11434, http://100.13.37.70:11434",
        OLLAMA_HOST: "100.13.37.62:11434",
      },
      inventory,
      localLanIps: ["100.13.37.62"],
      localPorts: [11434, 11435],
    });

    const urls = candidates.map((c) => c.url);
    assert.equal(new Set(urls).size, urls.length);
    assert.ok(urls.includes("http://100.13.37.62:11434"));
    assert.ok(urls.includes("http://100.13.37.62:11435"));
    assert.ok(urls.includes("http://100.13.37.54:11434"));
    assert.ok(urls.includes("http://100.13.37.70:11434"));
    assert.ok(!urls.includes("http://100.13.37.99:11434"));
  });

  it("discovers only online workers, sorts local before remote, and selects installed models", async () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "ai-discover-"));
    try {
      const cfgPath = path.join(tmpDir, "ai-agents.local.json");
      fs.writeFileSync(
        cfgPath,
        JSON.stringify({
          agents: [
            {
              endpoints: [
                { name: "primary", url: "http://100.13.37.54:11434" },
              ],
              id: "mac-studio",
              name: "Mac Studio 64GB",
            },
            {
              endpoints: [
                { name: "primary", url: "http://100.13.37.88:11434" },
              ],
              id: "offline-box",
              name: "Offline Box",
            },
          ],
          defaults: {
            broadcast: "100.255.255.255",
            healthPath: "/api/tags",
            healthTimeoutMs: 1000,
            wolPort: 9,
          },
        }),
        "utf8",
      );

      const mockFetch = async (input: string | URL | Request) => {
        const url = String(input);
        if (url === "http://100.13.37.62:11434/api/tags") {
          return new Response(
            JSON.stringify({ models: [{ name: "qwen2.5-coder:14b" }] }),
            { status: 200 },
          );
        }
        if (url === "http://100.13.37.54:11434/api/tags") {
          return new Response(
            JSON.stringify({
              models: [{ name: "qwen4:35b-a3b" }, { name: "qwen3-coder:30b" }],
            }),
            { status: 200 },
          );
        }
        throw new Error("ECONNREFUSED");
      };

      const workers = await discoverOllamaWorkers({
        configPath: cfgPath,
        env: {},
        fetchFn: mockFetch,
        localLanIps: ["100.13.37.62"],
        localPorts: [11434],
      });

      assert.equal(workers.length, 2);
      assert.equal(workers[0].isLocal, true);
      assert.equal(workers[0].url, "http://100.13.37.62:11434");
      assert.equal(workers[1].isLocal, false);
      assert.equal(workers[1].url, "http://100.13.37.54:11434");
      assert.equal(
        selectModelForWorker(workers[1], [
          "qwen2.5-coder:14b",
          "qwen3-coder:30b",
        ]),
        "qwen3-coder:30b",
      );
      assert.equal(
        selectModelForWorker(workers[1], ["missing-model"], "qwen4:35b-a3b"),
        "qwen4:35b-a3b",
      );
    } finally {
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });

  it("runs a work-stealing pool across N workers and fails over when a worker drops", async () => {
    const workers: DiscoveredOllamaWorker[] = [
      {
        id: "win-5080",
        isLocal: true,
        label: "RTX 5080",
        latencyMs: 10,
        maxConcurrency: 1,
        models: ["qwen2.5-coder:14b"],
        source: "local-scan",
        url: "http://100.13.37.62:11434",
      },
      {
        id: "mac-studio",
        isLocal: false,
        label: "Mac Studio",
        latencyMs: 30,
        maxConcurrency: 1,
        models: ["qwen3-coder:30b"],
        source: "inventory",
        url: "http://100.13.37.54:11434",
      },
    ];

    const failedIds: string[] = [];
    const pool = await runWorkStealingPool({
      execute: async (item, _idx, worker) => {
        if (worker.id === "mac-studio") {
          throw new Error("Connection reset by peer");
        }
        return `${worker.id}:${item}`;
      },
      items: ["a", "b", "c", "d"],
      onWorkerFailed: (w) => failedIds.push(w.id),
      workers,
    });

    assert.deepEqual(failedIds, ["mac-studio"]);
    assert.equal(pool.failedWorkers.length, 1);
    assert.equal(pool.failedIndices.length, 0);
    assert.deepEqual(
      pool.results.map((r) => r.value),
      ["win-5080:a", "win-5080:b", "win-5080:c", "win-5080:d"],
    );
  });

  it("reports loaded VRAM models from /api/ps in status output", async () => {
    const inventory: AgentsInventory = {
      agents: [
        {
          endpoints: [
            { name: "primary", role: "primary", url: "http://10.0.0.1:11434" },
          ],
          host: "10.0.0.1",
          id: "win-primary",
          name: "Windows Primary",
        },
      ],
      defaults: {
        broadcast: "10.255.255.255",
        healthPath: "/api/tags",
        healthTimeoutMs: 500,
        wolPort: 9,
      },
    };

    const mockFetch = async (input: string | URL | Request) => {
      const url = String(input);
      if (url.endsWith("/api/tags")) {
        return new Response(
          JSON.stringify({ models: [{ name: "qwen2.5-coder:14b" }] }),
          { status: 200 },
        );
      }
      if (url.endsWith("/api/ps")) {
        return new Response(
          JSON.stringify({
            models: [
              {
                name: "qwen2.5-coder:14b",
                size: 10 * 1024 ** 3,
                size_vram: 9.5 * 1024 ** 3,
              },
            ],
          }),
          { status: 200 },
        );
      }
      return new Response("not found", { status: 404 });
    };

    const statuses = await checkAllAgentsStatus(inventory, {
      fetchFn: mockFetch,
    });
    assert.equal(statuses[0].endpoints[0].loadedModels?.length, 1);
    assert.equal(
      statuses[0].endpoints[0].loadedModels?.[0].name,
      "qwen2.5-coder:14b",
    );
    const table = formatStatusTable(statuses);
    assert.match(table, /loaded: qwen2\.5-coder:14b 9\.5GB/);
  });

  it("waits for a waking agent to come online and handles timeout", async () => {
    const agent = {
      endpoints: [{ name: "primary", url: "http://10.0.0.5:11434" }],
      id: "mac-studio",
    };
    const defaults = {
      broadcast: "10.255.255.255",
      healthPath: "/api/tags",
      healthTimeoutMs: 500,
      wolPort: 9,
    };

    let attempts = 0;
    const onlineOnThird = await waitForAgentOnline(agent, defaults, {
      fetchFn: async (input) => {
        const url = String(input);
        if (url.endsWith("/api/ps")) {
          return new Response(JSON.stringify({ models: [] }), { status: 200 });
        }
        attempts += 1;
        if (attempts < 3) throw new Error("EHOSTUNREACH");
        return new Response(
          JSON.stringify({ models: [{ name: "qwen3:14b" }] }),
          {
            status: 200,
          },
        );
      },
      pollIntervalMs: 5,
      sleepFn: async () => {},
      timeoutMs: 5000,
    });
    assert.equal(onlineOnThird.online, true);
    assert.equal(attempts, 3);

    const timedOut = await waitForAgentOnline(agent, defaults, {
      fetchFn: async () => {
        throw new Error("ECONNREFUSED");
      },
      pollIntervalMs: 5,
      sleepFn: async () => {},
      timeoutMs: 0,
    });
    assert.equal(timedOut.online, false);
  });

  it("loads and unloads models across online endpoints", async () => {
    const inventory: AgentsInventory = {
      agents: [
        {
          endpoints: [
            {
              model: "qwen2.5-coder:14b",
              name: "primary",
              url: "http://10.0.0.1:11434",
            },
          ],
          id: "win-primary",
        },
        {
          endpoints: [{ name: "primary", url: "http://10.0.0.2:11434" }],
          id: "offline-peer",
        },
      ],
      defaults: {
        broadcast: "10.255.255.255",
        healthPath: "/api/tags",
        healthTimeoutMs: 500,
        wolPort: 9,
      },
    };

    const generatePayloads: Array<{
      url: string;
      body: Record<string, unknown>;
    }> = [];
    const mockFetch = async (
      input: string | URL | Request,
      init?: RequestInit,
    ) => {
      const url = String(input);
      if (url.includes("10.0.0.2")) throw new Error("ECONNREFUSED");
      if (url.endsWith("/api/tags")) {
        return new Response(
          JSON.stringify({
            models: [{ name: "qwen2.5-coder:14b" }, { name: "qwen3:8b" }],
          }),
          { status: 200 },
        );
      }
      if (url.endsWith("/api/ps")) {
        return new Response(
          JSON.stringify({
            models: [{ name: "qwen2.5-coder:14b", size_vram: 100 }],
          }),
          { status: 200 },
        );
      }
      if (url.endsWith("/api/generate")) {
        generatePayloads.push({
          body: JSON.parse(String(init?.body || "{}")) as Record<
            string,
            unknown
          >,
          url,
        });
        return new Response(JSON.stringify({ done: true }), { status: 200 });
      }
      return new Response("not found", { status: 404 });
    };

    const loaded = await loadAgentsModels(inventory, {
      fetchFn: mockFetch,
      keepAlive: "20m",
    });
    assert.equal(loaded.loaded.length, 1);
    assert.equal(loaded.loaded[0].ok, true);
    assert.equal(loaded.loaded[0].model, "qwen2.5-coder:14b");
    assert.equal(loaded.skipped.length, 1);
    assert.equal(generatePayloads[0].body.keep_alive, "20m");
    assert.equal(generatePayloads[0].body.prompt, "");

    const unloaded = await unloadAgentsModels(inventory, {
      fetchFn: mockFetch,
    });
    assert.equal(unloaded.unloaded.length, 1);
    assert.equal(unloaded.unloaded[0].ok, true);
    assert.equal(unloaded.unloaded[0].keepAlive, 0);
    assert.equal(generatePayloads[1].body.keep_alive, 0);
  });

  it("primes agents by starting offline local eGPU, waking sleeping remote agent, and preloading models", async () => {
    const inventory: AgentsInventory = {
      agents: [
        {
          endpoints: [
            {
              model: "qwen2.5-coder:14b",
              name: "primary",
              role: "primary",
              url: "http://100.13.37.62:11434",
            },
            {
              model: "qwen2.5-coder:14b",
              name: "secondary-egpu",
              role: "secondary",
              url: "http://100.13.37.62:11435",
            },
          ],
          host: "100.13.37.62",
          id: "win-primary",
          name: "Windows Primary",
        },
        {
          endpoints: [
            {
              model: "qwen3-coder:30b",
              name: "primary",
              role: "peer",
              url: "http://100.13.37.54:11434",
            },
          ],
          host: "100.13.37.54",
          id: "mac-studio",
          name: "Mac Studio",
          wol: {
            broadcast: "100.255.255.255",
            enabled: true,
            mac: "a4:fc:14:17:4a:83",
            port: 9,
          },
        },
      ],
      defaults: {
        broadcast: "100.255.255.255",
        healthPath: "/api/tags",
        healthTimeoutMs: 500,
        wolPort: 9,
      },
    };

    let egpuRunning = false;
    let macAwake = false;
    const egpuCalls: string[][] = [];
    const loadedUrls: string[] = [];

    const mockFetch = async (
      input: string | URL | Request,
      init?: RequestInit,
    ) => {
      const url = String(input);
      if (url.startsWith("http://100.13.37.62:11435") && !egpuRunning) {
        throw new Error("ECONNREFUSED");
      }
      if (url.startsWith("http://100.13.37.54:11434") && !macAwake) {
        throw new Error("EHOSTUNREACH");
      }
      if (url.endsWith("/api/tags")) {
        const models = url.includes("100.13.37.54")
          ? [{ name: "qwen3-coder:30b" }]
          : [{ name: "qwen2.5-coder:14b" }];
        return new Response(JSON.stringify({ models }), { status: 200 });
      }
      if (url.endsWith("/api/ps")) {
        return new Response(JSON.stringify({ models: [] }), { status: 200 });
      }
      if (url.endsWith("/api/generate")) {
        const body = JSON.parse(String(init?.body || "{}")) as {
          model?: string;
        };
        loadedUrls.push(`${url}#${body.model}`);
        return new Response(JSON.stringify({ done: true }), { status: 200 });
      }
      return new Response("not found", { status: 404 });
    };

    const summary = await primeAgents(inventory, {
      fetchFn: mockFetch,
      keepAlive: "15m",
      localLanIps: ["100.13.37.62"],
      pollIntervalMs: 5,
      runEgpuFn: (args) => {
        egpuCalls.push(args);
        egpuRunning = true;
        return { status: 0 };
      },
      sendFn: async (packet) => {
        macAwake = true;
        return packet.length;
      },
      sleepFn: async () => {},
      waitTimeoutMs: 5000,
    });

    assert.equal(summary.egpuStarted, true);
    assert.deepEqual(egpuCalls, [["start"]]);
    assert.equal(summary.woken.length, 1);
    assert.equal(summary.woken[0].id, "mac-studio");
    assert.equal(summary.offline.length, 0);
    assert.equal(summary.loaded.length, 3);
    assert.ok(summary.loaded.every((r) => r.ok));
    assert.equal(loadedUrls.length, 3);
    assert.ok(
      isLocalEgpuEndpoint(inventory.agents[0].endpoints[1], ["100.13.37.62"]),
    );
    assert.ok(
      !isLocalEgpuEndpoint(inventory.agents[1].endpoints[0], ["100.13.37.62"]),
    );
    assert.equal(
      resolvePreferredModels(inventory.agents[1].endpoints[0], "", {})[0],
      "qwen3-coder:30b",
    );
  });

  it("parses eGPU arguments across PowerShell and POSIX flag styles", () => {
    assert.deepEqual(buildEgpuCommandArgs([]), {
      action: "start",
      port: null,
      psArgs: [],
      statsArgs: [],
    });

    assert.deepEqual(
      buildEgpuCommandArgs([
        "-GpuFilter",
        "3090 Ti",
        "--port",
        "11436",
        "--flash-attention",
      ]),
      {
        action: "start",
        port: "11436",
        psArgs: ["-GpuFilter", "3090 Ti", "-Port", "11436", "-FlashAttention"],
        statsArgs: [],
      },
    );

    assert.deepEqual(buildEgpuCommandArgs(["status"]), {
      action: "status",
      port: null,
      psArgs: ["-Status"],
      statsArgs: [],
    });

    assert.deepEqual(buildEgpuCommandArgs(["-Stop", "-Port", "11435"]), {
      action: "stop",
      port: "11435",
      psArgs: ["-Port", "11435", "-Stop"],
      statsArgs: [],
    });

    assert.deepEqual(buildEgpuCommandArgs(["stats", "reset"]), {
      action: "stats",
      port: null,
      psArgs: [],
      statsArgs: ["reset"],
    });

    assert.equal(buildEgpuCommandArgs(["--help"]).action, "help");
    assert.throws(
      () => buildEgpuCommandArgs(["bogus"]),
      /Unknown egpu subcommand/,
    );
    assert.throws(() => buildEgpuCommandArgs(["--port"]), /Missing value/);
  });

  it("delegates egpu, stats, restart, and AI workflow commands via process runner", () => {
    const calls: Array<{ command: string; args: string[] }> = [];
    const runner = (command: string, args: string[]) => {
      calls.push({ args, command });
      return { status: 0 };
    };

    runEgpuCommand(["stats", "reset"], {
      baseDir: "C:/repo/scripts",
      platform: "win32",
      runProcess: runner,
    });
    assert.equal(calls[0].command, process.execPath);
    assert.match(calls[0].args[0], /ai-gpu-stats\.ts$/);
    assert.equal(calls[0].args[1], "reset");

    calls.length = 0;
    runEgpuCommand(["restart", "-Port", "11435", "-Backend", "cuda"], {
      baseDir: "C:/repo/scripts",
      platform: "win32",
      runProcess: runner,
    });
    assert.equal(calls.length, 2);
    assert.equal(calls[0].command, "powershell");
    assert.ok(calls[0].args.includes("-Stop"));
    assert.ok(calls[0].args.includes("-Port"));
    assert.ok(calls[1].args.includes("-Backend"));
    assert.ok(!calls[1].args.includes("-Stop"));

    assert.throws(
      () =>
        runEgpuCommand(["status"], {
          baseDir: "/repo/scripts",
          platform: "linux",
          runProcess: runner,
        }),
      /only supported on Windows/,
    );

    calls.length = 0;
    runDelegatedAiScript("commit", ["--verbose"], {
      baseDir: "C:/repo/scripts",
      runProcess: runner,
    });
    assert.match(calls[0].args[0], /ai-commit-msg\.ts$/);
    assert.deepEqual(calls[0].args.slice(1), ["--verbose", "--commit"]);

    calls.length = 0;
    runDelegatedAiScript("commit", ["--dry-run", "--verbose"], {
      baseDir: "C:/repo/scripts",
      runProcess: runner,
    });
    assert.deepEqual(calls[0].args.slice(1), ["--verbose"]);

    calls.length = 0;
    runDelegatedAiScript("pr", ["--draft", "--dry-run"], {
      baseDir: "C:/repo/scripts",
      runProcess: runner,
    });
    assert.match(calls[0].args[0], /create-pr\.ts$/);
    assert.deepEqual(calls[0].args.slice(1), ["--draft", "--dry-run"]);
  });

  it("parses unified ai CLI arguments for lifecycle and delegated commands", () => {
    const primeArgs = parseCliArgs([
      "prime",
      "mac-studio",
      "--model",
      "qwen3-coder:30b",
      "--keep-alive",
      "30m",
      "--no-egpu",
      "--timeout",
      "45",
    ]);
    assert.equal(primeArgs.command, "prime");
    assert.equal(primeArgs.target, "mac-studio");
    assert.equal(primeArgs.model, "qwen3-coder:30b");
    assert.equal(primeArgs.keepAlive, "30m");
    assert.equal(primeArgs.startEgpu, false);
    assert.equal(primeArgs.timeoutSec, 45);

    const wakeArgs = parseCliArgs(["wake", "all", "--wait", "--fallback-mac"]);
    assert.equal(wakeArgs.command, "wake");
    assert.equal(wakeArgs.target, "all");
    assert.equal(wakeArgs.wait, true);
    assert.equal(wakeArgs.fallbackMac, true);

    const wakeAllFlag = parseCliArgs(["wake", "--all"]);
    assert.equal(wakeAllFlag.command, "wake");
    assert.equal(wakeAllFlag.target, "all");

    const egpuArgs = parseCliArgs(["egpu", "status", "-Port", "11435"]);
    assert.equal(egpuArgs.command, "egpu");
    assert.deepEqual(egpuArgs.passthroughArgs, ["status", "-Port", "11435"]);

    const commitArgs = parseCliArgs(["c", "--dry-run"]);
    assert.equal(commitArgs.command, "commit");
    assert.deepEqual(commitArgs.passthroughArgs, ["--dry-run"]);
  });

  it("propagates endpoint MoE metadata and deduplicates dual-NIC aliases on the same agent/port/role", async () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "ai-dedupe-"));
    try {
      const cfgPath = path.join(tmpDir, "ai-agents.local.json");
      fs.writeFileSync(
        cfgPath,
        JSON.stringify({
          agents: [
            {
              endpoints: [
                {
                  model: "gpt-oss:20b",
                  name: "primary",
                  preferredModels: ["gpt-oss:20b", "gemma4:12b"],
                  role: "primary",
                  url: "http://100.13.37.62:11434",
                  vramGb: 16,
                },
                {
                  model: "qwen3.6:35b-a3b",
                  name: "secondary-egpu",
                  preferredModels: ["qwen3.6:35b-a3b", "qwen3-coder:30b"],
                  role: "secondary",
                  url: "http://100.13.37.62:11435",
                  vramGb: 24,
                },
              ],
              id: "win-primary",
              name: "Windows Primary",
            },
            {
              endpoints: [
                {
                  model: "qwen4:35b-a3b",
                  name: "ethernet",
                  preferredModels: ["qwen4:35b-a3b", "qwen3-coder-next"],
                  role: "peer",
                  unifiedMemory: true,
                  url: "http://100.13.37.236:11434",
                  vramGb: 48,
                },
                {
                  model: "qwen4:35b-a3b",
                  name: "wifi",
                  preferredModels: ["qwen4:35b-a3b", "qwen3-coder-next"],
                  role: "peer",
                  unifiedMemory: true,
                  url: "http://100.13.37.54:11434",
                  vramGb: 48,
                },
              ],
              id: "mac-studio",
              name: "Mac Studio 64GB",
            },
          ],
          defaults: {
            broadcast: "100.255.255.255",
            healthPath: "/api/tags",
            healthTimeoutMs: 500,
            wolPort: 9,
          },
        }),
        "utf8",
      );

      const mockFetch = async (input: string | URL | Request) => {
        const url = String(input);
        if (url.includes("100.13.37.62:11434")) {
          return new Response(
            JSON.stringify({ models: [{ name: "gpt-oss:20b" }] }),
            { status: 200 },
          );
        }
        if (url.includes("100.13.37.62:11435")) {
          return new Response(
            JSON.stringify({ models: [{ name: "qwen3-coder:30b" }] }),
            { status: 200 },
          );
        }
        if (
          url.includes("100.13.37.236:11434") ||
          url.includes("100.13.37.54:11434")
        ) {
          return new Response(
            JSON.stringify({
              models: [{ name: "qwen4:35b-a3b" }, { name: "qwen3-coder:30b" }],
            }),
            { status: 200 },
          );
        }
        throw new Error("ECONNREFUSED");
      };

      const workers = await discoverOllamaWorkers({
        configPath: cfgPath,
        env: {},
        fetchFn: mockFetch,
        localLanIps: ["100.13.37.62"],
        localPorts: [],
      });

      assert.equal(workers.length, 3);
      const macWorkers = workers.filter((w) => w.agentId === "mac-studio");
      assert.equal(macWorkers.length, 1);
      assert.equal(macWorkers[0].configuredModel, "qwen4:35b-a3b");
      assert.deepEqual(macWorkers[0].preferredModels, [
        "qwen4:35b-a3b",
        "qwen3-coder-next",
      ]);
      assert.equal(macWorkers[0].vramGb, 48);
      assert.equal(macWorkers[0].unifiedMemory, true);

      // Failover: Ethernet offline -> Wi-Fi endpoint promoted cleanly.
      const failoverWorkers = await discoverOllamaWorkers({
        configPath: cfgPath,
        env: {},
        fetchFn: async (input) => {
          if (String(input).includes("100.13.37.236")) {
            throw new Error("EHOSTUNREACH");
          }
          return mockFetch(input);
        },
        localLanIps: ["100.13.37.62"],
        localPorts: [],
      });
      const macFailover = failoverWorkers.filter(
        (w) => w.agentId === "mac-studio",
      );
      assert.equal(macFailover.length, 1);
      assert.equal(macFailover[0].id, "mac-studio:wifi");

      // When OLLAMA_HOST points at Mac Studio Ethernet, Wi-Fi alias is still deduplicated.
      const envMatchWorkers = await discoverOllamaWorkers({
        configPath: cfgPath,
        env: { OLLAMA_HOST: "http://100.13.37.236:11434" },
        fetchFn: mockFetch,
        localLanIps: ["100.13.37.62"],
        localPorts: [],
      });
      const macEnvWorkers = envMatchWorkers.filter(
        (w) => w.agentId === "mac-studio",
      );
      assert.equal(macEnvWorkers.length, 1);
      assert.equal(macEnvWorkers[0].url, "http://100.13.37.236:11434");

      // resolvePreferredModels honors endpoint.preferredModels and late-2026 MoE defaults.
      const resolvedPrefs = resolvePreferredModels(
        {
          model: "qwen3.6:35b-a3b",
          preferredModels: ["qwen3-coder:30b", "glm-4.7-flash"],
        },
        "",
        {},
      );
      assert.deepEqual(resolvedPrefs.slice(0, 5), [
        "qwen3.6:35b-a3b",
        "qwen3-coder:30b",
        "glm-4.7-flash",
        "qwen4:35b-a3b",
        "hf.co/bartowski/Nemotron-Labs-Cascade-3-30B-A3B-GGUF:Q4_0",
      ]);
    } finally {
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });

  it("skips redundant Ethernet/Wi-Fi interfaces during load, unload, and prime", async () => {
    const inventory: AgentsInventory = {
      agents: [
        {
          endpoints: [
            {
              model: "qwen4:35b-a3b",
              name: "ethernet",
              role: "peer",
              url: "http://100.13.37.236:11434",
            },
            {
              model: "qwen4:35b-a3b",
              name: "wifi",
              role: "peer",
              url: "http://100.13.37.54:11434",
            },
          ],
          host: "100.13.37.236",
          id: "mac-studio",
          name: "Mac Studio 64GB",
        },
      ],
      defaults: {
        broadcast: "100.255.255.255",
        healthPath: "/api/tags",
        healthTimeoutMs: 500,
        wolPort: 9,
      },
    };

    const generateUrls: string[] = [];
    const mockFetch = async (input: string | URL | Request) => {
      const url = String(input);
      if (url.endsWith("/api/tags")) {
        return new Response(
          JSON.stringify({ models: [{ name: "qwen4:35b-a3b" }] }),
          { status: 200 },
        );
      }
      if (url.endsWith("/api/ps")) {
        return new Response(
          JSON.stringify({
            models: [{ name: "qwen4:35b-a3b", size_vram: 36 * 1024 ** 3 }],
          }),
          { status: 200 },
        );
      }
      if (url.endsWith("/api/generate")) {
        generateUrls.push(url);
        return new Response(JSON.stringify({ done: true }), { status: 200 });
      }
      return new Response("not found", { status: 404 });
    };

    const loaded = await loadAgentsModels(inventory, { fetchFn: mockFetch });
    assert.equal(loaded.loaded.length, 1);
    assert.equal(loaded.loaded[0].endpointName, "ethernet");
    assert.equal(loaded.skipped.length, 1);
    assert.match(loaded.skipped[0].reason, /redundant interface.*ethernet/);
    assert.equal(generateUrls.length, 1);

    const unloaded = await unloadAgentsModels(inventory, {
      fetchFn: mockFetch,
    });
    assert.equal(unloaded.unloaded.length, 1);
    assert.equal(unloaded.skipped.length, 1);
    assert.match(unloaded.skipped[0].reason, /redundant interface.*ethernet/);

    const primed = await primeAgents(inventory, {
      fetchFn: mockFetch,
      localLanIps: [],
      startEgpu: false,
      wake: false,
    });
    assert.equal(primed.loaded.length, 1);
    assert.equal(primed.skipped.length, 1);
    assert.match(primed.skipped[0].reason, /redundant interface.*ethernet/);
  });

  it("wakeRemoteAgents sends WoL packets only to enabled remote agents with MACs", async () => {
    const sent: Array<{ broadcast: string; port: number; bytes: number }> = [];
    const inventory: AgentsInventory = {
      agents: [
        {
          endpoints: [{ name: "primary", url: "http://100.13.37.62:11434" }],
          id: "win-primary",
          name: "Windows Primary",
          wol: { enabled: true, mac: "b0:82:e2:ae:3c:85" },
        },
        {
          endpoints: [{ name: "ethernet", url: "http://100.13.37.236:11434" }],
          id: "mac-studio",
          name: "Mac Studio 64GB",
          wol: {
            broadcast: "100.255.255.255",
            enabled: true,
            mac: "a4:fc:14:17:4a:83",
            port: 9,
            targets: [
              { mac: "a4:fc:14:17:4a:83", name: "ethernet" },
              { mac: "be:90:10:88:70:df", name: "wifi" },
            ],
          },
        },
        {
          enabled: false,
          endpoints: [{ name: "peer", url: "http://100.13.37.240:11434" }],
          id: "disabled-node",
          wol: { enabled: true, mac: "aa:bb:cc:dd:ee:ff" },
        },
        {
          endpoints: [{ name: "peer", url: "http://100.13.37.241:11434" }],
          id: "no-wol-node",
          wol: { enabled: false, mac: "aa:bb:cc:dd:ee:00" },
        },
      ],
      defaults: {
        broadcast: "100.255.255.255",
        healthPath: "/api/tags",
        healthTimeoutMs: 500,
        wolPort: 9,
      },
    };

    const res = await wakeRemoteAgents({
      inventory,
      localLanIps: ["100.13.37.62"],
      sendFn: async (packet, port, broadcast) => {
        sent.push({ broadcast, bytes: packet.length, port });
        return packet.length;
      },
    });

    assert.equal(res.agents.length, 1);
    assert.equal(res.agents[0].id, "mac-studio");
    assert.equal(res.woken.length, 1);
    assert.equal(res.errors.length, 0);
    assert.equal(sent.length, 2);
    assert.equal(sent[0].bytes, 102);
    assert.equal(sent[0].broadcast, "100.255.255.255");
  });

  it("deduplicates local daemon aliases on the same port and preserves inventory GPU metadata and model sizes", async () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "ai-dedup-local-"));
    try {
      const cfgPath = path.join(tmpDir, "ai-agents.local.json");
      fs.writeFileSync(
        cfgPath,
        JSON.stringify({
          agents: [
            {
              endpoints: [
                {
                  gpu: "RTX 5080 16GB",
                  name: "primary",
                  role: "primary",
                  url: "http://100.13.37.62:11434",
                  vramGb: 16,
                },
                {
                  gpu: "RTX 3090 Ti 24GB",
                  name: "secondary-egpu",
                  role: "secondary",
                  url: "http://100.13.37.62:11435",
                  vramGb: 24,
                },
              ],
              host: "100.13.37.62",
              id: "win-primary",
              name: "Windows Primary",
            },
          ],
          defaults: {
            broadcast: "100.255.255.255",
            healthPath: "/api/tags",
            healthTimeoutMs: 1000,
            wolPort: 9,
          },
        }),
        "utf8",
      );

      // Both 127.0.0.1 and 100.13.37.62 respond on :11434 and :11435 (same daemons bound to 0.0.0.0).
      const mockFetch = async (input: string | URL | Request) => {
        const url = String(input);
        if (url.includes(":11434")) {
          return new Response(
            JSON.stringify({
              models: [{ name: "gemma4:12b", size: 8 * 1024 ** 3 }],
            }),
            { status: 200 },
          );
        }
        if (url.includes(":11435")) {
          return new Response(
            JSON.stringify({
              models: [{ name: "qwen3.8:27b", size: 17 * 1024 ** 3 }],
            }),
            { status: 200 },
          );
        }
        throw new Error("ECONNREFUSED");
      };

      const workers = await discoverOllamaWorkers({
        configPath: cfgPath,
        env: {},
        fetchFn: mockFetch,
        localLanIps: ["100.13.37.62"],
        localPorts: [11434, 11435],
      });

      assert.equal(workers.length, 2);
      assert.ok(workers.every((w) => w.source === "inventory"));
      const rtx5080 = workers.find((w) => w.id === "win-primary:primary");
      const rtx3090 = workers.find(
        (w) => w.id === "win-primary:secondary-egpu",
      );
      assert.equal(rtx5080?.gpu, "RTX 5080 16GB");
      assert.equal(rtx5080?.modelInfos?.[0]?.size, 8 * 1024 ** 3);
      assert.equal(rtx3090?.gpu, "RTX 3090 Ti 24GB");
      assert.equal(rtx3090?.modelInfos?.[0]?.size, 17 * 1024 ** 3);
    } finally {
      fs.rmSync(tmpDir, { force: true, recursive: true });
    }
  });
});
