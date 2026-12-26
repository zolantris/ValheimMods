import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { describe, expect, it, vi } from "vitest";
import {
  convertToHexiumSubmitPayload,
  createHexiumUploader,
  listZipRootEntries,
  parseArgs,
  publishHexiumSuiteManifest,
  resolveHexiumPackageConfig,
  runHexiumPreFlightGate,
} from "../publish-hexium-suite.mjs";

function makeManifest() {
  return {
    schemaVersion: 1,
    releaseTag: "ValheimVehicles-Suite-v7.0.0",
    packages: [
      { id: "zolantris-ModUtils", version: "1.1.0", dagTierIndex: 0, publishOrder: 0, zipAsset: "modutils.zip" },
      { id: "zolantris-VehicleCore", version: "7.0.0", dagTierIndex: 1, publishOrder: 1, zipAsset: "core.zip" },
      { id: "zolantris-ValheimRAFT", version: "7.0.0", dagTierIndex: 2, publishOrder: 2, zipAsset: "raft.zip" },
    ],
  };
}

/**
 * Builds a minimal valid uncompressed (STORE) ZIP buffer for testing `listZipRootEntries`.
 */
function buildTestZip(entries: Array<{ name: string; content?: string }>) {
  const localParts: Buffer[] = [];
  const centralParts: Buffer[] = [];
  let offset = 0;

  for (const entry of entries) {
    const nameBuf = Buffer.from(entry.name, "utf8");
    const dataBuf = Buffer.from(entry.content ?? "", "utf8");

    const local = Buffer.alloc(30);
    local.writeUInt32LE(0x04034b50, 0);
    local.writeUInt16LE(20, 4);
    local.writeUInt16LE(0, 6);
    local.writeUInt16LE(0, 8);
    local.writeUInt32LE(dataBuf.length, 18);
    local.writeUInt32LE(dataBuf.length, 22);
    local.writeUInt16LE(nameBuf.length, 26);
    local.writeUInt16LE(0, 28);
    localParts.push(local, nameBuf, dataBuf);

    const central = Buffer.alloc(46);
    central.writeUInt32LE(0x02014b50, 0);
    central.writeUInt16LE(20, 4);
    central.writeUInt16LE(20, 6);
    central.writeUInt16LE(0, 8);
    central.writeUInt16LE(0, 10);
    central.writeUInt32LE(dataBuf.length, 20);
    central.writeUInt32LE(dataBuf.length, 24);
    central.writeUInt16LE(nameBuf.length, 28);
    central.writeUInt16LE(0, 30);
    central.writeUInt16LE(0, 32);
    central.writeUInt32LE(offset, 42);
    centralParts.push(central, nameBuf);

    offset += local.length + nameBuf.length + dataBuf.length;
  }

  const centralBuf = Buffer.concat(centralParts);
  const eocd = Buffer.alloc(22);
  eocd.writeUInt32LE(0x06054b50, 0);
  eocd.writeUInt16LE(entries.length, 8);
  eocd.writeUInt16LE(entries.length, 10);
  eocd.writeUInt32LE(centralBuf.length, 12);
  eocd.writeUInt32LE(offset, 16);
  eocd.writeUInt16LE(0, 20);

  return Buffer.concat([...localParts, centralBuf, eocd]);
}

describe("publish-hexium-suite", () => {
  it("resolves hexium.json precedence, thunderstore.json fallback, defaults, and overrides", () => {
    const tmpRoot = fs.mkdtempSync(path.join(os.tmpdir(), "hx-cfg-"));
    try {
      const modHx = path.join(tmpRoot, "src", "ModHx");
      const modTs = path.join(tmpRoot, "src", "ModTs");
      const modDef = path.join(tmpRoot, "src", "ModDef");
      fs.mkdirSync(modHx, { recursive: true });
      fs.mkdirSync(modTs, { recursive: true });
      fs.mkdirSync(modDef, { recursive: true });

      fs.writeFileSync(
        path.join(modHx, "hexium.json"),
        JSON.stringify({
          authorName: "hxteam",
          apiBaseUrl: "https://staging.hexium.gg/api/experimental/",
          communityCategories: { valheim: ["Building", "Vehicles"] },
          hasNsfwContent: false,
        }),
      );
      fs.writeFileSync(
        path.join(modHx, "thunderstore.json"),
        JSON.stringify({ namespace: "tsteam", hasNsfwContent: true }),
      );
      fs.writeFileSync(
        path.join(modTs, "thunderstore.json"),
        JSON.stringify({ namespace: "tsteam", communities: ["valheim"], hasNsfwContent: true }),
      );

      const cfgHx = resolveHexiumPackageConfig(
        { id: "zolantris-ModHx", version: "7.0.0", folder: "src/ModHx", hexiumConfigPath: "src/ModHx/hexium.json" },
        { repoRoot: tmpRoot },
      );
      expect(cfgHx.authorName).toBe("hxteam");
      expect(cfgHx.packageName).toBe("ModHx");
      expect(cfgHx.apiBaseUrl).toBe("https://staging.hexium.gg/api/experimental");
      expect(cfgHx.communityCategories).toEqual({ valheim: ["Building", "Vehicles"] });
      expect(cfgHx.hasNsfwContent).toBe(false);

      const payload = convertToHexiumSubmitPayload(cfgHx, "uuid-123");
      expect(payload).toEqual({
        author_name: "hxteam",
        categories: [],
        communities: ["valheim"],
        has_nsfw_content: false,
        upload_uuid: "uuid-123",
        community_categories: { valheim: ["Building", "Vehicles"] },
      });

      const cfgTs = resolveHexiumPackageConfig(
        { id: "zolantris-ModTs", version: "7.0.0", folder: "src/ModTs" },
        { repoRoot: tmpRoot },
      );
      expect(cfgTs.authorName).toBe("tsteam");
      expect(cfgTs.hasNsfwContent).toBe(true);

      const cfgDef = resolveHexiumPackageConfig(
        { id: "zolantris-ModDef", version: "7.0.0", folder: "src/ModDef" },
        { repoRoot: tmpRoot, authorNameOverride: "cliteam", apiBaseUrlOverride: "https://cli.hexium.gg/api/experimental/" },
      );
      expect(cfgDef.authorName).toBe("cliteam");
      expect(cfgDef.apiBaseUrl).toBe("https://cli.hexium.gg/api/experimental");
      expect(cfgDef.communityCategories).toEqual({ valheim: ["Client & Server", "Open Source"] });
    } finally {
      fs.rmSync(tmpRoot, { recursive: true, force: true });
    }
  });

  it("validates ZIP root entries and pre-flight gate checks", async () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "hx-zip-"));
    try {
      const validZip = path.join(tmpDir, "modutils.zip");
      fs.writeFileSync(
        validZip,
        buildTestZip([
          { name: "manifest.json", content: "{}" },
          { name: "README.md", content: "# Hi" },
          { name: "icon.png", content: "png" },
          { name: "nested/ignored.txt", content: "x" },
        ]),
      );
      const roots = listZipRootEntries(validZip);
      expect(roots.has("manifest.json")).toBe(true);
      expect(roots.has("readme.md")).toBe(true);
      expect(roots.has("icon.png")).toBe(true);
      expect(roots.has("ignored.txt")).toBe(false);

      const missingIconZip = path.join(tmpDir, "core.zip");
      fs.writeFileSync(
        missingIconZip,
        buildTestZip([
          { name: "manifest.json", content: "{}" },
          { name: "README.md", content: "# Core" },
        ]),
      );

      const manifest = {
        packages: [
          { id: "zolantris-ModUtils", version: "1.1.0", dagTierIndex: 0, publishOrder: 0, zipAsset: "modutils.zip" },
          { id: "zolantris-VehicleCore", version: "7.0.0", dagTierIndex: 1, publishOrder: 1, zipAsset: "core.zip" },
          { id: "zolantris-ValheimRAFT", version: "7.0.0-beta", dagTierIndex: 2, publishOrder: 2, zipAsset: "raft.zip" },
        ],
      };

      const gate = await runHexiumPreFlightGate(manifest, {
        assetsDir: tmpDir,
        checkZipExists: true,
        requireToken: true,
        token: "",
        fetchImpl: vi.fn(async (url: string) => ({
          status: url.includes("ModUtils") ? 200 : 404,
        })),
      });

      expect(gate.ok).toBe(false);
      expect(gate.alreadyLive.has("zolantris-ModUtils")).toBe(true);
      expect(gate.errors.some((e) => e.includes("Missing Hexium API token"))).toBe(true);
      expect(gate.errors.some((e) => e.includes("icon.png"))).toBe(true);
      expect(gate.errors.some((e) => e.includes("non-Hexium SemVer"))).toBe(true);
    } finally {
      fs.rmSync(tmpDir, { recursive: true, force: true });
    }
  });

  it("uploads multi-part archives and aborts upload on failure", async () => {
    const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "hx-up-"));
    try {
      const zipPath = path.join(tmpDir, "pkg.zip");
      fs.writeFileSync(zipPath, Buffer.from("0123456789"));

      const calls: Array<{ method: string; url: string; body?: unknown }> = [];
      const fetchOk = vi.fn(async (url: string, init: { method: string; body?: unknown }) => {
        calls.push({ method: init.method, url, body: init.body });
        if (url.endsWith("/initiate-upload/")) {
          return {
            ok: true,
            status: 200,
            json: async () => ({
              user_media: { uuid: "upload-abc" },
              upload_urls: [
                { part_number: 1, offset: 0, length: 4, url: "https://s3.local/part1" },
                { part_number: 2, offset: 4, length: 6, url: "https://s3.local/part2" },
              ],
            }),
          };
        }
        if (url.startsWith("https://s3.local/")) {
          return {
            ok: true,
            status: 200,
            headers: { get: (k: string) => (k.toLowerCase() === "etag" ? `"etag-${url.slice(-1)}"` : null) },
          };
        }
        if (url.endsWith("/finish-upload/")) {
          return { ok: true, status: 200, json: async () => ({ ok: true }) };
        }
        if (url.endsWith("/submission/submit/")) {
          return { ok: true, status: 200, json: async () => ({ hidden: true }) };
        }
        throw new Error(`Unexpected URL: ${url}`);
      });

      const uploaderOk = createHexiumUploader({
        assetsDir: tmpDir,
        token: "hx-secret",
        fetchImpl: fetchOk as unknown as typeof fetch,
      });

      const res = await uploaderOk({ id: "zolantris-ModUtils", version: "1.1.0", zipAsset: "pkg.zip" });
      expect(res.uploadUuid).toBe("upload-abc");
      expect(res.hidden).toBe(true);
      expect(calls.map((c) => c.method)).toEqual(["POST", "PUT", "PUT", "POST", "POST"]);
      expect(JSON.parse(String(calls[3].body))).toEqual({
        parts: [
          { ETag: '"etag-1"', PartNumber: 1 },
          { ETag: '"etag-2"', PartNumber: 2 },
        ],
      });
      expect(JSON.parse(String(calls[4].body))).toMatchObject({
        author_name: "zolantris",
        upload_uuid: "upload-abc",
      });

      const abortUrls: string[] = [];
      const fetchFail = vi.fn(async (url: string) => {
        if (url.endsWith("/initiate-upload/")) {
          return {
            ok: true,
            status: 200,
            json: async () => ({
              user_media: { uuid: "upload-fail" },
              upload_urls: [{ part_number: 1, offset: 0, length: 10, url: "https://s3.local/fail" }],
            }),
          };
        }
        if (url.startsWith("https://s3.local/")) {
          return { ok: false, status: 500, headers: { get: () => null } };
        }
        if (url.endsWith("/abort-upload/")) {
          abortUrls.push(url);
          return { ok: true, status: 200, json: async () => ({}) };
        }
        throw new Error(`Unexpected URL: ${url}`);
      });

      const uploaderFail = createHexiumUploader({
        assetsDir: tmpDir,
        token: "hx-secret",
        fetchImpl: fetchFail as unknown as typeof fetch,
      });
      await expect(
        uploaderFail({ id: "zolantris-ModUtils", version: "1.1.0", zipAsset: "pkg.zip" }),
      ).rejects.toThrow("HTTP 500");
      expect(abortUrls).toEqual(["https://hexium.gg/api/experimental/usermedia/upload-fail/abort-upload/"]);
    } finally {
      fs.rmSync(tmpDir, { recursive: true, force: true });
    }
  });

  it("publishes bottom-up by tier, skips already-live, halts on failure/timeout, and parses CLI args", async () => {
    const manifest = makeManifest();
    const live = new Set(["zolantris-ModUtils"]);
    const uploaded: string[] = [];

    const okResult = await publishHexiumSuiteManifest(manifest, {
      checkZipExists: false,
      fetchImpl: vi.fn(async (url: string) => ({
        status: [...live].some((id) => url.includes(`/${id.replace("-", "/")}/`)) ? 200 : 404,
      })) as unknown as typeof fetch,
      uploadPackage: vi.fn(async (pkg: { id: string }) => {
        uploaded.push(pkg.id);
        live.add(pkg.id);
      }),
      pollAttempts: 2,
      pollDelayMs: 0,
    });
    expect(okResult.ok).toBe(true);
    expect(uploaded).toEqual(["zolantris-VehicleCore", "zolantris-ValheimRAFT"]);
    expect(manifest.packages[0].submissionState).toBe("skipped_already_live");
    expect(manifest.packages[1].submissionState).toBe("verified_live");
    expect(manifest.packages[2].submissionState).toBe("verified_live");

    const timeoutManifest = makeManifest();
    const timeoutUploaded: string[] = [];
    const timeoutResult = await publishHexiumSuiteManifest(timeoutManifest, {
      checkZipExists: false,
      fetchImpl: vi.fn(async () => ({ status: 404 })) as unknown as typeof fetch,
      uploadPackage: vi.fn(async (pkg: { id: string }) => {
        timeoutUploaded.push(pkg.id);
      }),
      pollAttempts: 2,
      pollDelayMs: 0,
    });
    expect(timeoutResult.ok).toBe(false);
    expect(timeoutResult.haltedReason).toBe("verification_timeout");
    expect(timeoutResult.haltedPackage).toBe("zolantris-ModUtils");
    expect(timeoutUploaded).toEqual(["zolantris-ModUtils"]);

    const failManifest = makeManifest();
    const failResult = await publishHexiumSuiteManifest(failManifest, {
      checkZipExists: false,
      fetchImpl: vi.fn(async () => ({ status: 404 })) as unknown as typeof fetch,
      uploadPackage: vi.fn(async () => {
        throw new Error("boom");
      }),
      maxUploadRetries: 2,
      sleepMs: async () => {},
    });
    expect(failResult.ok).toBe(false);
    expect(failResult.haltedReason).toBe("upload_failed");
    expect(failManifest.packages[0].attemptCount).toBe(2);
    expect(failManifest.packages[0].submissionState).toBe("rejected");

    const dryManifest = makeManifest();
    const dryResult = await publishHexiumSuiteManifest(dryManifest, {
      checkZipExists: false,
      dryRun: true,
      fetchImpl: vi.fn(async () => ({ status: 404 })) as unknown as typeof fetch,
    });
    expect(dryResult.ok).toBe(true);
    expect(dryManifest.packages.every((p) => p.submissionState === "dry_run_ready")).toBe(true);

    expect(
      parseArgs(["--manifest", "m.json", "--assets-dir", "dist", "--author-name", "zol", "--dry-run"]),
    ).toMatchObject({
      manifestPath: "m.json",
      assetsDir: "dist",
      authorName: "zol",
      dryRun: true,
    });
  });
});
