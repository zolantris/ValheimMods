import assert from "node:assert/strict";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { afterEach, beforeEach, describe, it, vi } from "vitest";

const childProcessMocks = vi.hoisted(() => ({
  execFileSync: vi.fn(),
  spawn: vi.fn(),
  spawnSync: vi.fn(() => ({ status: 0 })),
}));

vi.mock("node:child_process", () => ({
  execFileSync: childProcessMocks.execFileSync,
  spawn: childProcessMocks.spawn,
  spawnSync: childProcessMocks.spawnSync,
}));

import type {
  LauncherOptions,
  ProcessLedgerEntry,
} from "../launcher/valheim-launcher.ts";
import {
  assertCharactersExist,
  assertPluginDllHashesMatch,
  assertWorldExists,
  captureManagedWindowLayouts,
  clearLogFile,
  configureClientWindow,
  createLaunchPlan,
  createTopologyTerminalArgs,
  disableQuickConnect,
  formatClientWindowTitle,
  generateFakePeerId,
  getWindowLayoutKey,
  isPeerConnected,
  isServerReady,
  launch,
  listCharacterNames,
  listWorldNames,
  loadWindowLayouts,
  main,
  parseLauncherArgs,
  parseWindowRect,
  printLauncherHelp,
  printLogPaths,
  refreshCloneRuntime,
  removeQuickConnect,
  restoreWindowLayouts,
  saveWindowLayouts,
  snapshotWindowLayouts,
  stopManagedProcesses,
  streamLogs,
  updateIni,
  verifyTopology,
  windowLayoutsPath,
  writeDirectWorldConfig,
} from "../launcher/valheim-launcher.ts";

function baseOptions(
  overrides: Partial<LauncherOptions> = {},
): LauncherOptions {
  return {
    adminCharacters: [],
    allowCreateWorld: false,
    character: "Tester",
    command: "launch",
    dryRun: false,
    followLogs: false,
    gamePath: "C:\\game",
    host: "127.0.0.1",
    hostMode: "dedicated",
    includeOriginal: false,
    mode: "multipeer",
    noLaunch: false,
    originalCharacter: "Tester",
    password: "12345",
    peerCharacters: ["Peer1_Tester", "Peer2_Tester"],
    peerLaunchDelaySeconds: 5,
    peers: 2,
    platformId: "",
    port: 2456,
    profile: "source",
    profileRoot: "C:\\profiles",
    readyTimeoutSeconds: 60,
    recreate: false,
    saveIntervalSeconds: 30,
    saveSource: "C:\\saves",
    serverName: "TestServer",
    serverPath: "C:\\server",
    serverSaveDir: "C:\\saves",
    skipAutostart: false,
    timeoutSeconds: 90,
    world: "TestWorld",
    ...overrides,
  };
}

describe("launcher argument validation", () => {
  it("recognizes Commander-style help flags", () => {
    assert.equal(parseLauncherArgs(["launch", "--help"]).command, "help");
    assert.equal(parseLauncherArgs(["launch", "-Help"]).command, "help");
  });

  it("parses the no-launch switch", () => {
    assert.equal(
      parseLauncherArgs([
        "launch",
        "clientDedicated",
        "-World",
        "TestWorld",
        "-NoLaunch",
      ]).noLaunch,
      true,
    );
  });

  it("parses the skip-autostart switch", () => {
    assert.equal(
      parseLauncherArgs([
        "launch",
        "singleplayer",
        "-SkipAutostart",
      ]).skipAutostart,
      true,
    );
  });


  it("parses multipeer topology options", () => {
    const options = parseLauncherArgs([
      "launch",
      "multipeer",
      "-HostMode",
      "lan",
      "-IncludeOriginal",
      "-OriginalCharacter",
      "Host",
      "-Peers",
      "3",
      "-World",
      "DebugWorld",
      "-Characters",
      "QA,PeerOne,PeerTwo,PeerThree",
      "-DryRun",
    ]);
    assert.equal(options.mode, "multipeer");
    assert.equal(options.hostMode, "lan");
    assert.equal(options.peers, 3);
    assert.equal(options.dryRun, true);
  });

  it("supports explicit default and peer character names", () => {
    const options = parseLauncherArgs([
      "launch",
      "multipeer",
      "-OriginalCharacter",
      "Zol",
      "-Peer1Character",
      "BillboTester",
      "-Peer2Character",
      "MisterSprinkles",
      "-Peers",
      "2",
      "-IncludeOriginal",
    ]);
    assert.equal(options.originalCharacter, "Zol");
    assert.deepEqual(options.peerCharacters.slice(0, 2), [
      "BillboTester",
      "MisterSprinkles",
    ]);
  });

  it("accepts PowerShell-split peer character lists", () => {
    const options = parseLauncherArgs([
      "launch",
      "multipeer",
      "-Peers",
      "2",
      "-PeerCharacters",
      "Zol",
      "MP-A",
      "-DryRun",
    ]);
    assert.deepEqual(options.peerCharacters.slice(0, 2), ["Zol", "MP-A"]);
  });

  it("accepts PowerShell-split admin character lists", () => {
    const options = parseLauncherArgs([
      "launch",
      "multipeer",
      "-Peers",
      "2",
      "-PeerCharacters",
      "Zol",
      "MP-A",
      "-Admins",
      "Zol",
      "MP-A",
      "-PlatformId",
      "76561198038557038",
    ]);
    assert.deepEqual(options.adminCharacters, ["Zol", "MP-A"]);
  });

  it("accepts repeatable single admin flags", () => {
    const options = parseLauncherArgs([
      "launch",
      "multipeer",
      "-Peers",
      "2",
      "-PeerCharacters",
      "Zol",
      "MP-A",
      "-Admin",
      "Zol",
      "-Admin",
      "MP-A",
      "-PlatformId",
      "76561198038557038",
    ]);
    assert.deepEqual(options.adminCharacters, ["Zol", "MP-A"]);
  });

  it("requires explicit existing peer character names", () => {
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "launcher-peers-"));
    try {
      const configPath = path.join(temp, "empty-launcher.json");
      fs.writeFileSync(configPath, "{}");
      assert.throws(
        () =>
          parseLauncherArgs([
            "launch",
            "multipeer",
            "-Config",
            configPath,
            "-OriginalCharacter",
            "Zol",
            "-Peers",
            "2",
          ]),
        /exactly 2 existing peer characters/,
      );
    } finally {
      fs.rmSync(temp, { recursive: true, force: true });
    }
  });

  it("rejects invalid peer counts and missing LAN worlds", () => {
    assert.throws(() =>
      parseLauncherArgs([
        "launch",
        "multipeer",
        "-Character",
        "QA",
        "-Peers",
        "0",
      ]),
    );
    assert.throws(() =>
      parseLauncherArgs([
        "launch",
        "multipeer",
        "-HostMode",
        "lan",
        "-Character",
        "QA",
      ]),
    );
  });

  it("parses independent server name and world names", () => {
    const options = parseLauncherArgs([
      "launch",
      "dedicated",
      "-ServerName",
      "zoltest",
      "-World",
      "DevWorld",
      "-Character",
      "Zol",
      "-DryRun",
    ]);
    assert.equal(options.serverName, "zoltest");
    assert.equal(options.world, "DevWorld");
    assert.equal(options.character, "Zol");
  });

  it("loads a local JSON config and allows CLI overrides", () => {
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "launcher-config-"));
    const configPath = path.join(temp, "launcher.json");
    try {
      fs.writeFileSync(
        configPath,
        JSON.stringify({
          character: "Zol",
          mode: "clientServer",
          serverName: "zoltest",
          world: "zoltest",
        }),
      );
      const options = parseLauncherArgs([
        "launch",
        "-Config",
        configPath,
        "-World",
        "DevWorld",
        "-DryRun",
      ]);
      assert.equal(options.mode, "clientServer");
      assert.equal(options.world, "DevWorld");
      assert.equal(options.serverName, "zoltest");
      assert.equal(options.character, "Zol");
      assert.equal(options.dryRun, true);
    } finally {
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });
  it("defaults dedicated save interval to 30 seconds and allows overrides", () => {
    const defaultOptions = parseLauncherArgs([
      "launch",
      "dedicated",
      "-World",
      "TestWorld",
    ]);
    assert.equal(defaultOptions.saveIntervalSeconds, 30);

    const shortFlag = parseLauncherArgs([
      "launch",
      "dedicated",
      "-World",
      "TestWorld",
      "-SaveInterval",
      "60",
    ]);
    assert.equal(shortFlag.saveIntervalSeconds, 60);

    const modernFlag = parseLauncherArgs([
      "launch",
      "dedicated",
      "--world",
      "TestWorld",
      "--save-interval",
      "120",
    ]);
    assert.equal(modernFlag.saveIntervalSeconds, 120);

    const secondsAlias = parseLauncherArgs([
      "launch",
      "dedicated",
      "-World",
      "TestWorld",
      "-SaveIntervalSeconds",
      "45",
    ]);
    assert.equal(secondsAlias.saveIntervalSeconds, 45);

    const customPlan = createLaunchPlan(
      baseOptions({ mode: "dedicated", saveIntervalSeconds: 60 }),
    );
    const saveIntervalIndex = customPlan[0].args.indexOf("-saveinterval");
    assert.notEqual(saveIntervalIndex, -1);
    assert.equal(customPlan[0].args[saveIntervalIndex + 1], "60");

    assert.throws(
      () =>
        parseLauncherArgs([
          "launch",
          "dedicated",
          "-World",
          "TestWorld",
          "-SaveInterval",
          "0",
        ]),
      /SaveIntervalSeconds must be at least 1/,
    );
  });
});

describe("launch plan", () => {
  it("creates a single Windows Terminal topology window with log tabs", () => {
    const plan = createLaunchPlan(
      baseOptions({
        mode: "clientDedicated",
        serverName: "zoltest",
        world: "zoltest",
      }),
    );
    const args = createTopologyTerminalArgs(plan);
    assert.equal(args.includes("-w"), true);
    assert.equal(args.includes("new"), true);
    assert.equal(args.includes("Valheim Dedicated Server"), true);
    assert.equal(args.includes("--suppressApplicationTitle"), true);
    assert.equal(
      args.includes("pwsh.exe") || args.includes("powershell.exe"),
      true,
    );
    assert.equal(args.includes("-NoExit"), false);
    assert.equal(args.includes("Combined Logs"), true);
    assert.equal(args.includes("Dedicated - BepInEx"), true);
    assert.equal(args.includes("Dedicated - Player"), false);
    assert.equal(args.includes("client - Player"), true);
    assert.equal(args.includes("client - BepInEx"), false);
  });

  it("creates the canonical clientServer topology", () => {
    const plan = createLaunchPlan(
      baseOptions({
        character: "Zol",
        hostMode: "dedicated",
        mode: "clientServer",
        peers: 1,
        serverName: "zoltest",
        world: "zoltest",
      }),
    );
    assert.deepEqual(
      plan.map((item) => item.role),
      ["dedicated", "client"],
    );
  });

  it("creates dedicated server and client for clientDedicated mode", () => {
    const plan = createLaunchPlan(
      baseOptions({
        character: "Zol",
        hostMode: "dedicated",
        mode: "clientDedicated",
        peers: 1,
        serverName: "zoltest",
        world: "zoltest",
      }),
    );
    assert.deepEqual(
      plan.map((item) => item.role),
      ["dedicated", "client"],
    );
  });

  it("creates a regular dedicated server and original client without fake peers", () => {
    const plan = createLaunchPlan(
      baseOptions({
        character: "Zol",
        hostMode: "dedicated",
        mode: "dedicated",
        peers: 1,
        serverName: "zoltest",
        world: "zoltest",
      }),
    );
    assert.deepEqual(
      plan.map((item) => item.role),
      ["dedicated", "client"],
    );
    assert.equal(plan[0].args[plan[0].args.indexOf("-name") + 1], "zoltest");
    assert.equal(plan[0].args[plan[0].args.indexOf("-world") + 1], "zoltest");
    assert.equal(plan[0].args[plan[0].args.indexOf("-saveinterval") + 1], "30");
    assert.equal(plan[1].env.VALHEIM_MULTI_PEER_FAKE_PEER, "0");
  });

  it("creates dedicated server, legitimate client, and distinct fake clients", () => {
    const plan = createLaunchPlan(baseOptions());
    assert.deepEqual(
      plan.map((item) => item.role),
      ["dedicated", "peer-1", "peer-2"],
    );
    assert.equal(plan[1].env.VALHEIM_MULTI_PEER_ID, "1");
    assert.equal(plan[2].env.VALHEIM_MULTI_PEER_ID, "2");
    assert.equal(plan[1].character, "Peer1_Tester");
    assert.equal(plan[2].character, "Peer2_Tester");
    assert.equal(plan[1].env.VALHEIM_MULTI_PEER_FAKE_PEER, "1");
    assert.equal(plan[0].env.VALHEIM_MULTI_PEER_TIMEOUT_SECONDS, "90");
  });

  it("uses the source profile as the LAN host", () => {
    const plan = createLaunchPlan(
      baseOptions({
        hostMode: "lan",
        includeOriginal: true,
        peers: 1,
      }),
    );
    assert.deepEqual(
      plan.map((item) => item.role),
      ["host", "peer-1"],
    );
    assert.equal(plan[0].profilePath, path.join("C:\\profiles", "source"));
  });

  it("assigns non-conflicting log files to every process", () => {
    const plan = createLaunchPlan(baseOptions());
    const playerLogs = plan.map((item) => item.logs.player);
    assert.equal(
      new Set(playerLogs.map((logPath) => logPath.toLowerCase())).size,
      plan.length,
    );
    for (const item of plan) {
      assert.ok(item.args.includes("-logFile"));
      assert.ok(item.args.includes(item.logs.player));
    }
  });

  it("allocates fresh high fake session IDs instead of reusing peer ordinals", () => {
    const first = generateFakePeerId();
    const second = generateFakePeerId();
    assert.equal(BigInt(first) >= 1_000_000_000n, true);
    assert.equal(BigInt(first) <= (1n << 63n) - 1n, true);
    assert.notEqual(first, "1");
    assert.notEqual(first, second);
  });

  it("finds an existing chunked dedicated world but rejects a new one", () => {
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "multipeer-world-"));
    try {
      const options = baseOptions({ serverSaveDir: temp, world: "zoltest" });
      fs.mkdirSync(path.join(temp, "worlds_local", "zoltest"), {
        recursive: true,
      });
      fs.writeFileSync(
        path.join(temp, "worlds_local", "zoltest", "_main.1.db2"),
        "",
      );
      assert.doesNotThrow(() => assertWorldExists(options));
      assert.throws(
        () => assertWorldExists({ ...options, world: "missing" }),
        /was not found/,
      );
    } finally {
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });

  it("recognizes only the requested dedicated world as ready", () => {
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "multipeer-ready-"));
    const logPath = path.join(temp, "server.log");
    try {
      fs.writeFileSync(
        logPath,
        "[MultiPeerVerify] serverWorld=zoltest worldUid=4242 seed=ABC123",
      );
      assert.equal(
        isServerReady({
          logs: { bepinex: logPath },
          world: "zoltest",
        }),
        true,
      );
      assert.equal(
        isServerReady({
          logs: { bepinex: logPath },
          world: "DevWorld",
        }),
        false,
      );
    } finally {
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });

  it("uses native dedicated load output before DirectWorld markers exist", () => {
    const temp = fs.mkdtempSync(
      path.join(os.tmpdir(), "multipeer-native-ready-"),
    );
    const logPath = path.join(temp, "server.log");
    try {
      fs.writeFileSync(
        logPath,
        "ZNet.LoadWorld: zoltest (zoltest), save number 4",
      );
      assert.equal(
        isServerReady({
          logs: { player: logPath },
          world: "zoltest",
        }),
        true,
      );
    } finally {
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });

  it("recognizes only the expected peer character connection marker", () => {
    const log =
      "[MultiPeerVerify] connected=true character=MP-A world=zoltest worldUid=42";
    assert.equal(isPeerConnected({ character: "MP-A" }, log), true);
    assert.equal(isPeerConnected({ character: "Zol" }, log), false);
  });

  it("verifies every peer connected to the dedicated world UID", () => {
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "multipeer-verify-"));
    const serverLog = path.join(temp, "server.log");
    const peerOneLog = path.join(temp, "peer-1.log");
    const peerTwoLog = path.join(temp, "peer-2.log");
    const entries = [
      {
        logs: { bepinex: serverLog },
        role: "dedicated",
        world: "zoltest",
      },
      {
        character: "Zol",
        logs: { bepinex: peerOneLog },
        role: "peer-1",
      },
      {
        character: "MP-A",
        logs: { bepinex: peerTwoLog },
        role: "peer-2",
      },
    ];
    try {
      fs.writeFileSync(
        serverLog,
        "[MultiPeerVerify] serverWorld=zoltest worldUid=4242 seed=ABC123",
      );
      fs.writeFileSync(
        peerOneLog,
        "[MultiPeerVerify] connected=true character=Zol world=zoltest worldUid=4242",
      );
      fs.writeFileSync(
        peerTwoLog,
        "[MultiPeerVerify] connected=true character=MP-A world=zoltest worldUid=4242",
      );
      assert.equal(verifyTopology(entries), true);
      fs.appendFileSync(peerTwoLog, "\nZNet.LoadWorld: wrong");
      assert.throws(() => verifyTopology(entries), /local world/);
    } finally {
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });
});

describe("profile config", () => {
  it("repairs malformed DirectWorldName values onto the setting line", () => {
    const input = [
      "[DirectWorld]",
      "DirectWorldName = ",
      "zoltest",
      "DirectWorldEnabled = false",
    ].join("\n");
    const output = updateIni(input, {
      DirectWorld: {
        DirectWorldName: "zoltest",
        DirectWorldEnabled: true,
      },
    });

    assert.match(output, /DirectWorldName = zoltest/);
    assert.match(output, /DirectWorldEnabled = true/);
  });

  it("lists saved worlds for singleplayer default resolution", () => {
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "world-list-"));
    try {
      fs.mkdirSync(path.join(temp, "worlds_local", "Zulu"), {
        recursive: true,
      });
      fs.writeFileSync(
        path.join(temp, "worlds_local", "Zulu", "Zulu.db"),
        "",
      );
      fs.mkdirSync(path.join(temp, "worlds", "Alpha"), {
        recursive: true,
      });
      fs.writeFileSync(
        path.join(temp, "worlds", "Alpha", "Alpha.fwl"),
        "",
      );

      assert.deepEqual(listWorldNames(temp), ["Alpha", "Zulu"]);
    } finally {
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });

  it("writes singleplayer DirectWorld host config and supports skip", () => {
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "direct-world-config-"));
    try {
      const profile = path.join(temp, "source");
      writeDirectWorldConfig(
        profile,
        baseOptions({
          mode: "singleplayer",
          world: "DebugWorld",
          originalCharacter: "Tester",
        }),
        "host",
        { character: "Tester", fake: false, id: 0 },
      );

      const configPath = path.join(
        profile,
        "BepInEx",
        "config",
        "zolantris.DirectWorld.cfg",
      );
      let config = fs.readFileSync(configPath, "utf8");
      assert.match(config, /DirectWorldEnabled = true/);
      assert.match(config, /DirectWorldName = DebugWorld/);
      assert.match(config, /DirectWorldRole = LanHost/);
      assert.match(config, /DirectWorldPlayerName = Tester/);

      writeDirectWorldConfig(
        profile,
        baseOptions({
          mode: "singleplayer",
          skipAutostart: true,
          world: "DebugWorld",
          originalCharacter: "Tester",
        }),
        "host",
        { character: "Tester", fake: false, id: 0 },
      );
      config = fs.readFileSync(configPath, "utf8");
      assert.match(config, /DirectWorldEnabled = false/);
    } finally {
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });

  it("updates existing settings without duplicating them", () => {
    const input = [
      "[DirectWorld]",
      "IsJoinServer = false",
      "JoinServerPort = 9999",
      "",
      "[Other]",
      "KeepMe = true",
      "",
    ].join("\n");
    const output = updateIni(input, {
      DirectWorld: {
        DirectWorldEnabled: true,
        IsJoinServer: true,
        JoinServerPort: 2456,
      },
    });

    assert.match(output, /IsJoinServer = true/);
    assert.match(output, /JoinServerPort = 2456/);
    assert.match(output, /\[Other\]\nKeepMe = true/);
    assert.equal(output.match(/IsJoinServer/g)?.length, 1);
  });

  it("creates a missing policy section and settings safely", () => {
    const output = updateIni("", {
      Peer1: {
        Character: "Zol",
        IsAdmin: true,
        PeerId: 1,
        PlatformId: "76561198038557038",
      },
      Policy: {
        Enabled: true,
      },
    });
    assert.match(output, /\[Policy\]\nEnabled = true/);
    assert.match(output, /\[Peer1\][\s\S]*PlatformId = 76561198038557038/);
  });

  it("removes only plugin folders containing QuickConnect.dll", () => {
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "multipeer-profile-"));
    try {
      const quick = path.join(temp, "BepInEx", "plugins", "bdew-QuickConnect");
      const keep = path.join(temp, "BepInEx", "plugins", "keep");
      fs.mkdirSync(quick, { recursive: true });
      fs.mkdirSync(keep, { recursive: true });
      fs.writeFileSync(path.join(quick, "QuickConnect.dll"), "");
      fs.writeFileSync(path.join(keep, "Other.dll"), "");
      const removed = removeQuickConnect(temp);
      assert.deepEqual(removed, [quick]);
      assert.equal(fs.existsSync(quick), false);
      assert.equal(fs.existsSync(keep), true);
    } finally {
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });

  it("quarantines QuickConnect for a legitimate profile", () => {
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "multipeer-profile-"));
    try {
      const quick = path.join(temp, "BepInEx", "plugins", "bdew-QuickConnect");
      fs.mkdirSync(quick, { recursive: true });
      fs.writeFileSync(path.join(quick, "QuickConnect.dll"), "");
      const moved = disableQuickConnect(temp);
      assert.equal(moved.length, 1);
      assert.equal(fs.existsSync(quick), false);
      assert.equal(fs.existsSync(`${quick}.multipeer-disabled`), true);
      assert.deepEqual(disableQuickConnect(temp), []);
    } finally {
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });

  it("refreshes stale clone runtime files and prunes removed plugins without touching saves or configs", () => {
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "multipeer-refresh-"));
    const source = path.join(temp, "source");
    const clone = path.join(temp, "clone");
    try {
      fs.mkdirSync(path.join(source, "BepInEx", "plugins", "zolantris-VehicleCore"), {
        recursive: true,
      });
      fs.mkdirSync(path.join(clone, "BepInEx", "plugins", "zolantris-ValheimRAFT"), {
        recursive: true,
      });
      fs.mkdirSync(path.join(clone, "BepInEx", "plugins", "stale-folder"), {
        recursive: true,
      });
      fs.mkdirSync(path.join(clone, "BepInEx", "config"), { recursive: true });
      fs.mkdirSync(path.join(clone, ".multipeer-saves", "characters_local"), {
        recursive: true,
      });
      fs.writeFileSync(
        path.join(source, "BepInEx", "plugins", "DirectWorld.dll"),
        "new",
      );
      fs.writeFileSync(
        path.join(
          source,
          "BepInEx",
          "plugins",
          "zolantris-VehicleCore",
          "VehicleCore.dll",
        ),
        "new-core",
      );
      fs.writeFileSync(
        path.join(clone, "BepInEx", "plugins", "DirectWorld.dll"),
        "stale",
      );
      fs.writeFileSync(
        path.join(
          clone,
          "BepInEx",
          "plugins",
          "zolantris-ValheimRAFT",
          "VehicleCore.dll",
        ),
        "stale-core",
      );
      fs.writeFileSync(
        path.join(clone, "BepInEx", "plugins", "stale-folder", "Old.dll"),
        "old",
      );
      fs.writeFileSync(
        path.join(clone, "BepInEx", "config", "keep.cfg"),
        "keep-config",
      );
      fs.writeFileSync(
        path.join(clone, ".multipeer-saves", "characters_local", "MP-A.fch"),
        "keep-save",
      );

      refreshCloneRuntime(source, clone);

      assert.equal(
        fs.readFileSync(
          path.join(clone, "BepInEx", "plugins", "DirectWorld.dll"),
          "utf8",
        ),
        "new",
      );
      assert.equal(
        fs.readFileSync(
          path.join(
            clone,
            "BepInEx",
            "plugins",
            "zolantris-VehicleCore",
            "VehicleCore.dll",
          ),
          "utf8",
        ),
        "new-core",
      );
      assert.equal(
        fs.existsSync(
          path.join(
            clone,
            "BepInEx",
            "plugins",
            "zolantris-ValheimRAFT",
            "VehicleCore.dll",
          ),
        ),
        false,
      );
      assert.equal(
        fs.existsSync(path.join(clone, "BepInEx", "plugins", "stale-folder")),
        false,
      );
      assert.equal(
        fs.readFileSync(
          path.join(clone, "BepInEx", "config", "keep.cfg"),
          "utf8",
        ),
        "keep-config",
      );
      assert.equal(
        fs.readFileSync(
          path.join(clone, ".multipeer-saves", "characters_local", "MP-A.fch"),
          "utf8",
        ),
        "keep-save",
      );
    } finally {
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });

  it("lists character files and rejects missing peer profiles", () => {
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "multipeer-saves-"));
    try {
      fs.mkdirSync(path.join(temp, "characters_local"), { recursive: true });
      fs.writeFileSync(path.join(temp, "characters_local", "Zol.fch"), "");
      fs.writeFileSync(path.join(temp, "characters_local", "Other.fch"), "");
      assert.deepEqual(listCharacterNames(temp), ["Other", "Zol"]);
      assert.doesNotThrow(() =>
        assertCharactersExist(
          baseOptions({
            originalCharacter: "Zol",
            peerCharacters: ["Other"],
            peers: 1,
            saveSource: temp,
          }),
        ),
      );
      assert.throws(
        () =>
          assertCharactersExist(
            baseOptions({
              originalCharacter: "Zol",
              peerCharacters: ["Missing"],
              peers: 1,
              saveSource: temp,
            }),
          ),
        /Missing/,
      );
    } finally {
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });
});

describe("extended argument parsing and validation", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("prints launcher help text", () => {
    const logSpy = vi.spyOn(console, "log").mockImplementation(() => {});
    printLauncherHelp();
    assert.equal(logSpy.mock.calls.length, 2);
    assert.match(String(logSpy.mock.calls[0][0]), /mod\.ps1 launch/);
    assert.match(String(logSpy.mock.calls[1][0]), /\.valheim-launcher\.json/);
  });

  it("parses short options, modern flags, and subcommands", () => {
    assert.equal(parseLauncherArgs(["stop"]).command, "stop");
    assert.equal(parseLauncherArgs(["status"]).command, "status");
    assert.equal(parseLauncherArgs(["logs"]).command, "logs");
    assert.equal(parseLauncherArgs(["verify"]).command, "verify");

    const options = parseLauncherArgs([
      "launch",
      "multipeer",
      "-P",
      "myprof",
      "-W",
      "MyWorld",
      "--profile-root",
      "C:\\profs",
      "--game-path",
      "C:\\g",
      "--server-path",
      "C:\\s",
      "--save-source",
      "C:\\saves",
      "--server-save-dir",
      "C:\\ssaves",
      "--host",
      "127.0.0.2",
      "--port",
      "2457",
      "--peers",
      "2",
      "--server-name",
      "Srv",
      "--character",
      "Orig",
      "--original-character",
      "Orig",
      "--peer-characters",
      "PeerA,PeerB",
      "--peer-1-character",
      "PeerOne",
      "--admins",
      "PeerOne,PeerB",
      "--admin",
      "PeerOne",
      "--password",
      "secret",
      "--timeout-seconds",
      "60",
      "--ready-timeout-seconds",
      "30",
      "--peer-launch-delay-seconds",
      "0",
      "--platform-id",
      "76561198000000000",
      "--allow-create-world",
      "--include-original",
      "--follow-logs",
      "--dry-run",
      "--no-launch",
      "--recreate",
    ]);
    assert.equal(options.profile, "myprof");
    assert.equal(options.world, "MyWorld");
    assert.equal(options.port, 2457);
    assert.equal(options.peerCharacters[0], "PeerOne");
    assert.equal(options.peerCharacters[1], "PeerB");
    assert.deepEqual(options.adminCharacters, ["PeerOne"]);
    assert.equal(options.allowCreateWorld, true);
    assert.equal(options.followLogs, true);
    assert.equal(options.recreate, true);
    assert.equal(options.noLaunch, true);
  });

  it("rejects missing option values and unknown options", () => {
    for (const args of [
      ["-C"],
      ["-P"],
      ["-W"],
      ["--admin"],
      ["--peer-1-character"],
      ["--world"],
      ["-Admin"],
      ["-Peer1Character"],
      ["-World"],
    ]) {
      assert.throws(() => parseLauncherArgs(args), /Missing value/);
    }
    assert.throws(() => parseLauncherArgs(["-UnknownFlag"]), /Unknown option/);
    assert.throws(
      () => parseLauncherArgs(["launch", "bogusmode"]),
      /Unsupported launch mode/,
    );
  });

  it("validates config file errors", () => {
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "launcher-cfg-err-"));
    try {
      assert.throws(
        () =>
          parseLauncherArgs([
            "launch",
            "--config",
            path.join(temp, "missing.json"),
          ]),
        /does not exist/,
      );

      const arrayPath = path.join(temp, "array.json");
      fs.writeFileSync(arrayPath, "[]");
      assert.throws(
        () => parseLauncherArgs(["launch", "--config", arrayPath]),
        /JSON object/,
      );

      const unknownPath = path.join(temp, "unknown.json");
      fs.writeFileSync(unknownPath, JSON.stringify({ bogusField: 1 }));
      assert.throws(
        () => parseLauncherArgs(["launch", "--config", unknownPath]),
        /Unknown launcher config field/,
      );
    } finally {
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });

  it("rejects invalid option combinations in validateOptions", () => {
    assert.throws(
      () => parseLauncherArgs(["launch", "singleplayer", "-Admins", "Zol"]),
      /-Admins requires -PlatformId/,
    );
    assert.throws(
      () =>
        parseLauncherArgs(["launch", "singleplayer", "-HostMode", "invalid"]),
      /Unsupported host mode/,
    );
    assert.throws(
      () => parseLauncherArgs(["launch", "singleplayer", "-Port", "0"]),
      /Port must be between/,
    );
    assert.throws(
      () =>
        parseLauncherArgs(["launch", "singleplayer", "-TimeoutSeconds", "2"]),
      /TimeoutSeconds must be at least 5/,
    );
    assert.throws(
      () =>
        parseLauncherArgs([
          "launch",
          "singleplayer",
          "-ReadyTimeoutSeconds",
          "0",
        ]),
      /ReadyTimeoutSeconds must be at least 1/,
    );
    assert.throws(
      () =>
        parseLauncherArgs([
          "launch",
          "singleplayer",
          "-PeerLaunchDelaySeconds",
          "-1",
        ]),
      /PeerLaunchDelaySeconds cannot be negative/,
    );
    assert.throws(
      () => parseLauncherArgs(["launch", "dedicated", "-World", ""]),
      /-World is required/,
    );
    assert.throws(
      () =>
        parseLauncherArgs([
          "launch",
          "clientServer",
          "-World",
          "W",
          "-Character",
          "",
          "-OriginalCharacter",
          "",
        ]),
      /-Character is required/,
    );
    assert.throws(
      () =>
        parseLauncherArgs([
          "launch",
          "multipeer",
          "-Peers",
          "1",
          "-PeerCharacters",
          "P1",
          "-IncludeOriginal",
          "-Character",
          "",
          "-OriginalCharacter",
          "",
        ]),
      /-IncludeOriginal requires -OriginalCharacter/,
    );
    assert.throws(
      () =>
        parseLauncherArgs([
          "launch",
          "multipeer",
          "-Peers",
          "2",
          "-PeerCharacters",
          "Same,same",
        ]),
      /must be unique/,
    );
    assert.throws(
      () =>
        parseLauncherArgs([
          "launch",
          "multipeer",
          "-HostMode",
          "lan",
          "-World",
          "W",
          "-Peers",
          "1",
          "-PeerCharacters",
          "P1",
        ]),
      /LAN host mode requires -IncludeOriginal/,
    );
  });
});

describe("extended launch plans, profiles, and verification", () => {
  it("builds plans for singleplayer, dedicated-only, external multipeer, and includeOriginal", () => {
    const sp = createLaunchPlan(baseOptions({ mode: "singleplayer" }));
    assert.deepEqual(
      sp.map((item) => item.role),
      ["client"],
    );

    const dedOnly = createLaunchPlan(
      baseOptions({ character: "", mode: "dedicated", originalCharacter: "" }),
    );
    assert.deepEqual(
      dedOnly.map((item) => item.role),
      ["dedicated"],
    );

    const external = createLaunchPlan(
      baseOptions({ hostMode: "external", includeOriginal: true, peers: 1 }),
    );
    assert.deepEqual(
      external.map((item) => item.role),
      ["peer-1", "client"],
    );

    assert.deepEqual(createTopologyTerminalArgs(sp), []);
  });

  it("handles world and character edge cases", () => {
    assert.doesNotThrow(() =>
      assertWorldExists(baseOptions({ mode: "singleplayer" })),
    );
    assert.doesNotThrow(() =>
      assertWorldExists(baseOptions({ allowCreateWorld: true })),
    );

    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "multipeer-edge-"));
    try {
      fs.mkdirSync(path.join(temp, "worlds", "fwlWorld"), { recursive: true });
      fs.writeFileSync(
        path.join(temp, "worlds", "fwlWorld", "fwlWorld.fwl"),
        "",
      );
      assert.doesNotThrow(() =>
        assertWorldExists(
          baseOptions({ serverSaveDir: temp, world: "fwlWorld" }),
        ),
      );

      fs.mkdirSync(path.join(temp, "characters"), { recursive: true });
      fs.writeFileSync(path.join(temp, "characters", "Hero.fch"), "");
      fs.writeFileSync(path.join(temp, "characters", "Hero_backup_1.fch"), "");
      assert.deepEqual(listCharacterNames(temp), ["Hero"]);

      assert.deepEqual(removeQuickConnect(temp), []);
      assert.deepEqual(disableQuickConnect(temp), []);

      const pluginsDir = path.join(temp, "BepInEx", "plugins");
      const nestedQc = path.join(pluginsDir, "qc-mod", "sub");
      fs.mkdirSync(nestedQc, { recursive: true });
      fs.writeFileSync(path.join(pluginsDir, "loose.dll"), "");
      fs.writeFileSync(path.join(nestedQc, "QuickConnect.dll"), "");
      const moved = disableQuickConnect(temp);
      assert.equal(moved.length, 1);
      assert.match(moved[0].to, /\.multipeer-disabled$/);
    } finally {
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });

  it("verifies all verifyTopology error branches and native server load", () => {
    assert.throws(
      () => verifyTopology([]),
      /No active MultiPeer process ledger/,
    );
    assert.throws(
      () => verifyTopology([{ role: "peer-1" }]),
      /No dedicated server/,
    );

    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "multipeer-vt-"));
    const srvLog = path.join(temp, "srv.log");
    const p1Log = path.join(temp, "p1.log");
    try {
      fs.writeFileSync(srvLog, "booting...");
      assert.throws(
        () =>
          verifyTopology([
            { logs: { player: srvLog }, role: "dedicated", world: "W1" },
          ]),
        /has not reported its loaded world/,
      );

      fs.writeFileSync(
        srvLog,
        "[MultiPeerVerify] serverWorld=OtherWorld worldUid=100 seed=S",
      );
      assert.throws(
        () =>
          verifyTopology([
            { logs: { bepinex: srvLog }, role: "dedicated", world: "W1" },
          ]),
        /loaded 'OtherWorld' but expected 'W1'/,
      );

      fs.writeFileSync(srvLog, "ZNet.LoadWorld: W1 (W1), save number 2");
      assert.throws(
        () =>
          verifyTopology([
            { logs: { player: srvLog }, role: "dedicated", world: "W1" },
          ]),
        /No MultiPeer client peers/,
      );

      fs.writeFileSync(p1Log, "connecting...");
      assert.throws(
        () =>
          verifyTopology([
            { logs: { player: srvLog }, role: "dedicated", world: "W1" },
            { character: "Alice", logs: { bepinex: p1Log }, role: "peer-1" },
          ]),
        /has not completed a verified server connection/,
      );

      fs.writeFileSync(
        p1Log,
        "[MultiPeerVerify] connected=true character=Bob world=W1 worldUid=100",
      );
      assert.throws(
        () =>
          verifyTopology([
            { logs: { player: srvLog }, role: "dedicated", world: "W1" },
            { character: "Alice", logs: { bepinex: p1Log }, role: "peer-1" },
          ]),
        /connected as 'Bob' but expected 'Alice'/,
      );

      fs.writeFileSync(
        srvLog,
        "[MultiPeerVerify] serverWorld=W1 worldUid=100 seed=S",
      );
      fs.writeFileSync(
        p1Log,
        "[MultiPeerVerify] connected=true character=Alice world=W1 worldUid=999",
      );
      assert.throws(
        () =>
          verifyTopology([
            { logs: { bepinex: srvLog }, role: "dedicated", world: "W1" },
            { character: "Alice", logs: { bepinex: p1Log }, role: "peer-1" },
          ]),
        /instead of server UID 100/,
      );
    } finally {
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });
});

describe("process management, log streaming, launch, and main", () => {
  beforeEach(() => {
    childProcessMocks.execFileSync.mockReset();
    childProcessMocks.spawn.mockReset();
    childProcessMocks.spawnSync.mockReset();
    childProcessMocks.spawnSync.mockReturnValue({ status: 0 });
    vi.spyOn(Atomics, "wait").mockImplementation(() => "ok");
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("stops managed processes, tabPids, terminalPid, and handles dryRun", () => {
    const entries: ProcessLedgerEntry[] = [
      {
        executable: "C:\\server\\valheim_server.exe",
        pid: 100,
        role: "dedicated",
        runId: "run-123",
        startedAt: new Date().toISOString(),
        tabPids: [201, 202],
        terminalPid: 300,
      },
      {
        executable: "C:\\game\\valheim.exe",
        pid: 101,
        role: "peer-1",
        startedAt: new Date().toISOString(),
      },
    ];

    stopManagedProcesses(entries, { dryRun: true });
    assert.equal(childProcessMocks.execFileSync.mock.calls.length, 0);

    childProcessMocks.execFileSync.mockImplementation(
      (cmd: string, args?: string[]) => {
        if (cmd === "taskkill") {
          if (args?.includes("202")) {
            throw new Error("already exited");
          }
          return "";
        }
        const joined = (args ?? []).join(" ");
        if (joined.includes("ProcessId=201")) {
          return "C:\\pwsh.exe|pwsh.exe run-123";
        }
        if (joined.includes("ProcessId=202")) {
          return "C:\\pwsh.exe|pwsh.exe logValheim.ps1";
        }
        if (joined.includes("ProcessId=100")) {
          return "C:\\server\\valheim_server.exe|valheim_server.exe";
        }
        if (joined.includes("ProcessId=101")) {
          return "no-separator-output";
        }
        if (joined.includes("ProcessId=300")) {
          return "C:\\pwsh.exe|pwsh.exe launch-dedicated-server.ps1";
        }
        return "";
      },
    );

    stopManagedProcesses(entries, {
      extraExecutables: ["C:\\extra\\app.exe"],
    });
    const taskkills = childProcessMocks.execFileSync.mock.calls.filter(
      (call) => call[0] === "taskkill",
    );
    assert.equal(taskkills.length, 4);
    const wtCloseCalls = childProcessMocks.execFileSync.mock.calls.filter(
      (call) =>
        Array.isArray(call[1]) &&
        call[1].some(
          (arg) =>
            typeof arg === "string" &&
            arg.includes("Add-Type -Path") &&
            arg.includes("LauncherWtWindowCloser.cs") &&
            arg.includes("LauncherWtWindowCloser]::CloseLauncherWindows()"),
        ),
    );
    assert.equal(wtCloseCalls.length, 1);
  });

  it("clears log files with retry on EBUSY and rethrows non-retryable errors", () => {
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "multipeer-clear-"));
    const file = path.join(temp, "test.log");
    try {
      fs.writeFileSync(file, "old content");
      clearLogFile(file);
      assert.equal(fs.readFileSync(file, "utf8"), "");

      const originalWrite = fs.writeFileSync;
      let attempts = 0;
      vi.spyOn(fs, "writeFileSync").mockImplementation((...args) => {
        attempts += 1;
        if (attempts < 3) {
          const err = new Error("busy") as NodeJS.ErrnoException;
          err.code = "EBUSY";
          throw err;
        }
        return originalWrite.apply(
          fs,
          args as Parameters<typeof fs.writeFileSync>,
        );
      });
      clearLogFile(file);
      assert.equal(attempts, 3);

      vi.restoreAllMocks();
      vi.spyOn(Atomics, "wait").mockImplementation(() => "ok");
      vi.spyOn(fs, "writeFileSync").mockImplementation(() => {
        const err = new Error("locked") as NodeJS.ErrnoException;
        err.code = "EPERM";
        throw err;
      });
      assert.throws(() => clearLogFile(file), /remained locked/);

      vi.spyOn(fs, "writeFileSync").mockImplementation(() => {
        const err = new Error("missing") as NodeJS.ErrnoException;
        err.code = "ENOENT";
        throw err;
      });
      assert.throws(() => clearLogFile(file), /missing/);
    } finally {
      vi.restoreAllMocks();
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });

  it("streams logs for all roles and exits cleanly on SIGINT", () => {
    assert.throws(() => streamLogs([]), /No active MultiPeer process ledger/);

    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "multipeer-stream-"));
    const logs = {
      client: path.join(temp, "client.log"),
      dedicated: path.join(temp, "dedicated.log"),
      host: path.join(temp, "host.log"),
      peer1: path.join(temp, "peer1.log"),
      peer2: path.join(temp, "peer2.log"),
    };
    const stdoutSpy = vi
      .spyOn(process.stdout, "write")
      .mockImplementation(() => true);
    const exitSpy = vi
      .spyOn(process, "exit")
      .mockImplementation((() => undefined) as never);
    try {
      fs.writeFileSync(logs.dedicated, "server line\n");
      fs.writeFileSync(logs.host, "host line\n");
      fs.writeFileSync(logs.peer1, "peer1 line\n");
      fs.writeFileSync(logs.peer2, "peer2 line\n");
      fs.writeFileSync(logs.client, "client line\n");

      streamLogs([
        {
          executable: "s.exe",
          logs: { player: logs.dedicated },
          pid: 1,
          role: "dedicated",
          startedAt: "",
        },
        {
          character: "HostChar",
          executable: "g.exe",
          logs: { player: logs.host },
          pid: 2,
          role: "host",
          startedAt: "",
        },
        {
          character: "P1",
          executable: "g.exe",
          logs: { bepinex: path.join(temp, "missing.log"), player: logs.peer1 },
          pid: 3,
          role: "peer-1",
          startedAt: "",
        },
        {
          character: "P2",
          executable: "g.exe",
          logs: { player: logs.peer2 },
          pid: 4,
          role: "peer-2",
          startedAt: "",
        },
        {
          executable: "g.exe",
          logs: { player: logs.client },
          pid: 5,
          role: "client",
          startedAt: "",
        },
      ]);

      assert.ok(stdoutSpy.mock.calls.length >= 5);
      process.emit("SIGINT");
      assert.equal(exitSpy.mock.calls.length, 1);
      assert.equal(exitSpy.mock.calls[0][0], 0);
    } finally {
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });

  it("runs launch() in dryRun, noLaunch (multipeer & clientServer), and full launch modes", async () => {
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "multipeer-launch-"));
    const profileRoot = path.join(temp, "profiles");
    const sourceProfile = path.join(profileRoot, "source");
    const saveSource = path.join(temp, "saves");
    const gamePath = path.join(temp, "game");
    const serverPath = path.join(temp, "server");

    try {
      fs.mkdirSync(
        path.join(sourceProfile, "BepInEx", "plugins", "bdew-QuickConnect"),
        {
          recursive: true,
        },
      );
      fs.writeFileSync(
        path.join(
          sourceProfile,
          "BepInEx",
          "plugins",
          "bdew-QuickConnect",
          "QuickConnect.dll",
        ),
        "",
      );
      fs.mkdirSync(path.join(saveSource, "characters_local"), {
        recursive: true,
      });
      fs.writeFileSync(
        path.join(saveSource, "characters_local", "Tester.fch"),
        "",
      );
      fs.writeFileSync(
        path.join(saveSource, "characters_local", "Peer1.fch"),
        "",
      );
      fs.writeFileSync(
        path.join(saveSource, "characters_local", "Peer2.fch"),
        "",
      );
      fs.mkdirSync(path.join(saveSource, "worlds_local", "TestWorld"), {
        recursive: true,
      });
      fs.writeFileSync(
        path.join(saveSource, "worlds_local", "TestWorld", "TestWorld.db"),
        "",
      );
      fs.mkdirSync(gamePath, { recursive: true });
      fs.mkdirSync(serverPath, { recursive: true });
      fs.writeFileSync(path.join(gamePath, "valheim.exe"), "");
      fs.writeFileSync(path.join(serverPath, "valheim_server.exe"), "");

      const logSpy = vi.spyOn(console, "log").mockImplementation(() => {});
      const dryPlan = await launch(baseOptions({ dryRun: true }));
      assert.equal(dryPlan.length, 3);
      assert.ok(logSpy.mock.calls.length >= 1);

      // noLaunch in multipeer mode (creates clones, writes configs, seeds saves)
      const mpOptions = baseOptions({
        adminCharacters: ["Peer1"],
        gamePath,
        includeOriginal: true,
        mode: "multipeer",
        noLaunch: true,
        originalCharacter: "Tester",
        peerCharacters: ["Peer1", "Peer2"],
        peers: 2,
        platformId: "76561198000000001",
        profile: "source",
        profileRoot,
        saveSource,
        serverPath,
        serverSaveDir: saveSource,
        world: "TestWorld",
      });
      await launch(mpOptions);
      assert.equal(
        fs.existsSync(
          path.join(
            profileRoot,
            "source.multipeer-1",
            "BepInEx",
            "config",
            "zolantris.DirectWorld.cfg",
          ),
        ),
        true,
      );
      assert.equal(
        fs.existsSync(
          path.join(
            serverPath,
            "BepInEx",
            "config",
            "zolantris.MultiPeer.Admins.cfg",
          ),
        ),
        true,
      );

      // Re-run with recreate: true and also test clientServer noLaunch
      await launch({ ...mpOptions, recreate: true });
      await launch(
        baseOptions({
          character: "Tester",
          gamePath,
          mode: "clientServer",
          noLaunch: true,
          profile: "source",
          profileRoot,
          saveSource,
          serverPath,
          serverSaveDir: saveSource,
          world: "TestWorld",
        }),
      );

      // Full multipeer launch with wt.exe available
      let psCallCount = 0;
      childProcessMocks.execFileSync.mockImplementation(
        (_cmd: string, args?: string[]) => {
          const joined = (args ?? []).join(" ");
          if (joined.includes("GetFullPath")) {
            return "4200\n";
          }
          if (joined.includes("ParentProcessId")) {
            return "pwsh.exe|4200\nWindowsTerminal.exe|4100\n";
          }
          if (joined.includes("ProcessId=4100")) {
            return "pwsh.exe";
          }
          if (joined.includes("Name='pwsh.exe'")) {
            psCallCount += 1;
            return psCallCount === 1 ? "100\n" : "100\n500\n";
          }
          return "";
        },
      );
      let nextPid = 6000;
      childProcessMocks.spawn.mockImplementation(
        (exe: string, spawnArgs: string[]) => {
          const pid = nextPid++;
          if (exe === "wt.exe") {
            const bepinexLog = path.join(
              serverPath,
              "BepInEx",
              "LogOutput.log",
            );
            fs.mkdirSync(path.dirname(bepinexLog), { recursive: true });
            fs.writeFileSync(
              bepinexLog,
              "[MultiPeerVerify] serverWorld=TestWorld worldUid=4242 seed=ABC\nZNet.LoadWorld: TestWorld (TestWorld), save number 1\n",
            );
          } else {
            const logIdx = spawnArgs.indexOf("-logFile");
            if (logIdx >= 0 && spawnArgs[logIdx + 1]) {
              const charName = pid === 6001 ? "Peer1" : "Peer2";
              fs.writeFileSync(
                spawnArgs[logIdx + 1],
                `[MultiPeerVerify] connected=true character=${charName} world=TestWorld worldUid=4242\n`,
              );
            }
          }
          return { pid, unref: vi.fn() };
        },
      );

      await launch({
        ...mpOptions,
        includeOriginal: false,
        noLaunch: false,
        peerLaunchDelaySeconds: 1,
        readyTimeoutSeconds: 5,
        recreate: false,
      });

      // Stale OnApplicationQuit in source LogOutput.log must be cleared before launching recreated peers
      fs.mkdirSync(path.join(sourceProfile, "BepInEx"), { recursive: true });
      fs.writeFileSync(
        path.join(sourceProfile, "BepInEx", "LogOutput.log"),
        "Game - OnApplicationQuit\n",
      );
      nextPid = 6000;
      await launch({
        ...mpOptions,
        includeOriginal: false,
        noLaunch: false,
        peerLaunchDelaySeconds: 0,
        readyTimeoutSeconds: 5,
        recreate: true,
      });

      // Full clientServer launch without wt.exe (fallback direct spawn)
      childProcessMocks.spawnSync.mockReturnValue({ status: 1 });
      childProcessMocks.spawn.mockImplementation(
        (_exe: string, spawnArgs: string[]) => {
          const pid = nextPid++;
          const logIdx = spawnArgs.indexOf("-logFile");
          if (logIdx >= 0 && spawnArgs[logIdx + 1]) {
            fs.writeFileSync(
              spawnArgs[logIdx + 1],
              "[MultiPeerVerify] connected=true character=Tester world=TestWorld worldUid=4242\n",
            );
          }
          return { pid, unref: vi.fn() };
        },
      );
      await launch(
        baseOptions({
          character: "Tester",
          gamePath,
          mode: "clientServer",
          noLaunch: false,
          profile: "source",
          profileRoot,
          readyTimeoutSeconds: 5,
          saveSource,
          serverPath,
          serverSaveDir: saveSource,
          world: "TestWorld",
        }),
      );
    } finally {
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });

  it("handles startPlan failure paths (missing exe, missing pid, peer failure)", async () => {
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "multipeer-fail-"));
    const profileRoot = path.join(temp, "profiles");
    const sourceProfile = path.join(profileRoot, "source");
    const saveSource = path.join(temp, "saves");
    const gamePath = path.join(temp, "game");
    const serverPath = path.join(temp, "server");
    try {
      fs.mkdirSync(sourceProfile, { recursive: true });
      fs.mkdirSync(path.join(saveSource, "characters_local"), {
        recursive: true,
      });
      fs.writeFileSync(
        path.join(saveSource, "characters_local", "Tester.fch"),
        "",
      );
      fs.mkdirSync(path.join(saveSource, "worlds_local", "TestWorld"), {
        recursive: true,
      });
      fs.writeFileSync(
        path.join(saveSource, "worlds_local", "TestWorld", "TestWorld.db"),
        "",
      );
      fs.mkdirSync(gamePath, { recursive: true });
      fs.mkdirSync(serverPath, { recursive: true });

      const opts = baseOptions({
        character: "Tester",
        gamePath,
        mode: "singleplayer",
        originalCharacter: "Tester",
        profile: "source",
        profileRoot,
        saveSource,
        serverPath,
        serverSaveDir: saveSource,
        world: "TestWorld",
      });

      // Missing executable
      await assert.rejects(() => launch(opts), /Executable does not exist/);

      // Missing PID
      fs.writeFileSync(path.join(gamePath, "valheim.exe"), "");
      childProcessMocks.spawn.mockReturnValue({
        pid: undefined,
        unref: vi.fn(),
      });
      await assert.rejects(() => launch(opts), /no process ID was returned/);

      // Peer connection failure in clientServer
      fs.writeFileSync(path.join(serverPath, "valheim_server.exe"), "");
      childProcessMocks.spawnSync.mockReturnValue({ status: 1 });
      childProcessMocks.spawn.mockImplementation(
        (_exe: string, spawnArgs: string[]) => {
          const logIdx = spawnArgs.indexOf("-logFile");
          if (logIdx >= 0 && spawnArgs[logIdx + 1]) {
            fs.writeFileSync(
              spawnArgs[logIdx + 1],
              "DirectWorld exhausted connection retries\n",
            );
          }
          return { pid: 7001, unref: vi.fn() };
        },
      );
      await assert.rejects(
        () => launch({ ...opts, mode: "clientServer" }),
        /failed to connect during startup/,
      );
    } finally {
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });

  it("prints copy-paste log paths per dedicated server and peer", () => {
    const logSpy = vi.spyOn(console, "log").mockImplementation(() => {});
    printLogPaths([
      {
        role: "peer-2",
        character: "MP-B",
        logs: {
          bepinex: "C:\\profiles\\Peer2\\BepInEx\\LogOutput.log",
          player: "C:\\logs\\peer2\\Player.log",
        },
      },
      {
        role: "dedicated",
        character: undefined,
        logs: {
          bepinex: "C:\\server\\BepInEx\\LogOutput.log",
          player: "C:\\logs\\server\\Player.log",
        },
      },
    ]);

    const output = logSpy.mock.calls.flat().join("\n");
    assert.match(output, /dedicated BepInEx: C:\\server\\BepInEx\\LogOutput\.log/);
    assert.match(output, /peer-2 \(MP-B\) BepInEx: C:\\profiles\\Peer2\\BepInEx\\LogOutput\.log/);
  });

  it("dispatches main() commands for help, status, stop, logs, verify, and launch", async () => {
    const logSpy = vi.spyOn(console, "log").mockImplementation(() => {});
    await main(["--help"]);
    assert.ok(logSpy.mock.calls.length >= 2);

    await main(["stop"]);
    await main(["status"]);
    await assert.rejects(
      () => main(["logs"]),
      /No active MultiPeer process ledger/,
    );
    await assert.rejects(
      () => main(["verify"]),
      /No active MultiPeer process ledger/,
    );
    await main([
      "launch",
      "singleplayer",
      "-World",
      "TestWorld",
      "-Character",
      "Tester",
      "-DryRun",
    ]);
  });

  it("verifies plugin DLL hashes match between dedicated server, client, and multipeer clones", async () => {
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "launcher-dll-hash-"));
    try {
      const serverPath = path.join(temp, "server");
      const profileRoot = path.join(temp, "profiles");
      const savesRoot = path.join(temp, "saves");
      const sourcePlugins = path.join(
        profileRoot,
        "source",
        "BepInEx",
        "plugins",
        "zolantris-ValheimRAFT",
      );
      const serverPlugins = path.join(
        serverPath,
        "BepInEx",
        "plugins",
        "zolantris-ValheimRAFT",
      );
      const clientOnlyDir = path.join(
        profileRoot,
        "source",
        "BepInEx",
        "plugins",
        "zolantris-ClientOnly",
      );
      fs.mkdirSync(sourcePlugins, { recursive: true });
      fs.mkdirSync(serverPlugins, { recursive: true });
      fs.mkdirSync(clientOnlyDir, { recursive: true });
      fs.mkdirSync(path.join(savesRoot, "characters_local"), {
        recursive: true,
      });
      fs.mkdirSync(path.join(savesRoot, "worlds_local", "TestWorld"), {
        recursive: true,
      });
      fs.writeFileSync(
        path.join(savesRoot, "characters_local", "Tester.fch"),
        "char",
      );
      fs.writeFileSync(
        path.join(savesRoot, "worlds_local", "TestWorld", "TestWorld.db"),
        "world",
      );

      // Identical DLL on server and client + extra client-only DLL => passes
      fs.writeFileSync(path.join(sourcePlugins, "ValheimVehicles.dll"), "v2");
      fs.writeFileSync(path.join(serverPlugins, "ValheimVehicles.dll"), "v2");
      fs.writeFileSync(path.join(clientOnlyDir, "ClientOnly.dll"), "client");

      const dedicatedOpts = baseOptions({
        mode: "clientDedicated",
        profileRoot,
        saveSource: savesRoot,
        serverPath,
        serverSaveDir: savesRoot,
      });
      assert.doesNotThrow(() =>
        assertPluginDllHashesMatch(
          dedicatedOpts,
          createLaunchPlan(dedicatedOpts),
          false,
        ),
      );

      // Stale DLL on dedicated server => throws and prevents launch() from spawning
      fs.writeFileSync(path.join(serverPlugins, "ValheimVehicles.dll"), "v1");
      assert.throws(
        () =>
          assertPluginDllHashesMatch(
            dedicatedOpts,
            createLaunchPlan(dedicatedOpts),
            false,
          ),
        /Plugin DLL hash mismatch[\s\S]*ValheimVehicles\.dll/,
      );
      childProcessMocks.spawn.mockClear();
      await assert.rejects(
        () => launch(dedicatedOpts),
        /Plugin DLL hash mismatch/,
      );
      assert.equal(childProcessMocks.spawn.mock.calls.length, 0);

      // Singleplayer does not require server hash matching
      const spOpts = baseOptions({
        mode: "singleplayer",
        profileRoot,
        serverPath,
      });
      assert.doesNotThrow(() =>
        assertPluginDllHashesMatch(spOpts, createLaunchPlan(spOpts), true),
      );

      // Multipeer stale peer clone => throws when checkPreparedPeers is true
      fs.writeFileSync(path.join(serverPlugins, "ValheimVehicles.dll"), "v2");
      const mpOpts = baseOptions({
        mode: "multipeer",
        peerCharacters: ["Peer1_Tester"],
        peers: 1,
        profileRoot,
        serverPath,
      });
      const mpPlan = createLaunchPlan(mpOpts);
      const peer1 = mpPlan.find((item) => item.role === "peer-1");
      assert.ok(peer1?.profilePath);
      const peer1Plugins = path.join(
        peer1.profilePath,
        "BepInEx",
        "plugins",
        "zolantris-ValheimRAFT",
      );
      fs.mkdirSync(peer1Plugins, { recursive: true });
      fs.writeFileSync(
        path.join(peer1Plugins, "ValheimVehicles.dll"),
        "stale-peer",
      );
      assert.throws(
        () => assertPluginDllHashesMatch(mpOpts, mpPlan, true),
        /Plugin DLL hash mismatch[\s\S]*peer-1/,
      );
    } finally {
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });
});

describe("multipeer window title and layout persistence", () => {
  afterEach(() => {
    childProcessMocks.execFileSync.mockReset();
    childProcessMocks.spawn.mockReset();
    vi.restoreAllMocks();
  });

  it("assigns peer number and name titles to multipeer clients only", () => {
    assert.equal(formatClientWindowTitle(1, "MP-A"), "Valheim - Peer 1 (MP-A)");
    assert.equal(formatClientWindowTitle(2, ""), "Valheim - Peer 2");

    const mpPlan = createLaunchPlan(
      baseOptions({
        includeOriginal: true,
        mode: "multipeer",
        originalCharacter: "HostHero",
        peerCharacters: ["MP-A", "MP-B"],
        peers: 2,
      }),
    );
    const dedicated = mpPlan.find((item) => item.role === "dedicated");
    const peer1 = mpPlan.find((item) => item.role === "peer-1");
    const peer2 = mpPlan.find((item) => item.role === "peer-2");
    const original = mpPlan.find((item) => item.role === "client");

    assert.equal(dedicated?.windowTitle, undefined);
    assert.equal(dedicated?.windowKey, undefined);
    assert.equal(peer1?.windowTitle, "Valheim - Peer 1 (MP-A)");
    assert.equal(peer1?.windowKey, "peer-1");
    assert.equal(peer2?.windowTitle, "Valheim - Peer 2 (MP-B)");
    assert.equal(peer2?.windowKey, "peer-2");
    assert.equal(original?.windowTitle, "Valheim - Peer 0 (HostHero)");
    assert.equal(original?.windowKey, "original");

    const lanPlan = createLaunchPlan(
      baseOptions({
        hostMode: "lan",
        includeOriginal: true,
        mode: "multipeer",
        originalCharacter: "LanHost",
        peerCharacters: ["MP-A"],
        peers: 1,
      }),
    );
    const lanHost = lanPlan.find((item) => item.role === "host");
    assert.equal(lanHost?.windowTitle, "Valheim - Peer 0 (LanHost)");
    assert.equal(lanHost?.windowKey, "host");

    const spPlan = createLaunchPlan(baseOptions({ mode: "singleplayer" }));
    assert.equal(spPlan[0]?.windowTitle, undefined);
  });

  it("parses, loads, and saves valid window layouts including negative multi-monitor coordinates", () => {
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "launcher-layouts-"));
    try {
      const filePath = path.join(temp, "window-layouts.json");
      assert.deepEqual(loadWindowLayouts(filePath), {});

      assert.deepEqual(parseWindowRect("-1920,100,1280,720"), {
        height: 720,
        width: 1280,
        x: -1920,
        y: 100,
      });
      assert.equal(parseWindowRect("0,0,0,720"), undefined);
      assert.equal(parseWindowRect("bad"), undefined);

      saveWindowLayouts(
        {
          "peer-1": { height: 720, width: 1280, x: 50, y: 60 },
          "peer-2": { height: 720, width: 1280, x: -1200, y: 60 },
        },
        filePath,
      );
      assert.deepEqual(loadWindowLayouts(filePath), {
        "peer-1": { height: 720, width: 1280, x: 50, y: 60 },
        "peer-2": { height: 720, width: 1280, x: -1200, y: 60 },
      });

      fs.writeFileSync(
        filePath,
        JSON.stringify({
          bad: { height: -10, width: 100, x: 0, y: 0 },
          "peer-1": { height: 800, width: 1000, x: 10, y: 20 },
        }),
        "utf8",
      );
      assert.deepEqual(loadWindowLayouts(filePath), {
        "peer-1": { height: 800, width: 1000, x: 10, y: 20 },
      });

      assert.equal(getWindowLayoutKey({ role: "dedicated" }), undefined);
      assert.equal(getWindowLayoutKey({ role: "peer-3" }), "peer-3");
      assert.equal(getWindowLayoutKey({ role: "host" }), "host");
      assert.equal(getWindowLayoutKey({ role: "client" }), "original");
    } finally {
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });

  it("captures managed client window rects and merges them without losing inactive peers", () => {
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "launcher-capture-"));
    try {
      const filePath = path.join(temp, "window-layouts.json");
      saveWindowLayouts(
        {
          "peer-3": { height: 600, width: 800, x: 300, y: 300 },
        },
        filePath,
      );

      childProcessMocks.execFileSync.mockReturnValue(
        "peer-1|100,120,1024,768\npeer-2|1150,120,1024,768\n",
      );

      const entries: ProcessLedgerEntry[] = [
        {
          executable: "C:\\server\\valheim_server.exe",
          pid: 1000,
          role: "dedicated",
          startedAt: new Date().toISOString(),
        },
        {
          character: "MP-A",
          executable: "C:\\game\\valheim.exe",
          pid: 2001,
          role: "peer-1",
          startedAt: new Date().toISOString(),
          windowKey: "peer-1",
        },
        {
          character: "MP-B",
          executable: "C:\\game\\valheim.exe",
          pid: 2002,
          role: "peer-2",
          startedAt: new Date().toISOString(),
          windowKey: "peer-2",
        },
      ];

      const merged = captureManagedWindowLayouts(entries, filePath);
      assert.deepEqual(merged, {
        "peer-1": { height: 768, width: 1024, x: 100, y: 120 },
        "peer-2": { height: 768, width: 1024, x: 1150, y: 120 },
        "peer-3": { height: 600, width: 800, x: 300, y: 300 },
      });
      assert.deepEqual(loadWindowLayouts(filePath), merged);
    } finally {
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });

  it("configures spawned client window title and saved layout", () => {
    childProcessMocks.execFileSync.mockReturnValue("True\n");
    const applied = configureClientWindow(
      4321,
      "Valheim - Peer 1 (O'Brien)",
      { height: 720, width: 1280, x: 40, y: 50 },
      5000,
    );
    assert.equal(applied, true);
    const command = String(
      childProcessMocks.execFileSync.mock.calls[0]?.[1]?.[2],
    );
    assert.match(
      command,
      /ConfigureProcessWindow\(4321, 'Valheim - Peer 1 \(O''Brien\)', 40, 50, 1280, 720, \$true, 5000\)/,
    );
  });

  it("applies saved window layout on multipeer launch", async () => {
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "launcher-mp-win-"));
    const layoutsFile = windowLayoutsPath();
    const hadExistingLayouts = fs.existsSync(layoutsFile);
    const previousLayoutsContent = hadExistingLayouts
      ? fs.readFileSync(layoutsFile, "utf8")
      : undefined;
    const ledgerFile = path.join(process.cwd(), ".multipeer", "processes.json");
    const hadExistingLedger = fs.existsSync(ledgerFile);
    const previousLedgerContent = hadExistingLedger
      ? fs.readFileSync(ledgerFile, "utf8")
      : undefined;
    try {
      saveWindowLayouts({
        "peer-1": { height: 700, width: 1100, x: 15, y: 25 },
      });

      const gameDir = path.join(temp, "game");
      const serverDir = path.join(temp, "server");
      const profilesDir = path.join(temp, "profiles");
      const savesDir = path.join(temp, "saves");
      fs.mkdirSync(gameDir, { recursive: true });
      fs.mkdirSync(serverDir, { recursive: true });
      fs.mkdirSync(path.join(profilesDir, "source", "BepInEx", "plugins"), {
        recursive: true,
      });
      fs.mkdirSync(path.join(savesDir, "characters_local"), {
        recursive: true,
      });
      fs.mkdirSync(path.join(savesDir, "worlds_local", "TestWorld"), {
        recursive: true,
      });
      fs.writeFileSync(path.join(gameDir, "valheim.exe"), "");
      fs.writeFileSync(path.join(serverDir, "valheim_server.exe"), "");
      fs.writeFileSync(path.join(savesDir, "characters_local", "MP-A.fch"), "");
      fs.writeFileSync(
        path.join(savesDir, "worlds_local", "TestWorld", "TestWorld.db"),
        "",
      );

      let nextPid = 8100;
      childProcessMocks.spawn.mockImplementation((exe: string) => {
        const pid = nextPid++;
        if (String(exe).endsWith("valheim.exe")) {
          const logPath = path.join(
            process.cwd(),
            ".multipeer",
            "logs",
            "peer-1",
            "Player.log",
          );
          fs.mkdirSync(path.dirname(logPath), { recursive: true });
          fs.writeFileSync(
            logPath,
            "[MultiPeerVerify] connected=true character=MP-A world=TestWorld worldUid=99\n",
          );
        }
        return { pid, unref: vi.fn() };
      });

      const windowCommands: string[] = [];
      childProcessMocks.execFileSync.mockImplementation(
        (_exe: string, args: string[]) => {
          const cmd = args.join(" ");
          if (cmd.includes("ConfigureProcessWindow")) {
            windowCommands.push(cmd);
            return "True\n";
          }
          return "";
        },
      );

      await launch(
        baseOptions({
          gamePath: gameDir,
          hostMode: "external",
          mode: "multipeer",
          peerCharacters: ["MP-A"],
          peerLaunchDelaySeconds: 0,
          peers: 1,
          profileRoot: profilesDir,
          readyTimeoutSeconds: 5,
          saveSource: savesDir,
          serverPath: serverDir,
          serverSaveDir: savesDir,
        }),
      );

      assert.equal(windowCommands.length, 2);
      assert.match(
        windowCommands[0],
        /ConfigureProcessWindow\(\d+, 'Valheim - Peer 1 \(MP-A\)', 15, 25, 1100, 700, \$true, 15000\)/,
      );
      assert.match(
        windowCommands[1],
        /ConfigureProcessWindow\(\d+, 'Valheim - Peer 1 \(MP-A\)', 15, 25, 1100, 700, \$true, 2000\)/,
      );
    } finally {
      if (hadExistingLayouts && previousLayoutsContent !== undefined) {
        fs.writeFileSync(layoutsFile, previousLayoutsContent, "utf8");
      } else if (fs.existsSync(layoutsFile)) {
        fs.rmSync(layoutsFile, { force: true });
      }
      if (hadExistingLedger && previousLedgerContent !== undefined) {
        fs.writeFileSync(ledgerFile, previousLedgerContent, "utf8");
      } else if (fs.existsSync(ledgerFile)) {
        fs.rmSync(ledgerFile, { force: true });
      }
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });

  it("supports snapshot and restoreSnapshot commands for active managed windows", () => {
    assert.equal(parseLauncherArgs(["launch", "snapshot"]).command, "snapshot");
    assert.equal(
      parseLauncherArgs(["restoreSnapshot"]).command,
      "restoreSnapshot",
    );
    assert.equal(
      parseLauncherArgs(["launch", "restore-snapshot"]).command,
      "restoreSnapshot",
    );

    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "launcher-snap-"));
    try {
      const filePath = path.join(temp, "window-layouts.json");
      assert.throws(
        () => snapshotWindowLayouts([], filePath),
        /No active MultiPeer process ledger/,
      );
      assert.throws(
        () => restoreWindowLayouts([], filePath),
        /No active MultiPeer process ledger/,
      );

      const entries: ProcessLedgerEntry[] = [
        {
          executable: "C:\\server\\valheim_server.exe",
          pid: 1000,
          role: "dedicated",
          startedAt: new Date().toISOString(),
        },
        {
          character: "MP-A",
          executable: "C:\\game\\valheim.exe",
          pid: 3001,
          role: "peer-1",
          startedAt: new Date().toISOString(),
          windowKey: "peer-1",
        },
      ];

      childProcessMocks.execFileSync.mockReturnValue(
        "peer-1|250,300,1200,800\n",
      );
      const snapped = snapshotWindowLayouts(entries, filePath);
      assert.deepEqual(snapped, {
        "peer-1": { height: 800, width: 1200, x: 250, y: 300 },
      });

      childProcessMocks.execFileSync.mockReturnValue("True\n");
      const restored = restoreWindowLayouts(entries, filePath);
      assert.deepEqual(restored, ["peer-1"]);
      const cmd = String(
        childProcessMocks.execFileSync.mock.calls[1]?.[1]?.[2] ?? "",
      );
      assert.match(
        cmd,
        /ConfigureProcessWindow\(3001, 'Valheim - Peer 1 \(MP-A\)', 250, 300, 1200, 800, \$true, 2000\)/,
      );
    } finally {
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });

  it("writes AllowCreateWorld=true only for host role in DirectWorld config", () => {
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "launcher-allow-create-"));
    try {
      writeDirectWorldConfig(
        temp,
        baseOptions({ allowCreateWorld: true, world: "zolraft" }),
        "host",
        { character: "HostChar", fake: false, id: 0 },
      );
      const cfgPath = path.join(temp, "BepInEx", "config", "zolantris.DirectWorld.cfg");
      const hostCfg = fs.readFileSync(cfgPath, "utf8");
      assert.match(hostCfg, /AllowCreateWorld\s*=\s*true/i);

      writeDirectWorldConfig(
        temp,
        baseOptions({ allowCreateWorld: true, world: "zolraft" }),
        "client",
        { character: "JoinChar", fake: true, id: 1 },
      );
      const clientCfg = fs.readFileSync(cfgPath, "utf8");
      assert.match(clientCfg, /AllowCreateWorld\s*=\s*false/i);

      writeDirectWorldConfig(
        temp,
        baseOptions({ allowCreateWorld: false, world: "zolraft" }),
        "host",
        { character: "HostChar", fake: false, id: 0 },
      );
      const hostDisabledCfg = fs.readFileSync(cfgPath, "utf8");
      assert.match(hostDisabledCfg, /AllowCreateWorld\s*=\s*false/i);
    } finally {
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });

  it("resolves clientHost and clientServer -HostMode lan as first-player LAN host with no dedicated server", () => {
    const hostOpts = parseLauncherArgs([
      "launch",
      "clientHost",
      "-World",
      "zolraft",
      "-Character",
      "HostChar",
      "-AllowCreateWorld",
    ]);
    assert.equal(hostOpts.mode, "multipeer");
    assert.equal(hostOpts.hostMode, "lan");
    assert.equal(hostOpts.includeOriginal, true);
    assert.equal(hostOpts.peers, 1);
    assert.equal(hostOpts.allowCreateWorld, true);
    assert.ok(hostOpts.peerCharacters.length >= 1);

    const plan = createLaunchPlan(hostOpts);
    assert.equal(plan.some((item) => item.role === "dedicated"), false);
    assert.equal(plan.some((item) => item.role === "host"), true);
    assert.equal(plan.some((item) => item.role === "peer-1"), true);

    const lanOpts = parseLauncherArgs([
      "launch",
      "clientServer",
      "-HostMode",
      "lan",
      "-World",
      "zolraft",
      "-Character",
      "HostChar",
      "-AllowCreateWorld",
    ]);
    assert.equal(lanOpts.mode, "multipeer");
    assert.equal(lanOpts.hostMode, "lan");
    assert.equal(lanOpts.includeOriginal, true);
    assert.equal(lanOpts.peers, 1);
    assert.equal(lanOpts.allowCreateWorld, true);

    const defaultClientServer = parseLauncherArgs([
      "launch",
      "clientServer",
      "-World",
      "zolraft",
      "-Character",
      "HostChar",
    ]);
    assert.equal(defaultClientServer.mode, "clientServer");
    assert.equal(defaultClientServer.hostMode, "dedicated");
  });

  it("maps clientMode in launcher config to launch topologies and rejects invalid values", () => {
    const temp = fs.mkdtempSync(path.join(os.tmpdir(), "launcher-client-mode-"));
    const configPath = path.join(temp, "launcher.json");
    try {
      fs.writeFileSync(
        configPath,
        JSON.stringify({
          clientMode: "client",
          hostMode: "dedicated",
          peers: 1,
          world: "zolraft",
          character: "Zol",
        }),
      );
      const singleClient = parseLauncherArgs([
        "launch",
        "-Config",
        configPath,
      ]);
      assert.equal(singleClient.mode, "clientServer");
      assert.equal(singleClient.hostMode, "dedicated");

      fs.writeFileSync(
        configPath,
        JSON.stringify({
          clientMode: "client",
          hostMode: "dedicated",
          peers: 3,
          world: "zolraft",
          peerCharacters: ["MP-A", "MP-B", "MP-C"],
        }),
      );
      const multiClient = parseLauncherArgs([
        "launch",
        "-Config",
        configPath,
      ]);
      assert.equal(multiClient.mode, "multipeer");
      assert.equal(multiClient.hostMode, "dedicated");
      assert.equal(multiClient.peers, 3);

      fs.writeFileSync(
        configPath,
        JSON.stringify({
          clientMode: "lanHost",
          world: "zolraft",
          originalCharacter: "Zol",
        }),
      );
      const lanHost = parseLauncherArgs(["launch", "-Config", configPath]);
      assert.equal(lanHost.mode, "multipeer");
      assert.equal(lanHost.hostMode, "lan");
      assert.equal(lanHost.includeOriginal, true);

      fs.writeFileSync(
        configPath,
        JSON.stringify({
          clientMode: "singleplayer",
          world: "zolraft",
          originalCharacter: "Zol",
        }),
      );
      const singleplayer = parseLauncherArgs([
        "launch",
        "-Config",
        configPath,
      ]);
      assert.equal(singleplayer.mode, "singleplayer");

      fs.writeFileSync(
        configPath,
        JSON.stringify({
          clientMode: "bogus",
          world: "zolraft",
        }),
      );
      assert.throws(
        () => parseLauncherArgs(["launch", "-Config", configPath]),
        /Unsupported clientMode 'bogus'/,
      );
    } finally {
      fs.rmSync(temp, { force: true, recursive: true });
    }
  });
});
