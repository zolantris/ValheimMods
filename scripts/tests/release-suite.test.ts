import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { describe, expect, it } from "vitest";
import {
  applyReleaseManifest,
  buildFlavorBundlePlan,
  buildReleaseManifest,
  bumpSemVer,
  parseArgs,
  selectPackagesForRelease,
  stageAndPackArchives,
} from "../release-suite.mjs";
import { validateRegistryFile } from "../validate-packages.mjs";

describe("release-suite", () => {
  it("bumps plain MAJOR.MINOR.PATCH versions and rejects invalid strings", () => {
    expect(bumpSemVer("1.2.3", "patch")).toBe("1.2.4");
    expect(bumpSemVer("1.2.3", "minor")).toBe("1.3.0");
    expect(bumpSemVer("1.2.3", "major")).toBe("2.0.0");
    expect(() => bumpSemVer("1.2.3-beta.1", "patch")).toThrow();
    expect(() => bumpSemVer("1.2.3", "invalid")).toThrow();
  });

  it("selects only changed packages on patch/minor and cascades dependents on major", () => {
    const registry = {
      schemaVersion: 1,
      suiteMajorVersion: 7,
      packages: [
        {
          id: "zolantris-ModUtils",
          guid: "zolantris.ModUtils",
          tier: "lib",
          status: "active",
          folder: "src/ModUtils",
          hasCode: true,
          dependsOn: [],
        },
        {
          id: "zolantris-VehicleCore",
          guid: "zolantris.VehicleCore",
          tier: "core",
          status: "active",
          folder: "src/ValheimVehicles",
          hasCode: true,
          dependsOn: ["zolantris-ModUtils"],
        },
        {
          id: "zolantris-ValheimRAFT",
          guid: "zolantris.ValheimRAFT",
          tier: "addon",
          status: "active",
          folder: "src/ValheimRAFT",
          hasCode: true,
          dependsOn: ["zolantris-VehicleCore"],
        },
      ],
    };

    const patchIds = selectPackagesForRelease(registry, {
      changedFiles: ["src/ValheimVehicles/SomeFile.cs"],
      bump: "patch",
    });
    expect(patchIds).toEqual(["zolantris-VehicleCore"]);

    const majorIds = selectPackagesForRelease(registry, {
      changedFiles: ["src/ValheimVehicles/SomeFile.cs"],
      bump: "major",
    });
    expect(majorIds.sort()).toEqual([
      "zolantris-ValheimRAFT",
      "zolantris-VehicleCore",
    ]);
  });

  it("builds a bottom-up ordered umbrella release-manifest.json from repo build/packages.json", () => {
    const registryPath = path.resolve("build/packages.json");
    const validation = validateRegistryFile(registryPath);
    expect(validation.valid).toBe(true);

    const manifest = buildReleaseManifest(
      {
        schemaVersion: 1,
        suiteMajorVersion: 7,
        packages: [
          {
            id: "zolantris-ModUtils",
            guid: "zolantris.ModUtils",
            tier: "lib",
            status: "active",
            folder: "src/ModUtils",
            hasCode: true,
            dependsOn: [],
          },
          {
            id: "zolantris-VehicleCore",
            guid: "zolantris.VehicleCore",
            tier: "core",
            status: "active",
            folder: "src/ValheimVehicles",
            hexiumConfigPath: "src/VehicleCore/hexium.json",
            hasCode: true,
            dependsOn: ["zolantris-ModUtils"],
          },
          {
            id: "zolantris-ValheimRAFT",
            guid: "zolantris.ValheimRAFT",
            tier: "addon",
            status: "active",
            folder: "src/ValheimRAFT",
            hasCode: true,
            dependsOn: ["zolantris-VehicleCore"],
          },
        ],
      },
      validation.publishTiers,
      ["zolantris-ValheimRAFT", "zolantris-ModUtils", "zolantris-VehicleCore"],
      { bump: "minor", timestamp: "2026-05-01T00:00:00.000Z" },
    );

    expect(manifest.packages.map((p) => p.id)).toEqual([
      "zolantris-ModUtils",
      "zolantris-VehicleCore",
      "zolantris-ValheimRAFT",
    ]);
    expect(manifest.packages.map((p) => p.publishOrder)).toEqual([0, 1, 2]);
    expect(manifest.packages[0].version).toBe("1.1.0");
    expect(manifest.packages[1].version).toBe("7.1.0");
    expect(manifest.packages[1].hexiumConfigPath).toBe("src/VehicleCore/hexium.json");
    expect(manifest.packages[2].hexiumConfigPath).toBe("");
    expect(manifest.packages[2].submissionState).toBe("pending");
    expect(manifest.packages[2].attemptCount).toBe(0);
    expect(manifest.packages[2].lastError).toBeNull();
    expect(manifest.packages[2].verifiedAtUtc).toBeNull();
  });

  it("applies manifest version and dependency bumps and builds flavor bundle plans", () => {
    const tmpRoot = fs.mkdtempSync(path.join(os.tmpdir(), "vv-rel-suite-"));
    try {
      const coreManifestPath = "src/Core/Thunderstore/manifest.json";
      const raftManifestPath = "src/Raft/Thunderstore/manifest.json";
      fs.mkdirSync(path.join(tmpRoot, "src/Core/Thunderstore"), { recursive: true });
      fs.mkdirSync(path.join(tmpRoot, "src/Raft/Thunderstore"), { recursive: true });
      fs.writeFileSync(
        path.join(tmpRoot, coreManifestPath),
        JSON.stringify({ name: "VehicleCore", version_number: "7.0.0", dependencies: [] }),
      );
      fs.writeFileSync(
        path.join(tmpRoot, raftManifestPath),
        JSON.stringify({
          name: "ValheimRAFT",
          version_number: "7.0.0",
          dependencies: ["zolantris-VehicleCore-7.0.0", "ValheimModding-Jotunn-2.20.0"],
        }),
      );

      const registry = {
        suiteMajorVersion: 7,
        packages: [
          { id: "zolantris-VehicleCore", manifestPath: coreManifestPath, hasCode: true, tier: "core" },
          { id: "zolantris-VehicleTools", hasCode: true, tier: "addon" },
          { id: "zolantris-ValheimRAFT", manifestPath: raftManifestPath, hasCode: true, tier: "addon" },
          { id: "zolantris-Cannons", hasCode: true, tier: "addon" },
        ],
      };

      const updated = applyReleaseManifest(
        registry,
        {
          packages: [
            { id: "zolantris-VehicleCore", version: "7.1.0" },
            { id: "zolantris-ValheimRAFT", version: "7.1.0" },
          ],
        },
        tmpRoot,
      );
      expect(updated).toHaveLength(2);

      const raftManifest = JSON.parse(
        fs.readFileSync(path.join(tmpRoot, raftManifestPath), "utf8"),
      );
      expect(raftManifest.version_number).toBe("7.1.0");
      expect(raftManifest.dependencies).toEqual([
        "zolantris-VehicleCore-7.1.0",
        "ValheimModding-Jotunn-2.20.0",
      ]);

      expect(buildFlavorBundlePlan(registry, "all-in-one").includedPackages).toContain("zolantris-Cannons");
      expect(buildFlavorBundlePlan(registry, "lite").includedPackages).toContain("zolantris-VehicleTools");
      expect(buildFlavorBundlePlan(registry, "lite").includedPackages).not.toContain("zolantris-Cannons");
      expect(buildFlavorBundlePlan(registry, "beta")).toMatchObject({
        flavor: "beta",
        archiveName: "ValheimVehicles-Beta-v7.0.0.zip",
        manifestPath: "src/ValheimVehiclesFull/ThunderstoreBeta/manifest.json",
      });
      expect(buildFlavorBundlePlan(registry, "beta").includedPackages).toContain("zolantris-Cannons");
      expect(buildFlavorBundlePlan(registry, "modular").archiveName).toBeNull();
    } finally {
      fs.rmSync(tmpRoot, { recursive: true, force: true });
    }
  });

  it("updates build/valheimraft_version.props and plugin .cs version/dependency constants", () => {
    const tmpRoot = fs.mkdtempSync(path.join(os.tmpdir(), "vv-rel-props-"));
    try {
      fs.mkdirSync(path.join(tmpRoot, "build"), { recursive: true });
      fs.mkdirSync(path.join(tmpRoot, "src/Cannons"), { recursive: true });
      fs.mkdirSync(path.join(tmpRoot, "src/VehicleCore/Thunderstore"), { recursive: true });

      const propsPath = path.join(tmpRoot, "build/valheimraft_version.props");
      fs.writeFileSync(
        propsPath,
        "<Project><PropertyGroup><Version>7.0.0</Version><AssemblyVersion>7.0.0.0</AssemblyVersion></PropertyGroup></Project>",
      );

      const coreManifestPath = path.join(tmpRoot, "src/VehicleCore/Thunderstore/manifest.json");
      fs.writeFileSync(coreManifestPath, JSON.stringify({ name: "VehicleCore", version_number: "7.0.0" }));

      const cannonsPluginPath = path.join(tmpRoot, "src/Cannons/CannonsPlugin.cs");
      fs.writeFileSync(
        cannonsPluginPath,
        '[BepInDependency(VehicleCoreApi.PluginGuid, "7.0.0")]\npublic class CannonsPlugin { public const string Version = "7.0.0"; }\n',
      );

      const registry = {
        suiteMajorVersion: 7,
        packages: [
          {
            id: "zolantris-VehicleCore",
            folder: "src/VehicleCore",
            manifestPath: "src/VehicleCore/Thunderstore/manifest.json",
            hasCode: true,
            tier: "core",
          },
          {
            id: "zolantris-Cannons",
            folder: "src/Cannons",
            hasCode: true,
            tier: "addon",
          },
        ],
      };

      const updated = applyReleaseManifest(
        registry,
        {
          packages: [
            { id: "zolantris-VehicleCore", version: "8.1.0" },
            { id: "zolantris-Cannons", version: "8.1.0" },
          ],
        },
        tmpRoot,
      );

      expect(updated).toContain(propsPath);
      expect(updated).toContain(cannonsPluginPath);
      const nextProps = fs.readFileSync(propsPath, "utf8");
      expect(nextProps).toContain("<Version>8.1.0</Version>");
      expect(nextProps).toContain("<AssemblyVersion>8.0.0.0</AssemblyVersion>");
      const nextPlugin = fs.readFileSync(cannonsPluginPath, "utf8");
      expect(nextPlugin).toContain('[BepInDependency(VehicleCoreApi.PluginGuid, "8.1.0")]');
      expect(nextPlugin).toContain('public const string Version = "8.1.0";');
    } finally {
      fs.rmSync(tmpRoot, { recursive: true, force: true });
    }
  });

  it("stages modular and beta release archives with bundled DLLs, manifests, icons, and assets", () => {
    const tmpRoot = fs.mkdtempSync(path.join(os.tmpdir(), "vv-rel-pack-"));
    try {
      const mk = (rel: string, content = "x") => {
        const abs = path.join(tmpRoot, rel);
        fs.mkdirSync(path.dirname(abs), { recursive: true });
        fs.writeFileSync(abs, content);
      };

      mk("build/bin/ModUtils/Release/Zolantris.ModUtils.dll");
      mk("build/bin/ModUtils/Release/ZdoWatcher.dll");
      mk("build/bin/ModUtils/Release/ServerSync.dll");
      mk("build/bin/VehicleCore/Release/VehicleCore.dll");
      mk("build/bin/VehicleCore/Release/ConvexHullLib.dll");
      mk("build/bin/VehicleCore/Release/DynamicLocations.dll");
      mk("build/bin/ValheimRAFT/Release/ValheimRAFT.dll");
      mk("src/ModUtils/Thunderstore/manifest.json", JSON.stringify({ name: "ModUtils", version_number: "1.0.0" }));
      mk("src/ModUtils/Thunderstore/icon.png");
      mk("src/ModUtils/README.md");
      mk("src/VehicleCore/Thunderstore/manifest.json", JSON.stringify({ name: "VehicleCore", version_number: "7.0.0" }));
      mk("src/VehicleCore/Thunderstore/icon.png");
      mk("src/VehicleCore/README.md");
      mk("src/ValheimRAFT/Thunderstore/manifest.json", JSON.stringify({ name: "ValheimRAFT", version_number: "7.0.0" }));
      mk("src/ValheimRAFT/Thunderstore/icon.png");
      mk("src/ValheimRAFT/README.md");
      mk("src/ValheimRAFT/Assets/Translations/English/valheimraft.json", "{}");
      mk("src/ValheimVehiclesFull/ThunderstoreBeta/manifest.json", JSON.stringify({ name: "ValheimVehicles_Beta", version_number: "7.0.0" }));
      mk("src/ValheimVehiclesFull/Thunderstore/icon.png");

      const registry = {
        suiteMajorVersion: 7,
        packages: [
          { id: "zolantris-ModUtils", folder: "src/ModUtils", manifestPath: "src/ModUtils/Thunderstore/manifest.json", hasCode: true, tier: "lib" },
          { id: "zolantris-VehicleCore", folder: "src/VehicleCore", manifestPath: "src/VehicleCore/Thunderstore/manifest.json", hasCode: true, tier: "core" },
          { id: "zolantris-ValheimRAFT", folder: "src/ValheimRAFT", manifestPath: "src/ValheimRAFT/Thunderstore/manifest.json", hasCode: true, tier: "addon" },
        ],
      };

      const manifest = {
        packages: [
          { id: "zolantris-ModUtils", version: "1.0.0", zipAsset: "zolantris-ModUtils-1.0.0.zip" },
          { id: "zolantris-VehicleCore", version: "7.0.0", zipAsset: "zolantris-VehicleCore-7.0.0.zip" },
          { id: "zolantris-ValheimRAFT", version: "7.0.0", zipAsset: "zolantris-ValheimRAFT-7.0.0.zip" },
        ],
      };

      const compressed: Array<{ sourceDir: string; zipPath: string }> = [];
      const modular = stageAndPackArchives(registry, manifest, {
        repoRoot: tmpRoot,
        flavor: "modular",
        outputDir: path.join(tmpRoot, "out-mod"),
        compressFn: (sourceDir: string, zipPath: string) => {
          compressed.push({ sourceDir, zipPath });
        },
      });
      expect(modular).toHaveLength(3);
      expect(modular[0].files).toEqual(
        expect.arrayContaining(["Zolantris.ModUtils.dll", "ZdoWatcher.dll", "ServerSync.dll", "manifest.json", "icon.png", "README.md"]),
      );
      expect(modular[1].files).toEqual(
        expect.arrayContaining(["VehicleCore.dll", "ConvexHullLib.dll", "DynamicLocations.dll", "manifest.json", "icon.png", "README.md"]),
      );
      expect(modular[2].files).toEqual(
        expect.arrayContaining(["ValheimRAFT.dll", "Assets/Translations", "manifest.json", "icon.png", "README.md"]),
      );

      const beta = stageAndPackArchives(registry, manifest, {
        repoRoot: tmpRoot,
        flavor: "beta",
        outputDir: path.join(tmpRoot, "out-beta"),
        compressFn: () => {},
      });
      expect(beta).toHaveLength(1);
      expect(path.basename(beta[0].zipPath)).toBe("ValheimVehicles-Beta-v7.0.0.zip");
      expect(beta[0].files).toEqual(
        expect.arrayContaining([
          "Zolantris.ModUtils.dll",
          "ZdoWatcher.dll",
          "ServerSync.dll",
          "VehicleCore.dll",
          "ConvexHullLib.dll",
          "DynamicLocations.dll",
          "ValheimRAFT.dll",
          "Assets/Translations",
          "manifest.json",
          "icon.png",
          "README.md",
        ]),
      );

      mk(
        "src/ValheimVehiclesFull/Thunderstore/manifest.json",
        JSON.stringify({
          name: "ValheimVehiclesFull",
          version_number: "7.0.0",
          dependencies: ["zolantris-ValheimRAFT-7.0.0", "zolantris-VehicleCore-7.0.0"],
        }),
      );
      mk(
        "src/ValheimVehiclesFull/ThunderstoreBeta/manifest.json",
        JSON.stringify({
          name: "ValheimVehicles_Beta",
          version_number: "7.0.0",
          dependencies: ["denikson-BepInExPack_Valheim-5.4.2202", "ValheimModding-Jotunn-2.30.3"],
        }),
      );

      for (const flavor of ["all-in-one", "lite"] as const) {
        const packed = stageAndPackArchives(registry, manifest, {
          repoRoot: tmpRoot,
          flavor,
          outputDir: path.join(tmpRoot, `out-${flavor}`),
          compressFn: () => {},
        });
        const stagedManifest = JSON.parse(
          fs.readFileSync(path.join(packed[0].stageDir, "manifest.json"), "utf8"),
        );
        expect(
          stagedManifest.dependencies.some((d: string) => d.startsWith("zolantris-")),
        ).toBe(false);
        expect(stagedManifest.dependencies).toEqual([
          "denikson-BepInExPack_Valheim-5.4.2202",
          "ValheimModding-Jotunn-2.30.3",
        ]);
      }
    } finally {
      fs.rmSync(tmpRoot, { recursive: true, force: true });
    }
  });

  it("parses CLI flags cleanly", () => {
    const parsed = parseArgs([
      "--all",
      "--bump",
      "major",
      "--dry-run",
      "--apply",
      "--pack",
      "--beta",
      "--output-dir",
      "dist/zips",
      "--output",
      "dist/release-manifest.json",
    ]);
    expect(parsed.all).toBe(true);
    expect(parsed.changedOnly).toBe(false);
    expect(parsed.bump).toBe("major");
    expect(parsed.dryRun).toBe(true);
    expect(parsed.apply).toBe(true);
    expect(parsed.pack).toBe(true);
    expect(parsed.flavor).toBe("beta");
    expect(parsed.outputDir).toBe("dist/zips");
    expect(parsed.outputPath).toBe("dist/release-manifest.json");
  });
});
