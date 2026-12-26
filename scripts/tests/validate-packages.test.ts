import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { describe, expect, it } from "vitest";
import {
  compareSemVer,
  parseThunderstoreDependencyId,
  parseThunderstoreDependencyVersion,
  validatePackageGraph,
  validateRegistryFile,
} from "../validate-packages.mjs";

describe("validate-packages", () => {
  it("validates the repo build/packages.json (including live csproj & manifest checks) and produces bottom-up tiers", () => {
    const registryPath = path.resolve("build/packages.json");
    const result = validateRegistryFile(registryPath, { checkFiles: true });

    expect(result.errors).toEqual([]);
    expect(result.valid).toBe(true);
    expect(result.publishTiers.length).toBeGreaterThanOrEqual(4);
    expect(result.publishTiers[0]).toEqual([
      "zolantris-ModUtils",
      "zolantris-RemoteJsonLib",
    ]);
    const toolsTierIndex = result.publishTiers.findIndex((t) =>
      t.includes("zolantris-VehicleTools"),
    );
    const raftTierIndex = result.publishTiers.findIndex((t) =>
      t.includes("zolantris-ValheimRAFT"),
    );
    expect(toolsTierIndex).toBeGreaterThan(0);
    expect(raftTierIndex).toBeGreaterThan(toolsTierIndex);
    expect(result.publishTiers[result.publishTiers.length - 1]).toEqual([
      "zolantris-ValheimVehiclesFull",
    ]);
  });

  it("parses Thunderstore dependency strings into package IDs", () => {
    expect(parseThunderstoreDependencyId("zolantris-VehicleCore-7.0.0")).toBe(
      "zolantris-VehicleCore",
    );
    expect(parseThunderstoreDependencyId("denikson-BepInExPack_Valheim-5.4.2202")).toBe(
      "denikson-BepInExPack_Valheim",
    );
  });

  it("rejects an add-on depending on zolantris-ValheimRAFT (Rule 1)", () => {
    const registry = {
      schemaVersion: 1,
      suiteMajorVersion: 7,
      packages: [
        {
          id: "zolantris-VehicleCore",
          guid: "zolantris.VehicleCore",
          tier: "core",
          hasCode: true,
          dependsOn: [],
        },
        {
          id: "zolantris-ValheimRAFT",
          guid: "zolantris.ValheimRAFT",
          tier: "addon",
          hasCode: true,
          dependsOn: ["zolantris-VehicleCore"],
        },
        {
          id: "zolantris-VehicleRails",
          guid: "zolantris.VehicleRails",
          tier: "addon",
          hasCode: true,
          dependsOn: ["zolantris-VehicleCore", "zolantris-ValheimRAFT"],
        },
      ],
    };

    const result = validatePackageGraph(registry);
    expect(result.valid).toBe(false);
    expect(result.errors.some((e) => e.includes("Rule 1"))).toBe(true);
  });

  it("rejects an add-on depending on another add-on (Rule 2)", () => {
    const registry = {
      schemaVersion: 1,
      suiteMajorVersion: 7,
      packages: [
        {
          id: "zolantris-VehicleCore",
          guid: "zolantris.VehicleCore",
          tier: "core",
          hasCode: true,
          dependsOn: [],
        },
        {
          id: "zolantris-Logistics",
          guid: "zolantris.VehicleLogistics",
          tier: "addon",
          hasCode: true,
          dependsOn: ["zolantris-VehicleCore"],
        },
        {
          id: "zolantris-VehicleRails",
          guid: "zolantris.VehicleRails",
          tier: "addon",
          hasCode: true,
          dependsOn: ["zolantris-VehicleCore", "zolantris-Logistics"],
        },
      ],
    };

    const result = validatePackageGraph(registry);
    expect(result.valid).toBe(false);
    expect(result.errors.some((e) => e.includes("Rule 2/3"))).toBe(true);
  });

  it("rejects a metapackage with code or csproj (Rule 3)", () => {
    const registry = {
      schemaVersion: 1,
      suiteMajorVersion: 7,
      packages: [
        {
          id: "zolantris-ValheimVehiclesFull",
          guid: "zolantris.ValheimVehicles",
          tier: "meta",
          hasCode: true,
          csproj: "src/ValheimVehicles/ValheimVehicles.csproj",
          dependsOn: [],
        },
      ],
    };

    const result = validatePackageGraph(registry);
    expect(result.valid).toBe(false);
    expect(result.errors.some((e) => e.includes("hasCode=false"))).toBe(true);
    expect(result.errors.some((e) => e.includes("csproj"))).toBe(true);
  });

  it("rejects dependency cycles and unknown dependencies", () => {
    const registry = {
      schemaVersion: 1,
      suiteMajorVersion: 7,
      packages: [
        {
          id: "zolantris-LibA",
          guid: "zolantris.LibA",
          tier: "lib",
          hasCode: true,
          dependsOn: ["zolantris-LibB"],
        },
        {
          id: "zolantris-LibB",
          guid: "zolantris.LibB",
          tier: "lib",
          hasCode: true,
          dependsOn: ["zolantris-LibA", "zolantris-Missing"],
        },
      ],
    };

    const result = validatePackageGraph(registry);
    expect(result.valid).toBe(false);
    expect(result.errors.some((e) => e.includes("unknown dependency"))).toBe(
      true,
    );
    expect(result.errors.some((e) => e.includes("cycle"))).toBe(true);
  });

  it("detects Rule 1/2 violations inside real .csproj ProjectReference and manifest.json files", () => {
    const tmpRoot = fs.mkdtempSync(path.join(os.tmpdir(), "vv-pkg-val-"));
    try {
      const raftDir = path.join(tmpRoot, "src", "ValheimRAFT");
      const railsDir = path.join(tmpRoot, "src", "VehicleRails");
      fs.mkdirSync(raftDir, { recursive: true });
      fs.mkdirSync(railsDir, { recursive: true });

      fs.writeFileSync(path.join(raftDir, "ValheimRAFT.csproj"), "<Project />");
      fs.writeFileSync(
        path.join(railsDir, "VehicleRails.csproj"),
        `<Project><ItemGroup><ProjectReference Include="..\\ValheimRAFT\\ValheimRAFT.csproj" /></ItemGroup></Project>`,
      );
      fs.writeFileSync(
        path.join(railsDir, "manifest.json"),
        JSON.stringify({
          name: "VehicleRails",
          dependencies: ["zolantris-ValheimRAFT-7.0.0"],
        }),
      );

      const registry = {
        schemaVersion: 1,
        suiteMajorVersion: 7,
        packages: [
          {
            id: "zolantris-ValheimRAFT",
            guid: "zolantris.ValheimRAFT",
            tier: "addon",
            csproj: "src/ValheimRAFT/ValheimRAFT.csproj",
            hasCode: true,
            dependsOn: [],
          },
          {
            id: "zolantris-VehicleRails",
            guid: "zolantris.VehicleRails",
            tier: "addon",
            csproj: "src/VehicleRails/VehicleRails.csproj",
            manifestPath: "src/VehicleRails/manifest.json",
            hasCode: true,
            dependsOn: [],
          },
        ],
      };

      const result = validatePackageGraph(registry, {
        repoRoot: tmpRoot,
        checkFiles: true,
      });
      expect(result.valid).toBe(false);
      expect(
        result.errors.some((e) => e.includes("VehicleRails.csproj")),
      ).toBe(true);
      expect(result.errors.some((e) => e.includes("manifest.json"))).toBe(true);
    } finally {
      fs.rmSync(tmpRoot, { recursive: true, force: true });
    }
  });

  it("enforces manifestPath, SemVer, icon.png, README.md, and no internal dependency version regression", () => {
    expect(parseThunderstoreDependencyVersion("zolantris-VehicleCore-7.2.1")).toBe("7.2.1");
    expect(parseThunderstoreDependencyVersion("zolantris-VehicleCore-bad")).toBeNull();
    expect(compareSemVer("2.0.0", "10.0.0")).toBe(-1);
    expect(compareSemVer("7.1.0", "7.1.0")).toBe(0);
    expect(compareSemVer("7.2.0", "7.1.9")).toBe(1);

    const tmpRoot = fs.mkdtempSync(path.join(os.tmpdir(), "vv-pkg-meta-"));
    try {
      const coreDir = path.join(tmpRoot, "src", "Core");
      const addonDir = path.join(tmpRoot, "src", "Addon");
      const noManifestDir = path.join(tmpRoot, "src", "NoManifest");
      fs.mkdirSync(path.join(coreDir, "Thunderstore"), { recursive: true });
      fs.mkdirSync(path.join(addonDir, "Thunderstore"), { recursive: true });
      fs.mkdirSync(noManifestDir, { recursive: true });

      fs.writeFileSync(
        path.join(coreDir, "Thunderstore", "manifest.json"),
        JSON.stringify({ name: "VehicleCore", version_number: "7.0.0-bad", dependencies: [] }),
      );
      fs.writeFileSync(path.join(coreDir, "README.md"), "# Core\n");
      // Intentionally omit core icon.png

      fs.writeFileSync(
        path.join(addonDir, "Thunderstore", "manifest.json"),
        JSON.stringify({
          name: "Addon",
          version_number: "7.0.0",
          dependencies: ["zolantris-VehicleCore-7.1.0"],
        }),
      );
      fs.writeFileSync(path.join(addonDir, "Thunderstore", "icon.png"), "png");
      // Intentionally omit addon README.md

      const okCoreDir = path.join(tmpRoot, "src", "GoodCore");
      fs.mkdirSync(path.join(okCoreDir, "Thunderstore"), { recursive: true });
      fs.writeFileSync(
        path.join(okCoreDir, "Thunderstore", "manifest.json"),
        JSON.stringify({ name: "GoodCore", version_number: "7.0.0", dependencies: [] }),
      );
      fs.writeFileSync(path.join(okCoreDir, "Thunderstore", "icon.png"), "png");
      fs.writeFileSync(path.join(okCoreDir, "README.md"), "# GoodCore\n");

      fs.writeFileSync(
        path.join(addonDir, "Thunderstore", "manifest.json"),
        JSON.stringify({
          name: "Addon",
          version_number: "7.0.0",
          dependencies: ["zolantris-GoodCore-7.1.0"],
        }),
      );

      const registry = {
        schemaVersion: 1,
        suiteMajorVersion: 7,
        packages: [
          {
            id: "zolantris-GoodCore",
            guid: "zolantris.GoodCore",
            tier: "core",
            status: "active",
            folder: "src/GoodCore",
            manifestPath: "src/GoodCore/Thunderstore/manifest.json",
            hasCode: true,
            dependsOn: [],
          },
          {
            id: "zolantris-VehicleCore",
            guid: "zolantris.VehicleCore",
            tier: "core",
            status: "active",
            folder: "src/Core",
            manifestPath: "src/Core/Thunderstore/manifest.json",
            hasCode: true,
            dependsOn: [],
          },
          {
            id: "zolantris-Addon",
            guid: "zolantris.Addon",
            tier: "addon",
            status: "active",
            folder: "src/Addon",
            manifestPath: "src/Addon/Thunderstore/manifest.json",
            hasCode: true,
            dependsOn: ["zolantris-GoodCore"],
          },
          {
            id: "zolantris-NoManifest",
            guid: "zolantris.NoManifest",
            tier: "addon",
            status: "active",
            folder: "src/NoManifest",
            hasCode: true,
            dependsOn: [],
          },
        ],
      };

      const result = validatePackageGraph(registry, { repoRoot: tmpRoot, checkFiles: true });
      expect(result.valid).toBe(false);
      expect(result.errors.some((e) => e.includes("invalid SemVer"))).toBe(true);
      expect(result.errors.some((e) => e.includes("missing sibling icon.png"))).toBe(true);
      expect(result.errors.some((e) => e.includes("missing README.md"))).toBe(true);
      expect(result.errors.some((e) => e.includes("must declare a manifestPath"))).toBe(true);
      expect(result.errors.some((e) => e.includes("Version regression"))).toBe(true);
    } finally {
      fs.rmSync(tmpRoot, { recursive: true, force: true });
    }
  });

  it("enforces hexiumConfigPath presence and schema for active non-bundled packages", () => {
    const tmpRoot = fs.mkdtempSync(path.join(os.tmpdir(), "vv-pkg-hx-"));
    try {
      const mkMod = (name: string, hexiumContent?: string) => {
        const dir = path.join(tmpRoot, "src", name);
        fs.mkdirSync(path.join(dir, "Thunderstore"), { recursive: true });
        fs.writeFileSync(
          path.join(dir, "Thunderstore", "manifest.json"),
          JSON.stringify({ name, version_number: "1.0.0", dependencies: [] }),
        );
        fs.writeFileSync(path.join(dir, "Thunderstore", "icon.png"), "png");
        fs.writeFileSync(path.join(dir, "README.md"), `# ${name}\n`);
        if (hexiumContent !== undefined) {
          fs.writeFileSync(path.join(dir, "hexium.json"), hexiumContent);
        }
      };

      mkMod("ValidHx", JSON.stringify({
        authorName: "zolantris",
        communityCategories: { valheim: ["Client & Server", "Open Source"] },
        hasNsfwContent: false,
      }));
      mkMod("MissingPath");
      mkMod("MissingFile");
      mkMod("BadJson", "{not-json");
      mkMod("BadSchema", JSON.stringify({
        authorName: "  ",
        communityCategories: { valheim: [] },
        hasNsfwContent: "nope",
      }));
      mkMod("EmptyCc", JSON.stringify({
        authorName: "zolantris",
        communityCategories: {},
      }));

      const makePkg = (name: string, hexiumConfigPath?: string) => ({
        id: `zolantris-${name}`,
        guid: `zolantris.${name}`,
        tier: "addon",
        status: "active",
        folder: `src/${name}`,
        manifestPath: `src/${name}/Thunderstore/manifest.json`,
        ...(hexiumConfigPath ? { hexiumConfigPath } : {}),
        hasCode: true,
        dependsOn: [],
      });

      const validOnly = validatePackageGraph(
        { schemaVersion: 1, suiteMajorVersion: 7, packages: [makePkg("ValidHx", "src/ValidHx/hexium.json")] },
        { repoRoot: tmpRoot, checkFiles: true },
      );
      expect(validOnly.valid).toBe(true);
      expect(validOnly.errors).toEqual([]);

      const result = validatePackageGraph(
        {
          schemaVersion: 1,
          suiteMajorVersion: 7,
          packages: [
            makePkg("MissingPath"),
            makePkg("MissingFile", "src/MissingFile/hexium.json"),
            makePkg("BadJson", "src/BadJson/hexium.json"),
            makePkg("BadSchema", "src/BadSchema/hexium.json"),
            makePkg("EmptyCc", "src/EmptyCc/hexium.json"),
          ],
        },
        { repoRoot: tmpRoot, checkFiles: true },
      );

      expect(result.valid).toBe(false);
      expect(result.errors.some((e) => e.includes("must declare a hexiumConfigPath"))).toBe(true);
      expect(result.errors.some((e) => e.includes("hexiumConfigPath not found"))).toBe(true);
      expect(result.errors.some((e) => e.includes("invalid JSON hexium.json"))).toBe(true);
      expect(result.errors.some((e) => e.includes("non-empty authorName"))).toBe(true);
      expect(result.errors.some((e) => e.includes("non-empty array of category strings"))).toBe(true);
      expect(result.errors.some((e) => e.includes("hasNsfwContent must be a boolean"))).toBe(true);
      expect(result.errors.some((e) => e.includes("at least one community in communityCategories"))).toBe(true);
    } finally {
      fs.rmSync(tmpRoot, { recursive: true, force: true });
    }
  });
});
