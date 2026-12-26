import { describe, expect, it, vi } from "vitest";
import {
  createTcliUploader,
  groupPackagesByTier,
  parseArgs,
  publishSuiteManifest,
  runPreFlightGate,
  splitPackageId,
} from "../publish-thunderstore-suite.mjs";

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

describe("publish-thunderstore-suite", () => {
  it("parses package IDs and groups packages bottom-up by DAG tier", () => {
    expect(splitPackageId("zolantris-VehicleCore")).toEqual({
      namespace: "zolantris",
      name: "VehicleCore",
    });
    expect(() => splitPackageId("invalid")).toThrow();

    const tiers = groupPackagesByTier(makeManifest().packages);
    expect(tiers.map((t) => t.tierIndex)).toEqual([0, 1, 2]);
  });

  it("halts before uploading any package when pre-flight fails", async () => {
    const manifest = makeManifest();
    manifest.packages[2].version = "7.0.0-beta";
    const uploadPackage = vi.fn();

    const result = await publishSuiteManifest(manifest, {
      checkZipExists: false,
      uploadPackage,
      fetchImpl: vi.fn(async () => ({ status: 404 })),
    });

    expect(result.ok).toBe(false);
    expect(result.haltedReason).toBe("preflight_failed");
    expect(uploadPackage).not.toHaveBeenCalled();
  });

  it("skips already-live packages and verifies each tier before proceeding", async () => {
    const manifest = makeManifest();
    const uploaded: string[] = [];
    const live = new Set(["zolantris-ModUtils"]);

    const fetchImpl = vi.fn(async (url: string) => {
      const hit = [...live].some((id) => url.includes(`/${id.replace("-", "/")}/`));
      return { status: hit ? 200 : 404 };
    });

    const uploadPackage = vi.fn(async (pkg: { id: string }) => {
      uploaded.push(pkg.id);
      live.add(pkg.id);
    });

    const result = await publishSuiteManifest(manifest, {
      checkZipExists: false,
      fetchImpl,
      uploadPackage,
      pollAttempts: 2,
      pollDelayMs: 0,
    });

    expect(result.ok).toBe(true);
    expect(uploaded).toEqual(["zolantris-VehicleCore", "zolantris-ValheimRAFT"]);
    expect(manifest.packages[0].submissionState).toBe("skipped_already_live");
    expect(manifest.packages[1].submissionState).toBe("verified_live");
    expect(manifest.packages[2].submissionState).toBe("verified_live");
  });

  it("halts immediately when an upstream tier fails live verification", async () => {
    const manifest = makeManifest();
    const uploaded: string[] = [];

    const result = await publishSuiteManifest(manifest, {
      checkZipExists: false,
      fetchImpl: vi.fn(async () => ({ status: 404 })),
      uploadPackage: vi.fn(async (pkg: { id: string }) => {
        uploaded.push(pkg.id);
      }),
      pollAttempts: 2,
      pollDelayMs: 0,
    });

    expect(result.ok).toBe(false);
    expect(result.haltedReason).toBe("verification_timeout");
    expect(result.haltedPackage).toBe("zolantris-ModUtils");
    expect(uploaded).toEqual(["zolantris-ModUtils"]);
  });

  it("reports already-live entries in pre-flight gate", async () => {
    const gate = await runPreFlightGate(makeManifest(), {
      checkZipExists: false,
      fetchImpl: vi.fn(async (url: string) => ({
        status: url.includes("ModUtils") ? 200 : 404,
      })),
    });
    expect(gate.ok).toBe(true);
    expect(gate.alreadyLive.has("zolantris-ModUtils")).toBe(true);
  });

  it("fails pre-flight when requireToken is true and token is missing", async () => {
    const gate = await runPreFlightGate(makeManifest(), {
      checkZipExists: false,
      requireToken: true,
      token: "",
      fetchImpl: vi.fn(async () => ({ status: 404 })),
    });
    expect(gate.ok).toBe(false);
    expect(gate.errors.some((e) => e.includes("Missing Thunderstore API token"))).toBe(true);

    const result = await publishSuiteManifest(makeManifest(), {
      checkZipExists: false,
      dryRun: false,
      token: "",
      fetchImpl: vi.fn(async () => ({ status: 404 })),
    });
    expect(result.ok).toBe(false);
    expect(result.haltedReason).toBe("preflight_failed");
    expect(result.errors.some((e) => e.includes("Missing Thunderstore API token"))).toBe(true);
  });

  it("invokes tcli publish with --file and --token via default uploader", async () => {
    const execFileImpl = vi.fn(async () => ({ stdout: "", stderr: "" }));
    const uploader = createTcliUploader({
      assetsDir: "C:/release-assets",
      token: "ts-secret-token",
      execFileImpl,
    });
    await uploader({ zipAsset: "zolantris-ModUtils-1.1.0.zip" });
    expect(execFileImpl).toHaveBeenCalledTimes(1);
    const [cmd, args] = execFileImpl.mock.calls[0];
    expect(cmd).toBe("tcli");
    expect(args[0]).toBe("publish");
    expect(args[1]).toBe("--file");
    expect(args[2]).toContain("zolantris-ModUtils-1.1.0.zip");
    expect(args[3]).toBe("--token");
    expect(args[4]).toBe("ts-secret-token");

    const manifest = makeManifest();
    const live = new Set<string>();
    const result = await publishSuiteManifest(manifest, {
      assetsDir: "C:/release-assets",
      checkZipExists: false,
      token: "ts-secret-token",
      execFileImpl: vi.fn(async (_cmd: string, callArgs: string[]) => {
        const hit = manifest.packages.find((p) => callArgs[2].endsWith(p.zipAsset));
        if (hit) live.add(hit.id);
        return { stdout: "", stderr: "" };
      }),
      fetchImpl: vi.fn(async (url: string) => ({
        status: [...live].some((id) => url.includes(`/${id.replace("-", "/")}/`)) ? 200 : 404,
      })),
      pollAttempts: 2,
      pollDelayMs: 0,
    });
    expect(result.ok).toBe(true);
    expect(parseArgs(["--manifest", "m.json", "--token", "abc", "--dry-run"]).token).toBe("abc");
  });
});
