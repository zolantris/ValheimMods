import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { describe, expect, it } from "vitest";
import {
  applyBundleAssignments,
  BUNDLE_CANNONS,
  BUNDLE_CORE,
  BUNDLE_LAND,
  BUNDLE_LOGISTICS,
  BUNDLE_POWER,
  BUNDLE_RAFT,
  BUNDLE_RAILS,
  BUNDLE_SHADERS,
  BUNDLE_SWIVELS,
  BUNDLE_TOOLS,
  BUNDLE_UNDERWATER,
  classifyAssetPath,
  computeBundleAssignments,
  extractReferencedGuids,
  isNonBundleableAssetPath,
  parseMetaGuid,
  scanUnityAssets,
  shouldClearAssetBundleLabel,
  updateMetaAssetBundleName,
} from "../assign-assetbundle-labels.mjs";

const g = (n: number) => n.toString(16).padStart(32, "0");

describe("assign-assetbundle-labels", () => {
  it("parses valid Unity GUIDs from .meta files and rejects invalid inputs", () => {
    const meta = [
      "fileFormatVersion: 2",
      "guid: 3AD0B9B59E9B1E94798AA29C1F2CC40C",
      "PrefabImporter:",
      "  assetBundleName: valheim-vehicles",
    ].join("\r\n");

    expect(parseMetaGuid(meta)).toBe("3ad0b9b59e9b1e94798aa29c1f2cc40c");
    expect(parseMetaGuid("fileFormatVersion: 2\nguid: not-a-guid\n")).toBeNull();
    expect(parseMetaGuid("")).toBeNull();
    expect(parseMetaGuid(null as unknown as string)).toBeNull();
  });

  it("extracts deduplicated sorted GUID references from YAML assets", () => {
    const yaml = [
      "m_Script: {fileID: 11500000, guid: bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb, type: 3}",
      "m_Material: {fileID: 2100000, guid: aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa, type: 2}",
      "m_Other: {fileID: 2100000, guid: BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB, type: 2}",
      "m_Bad: {fileID: 0, guid: 12345}",
    ].join("\n");

    expect(extractReferencedGuids(yaml)).toEqual([
      "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
      "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
    ]);
    expect(extractReferencedGuids("")).toEqual([]);
    expect(extractReferencedGuids(undefined as unknown as string)).toEqual([]);
  });

  it("classifies module root assets and shaders correctly while leaving deps null", () => {
    expect(BUNDLE_POWER).toBe("power-system");
    expect(BUNDLE_SWIVELS).toBe("valheim-vehicles-swivels");
    expect(classifyAssetPath("Shaders/WaterMask.shader")).toBe(BUNDLE_SHADERS);
    expect(classifyAssetPath("Shaders/SharedHeightShader.cginc")).toBeNull();
    expect(classifyAssetPath("Shaders/Custom.hlsl")).toBeNull();
    expect(classifyAssetPath("Prefabs/vehicle_hammer.prefab")).toBe(BUNDLE_CORE);
    expect(classifyAssetPath("Prefabs/vehicle_station.prefab")).toBe(
      BUNDLE_CORE,
    );
    expect(classifyAssetPath("Prefabs/mechanism_swivel.prefab")).toBe(
      BUNDLE_SWIVELS,
    );
    expect(classifyAssetPath("Prefabs/GUI/ship_compass.prefab")).toBe(
      BUNDLE_CORE,
    );
    expect(classifyAssetPath("Prefabs/mechanism_power_pylon.prefab")).toBe(
      BUNDLE_POWER,
    );
    expect(classifyAssetPath("Prefabs/RailRelaySpire/rail_relay_spire.prefab")).toBe(
      BUNDLE_RAILS,
    );
    expect(classifyAssetPath("Prefabs/EitrStorageNetwork/storage-buffer.prefab")).toBe(
      BUNDLE_LOGISTICS,
    );
    expect(classifyAssetPath("Prefabs/HarnessSystem/player_harness.prefab")).toBe(
      BUNDLE_TOOLS,
    );
    expect(classifyAssetPath("Prefabs/telescope.prefab")).toBe(BUNDLE_TOOLS);
    expect(classifyAssetPath("Prefabs/nautilus.prefab")).toBe(BUNDLE_UNDERWATER);
    expect(classifyAssetPath("Prefabs/vehicle_land.prefab")).toBe(BUNDLE_LAND);
    expect(classifyAssetPath("Prefabs/vehicle_ship.prefab")).toBe(BUNDLE_CORE);
    expect(classifyAssetPath("Prefabs/vehicle_ship_pieces.prefab")).toBe(BUNDLE_CORE);
    expect(classifyAssetPath("Prefabs/steering_wheel.prefab")).toBe(BUNDLE_CORE);
    expect(classifyAssetPath("Prefabs/dirt_floor.prefab")).toBe(BUNDLE_CORE);
    expect(classifyAssetPath("Prefabs/keel.prefab")).toBe(BUNDLE_CORE);
    expect(classifyAssetPath("Prefabs/keel_prow.prefab")).toBe(BUNDLE_CORE);
    expect(classifyAssetPath("Prefabs/ram_blade_top.prefab")).toBe(BUNDLE_CORE);
    expect(classifyAssetPath("Prefabs/side_ram.prefab")).toBe(BUNDLE_CORE);
    expect(classifyAssetPath("Prefabs/hull_floor_4x4_iron.prefab")).toBe(BUNDLE_CORE);
    expect(classifyAssetPath("VFX/EitrTransferBeam/M_EitrTransferBeam.mat")).toBe(BUNDLE_CORE);
    expect(classifyAssetPath("VFX/EitrTransferBeam/S_EitrTransferBeam.shader")).toBe(BUNDLE_SHADERS);
    expect(classifyAssetPath("Prefabs/anchor_rope.prefab")).toBe(BUNDLE_TOOLS);
    expect(classifyAssetPath("Prefabs/anchor_dock.prefab")).toBe(BUNDLE_TOOLS);
    expect(classifyAssetPath("Prefabs/rope_ladder.prefab")).toBe(BUNDLE_TOOLS);
    expect(classifyAssetPath("Prefabs/anchor_full_wood.prefab")).toBe(BUNDLE_RAFT);
    expect(classifyAssetPath("Prefabs/GUI/edit_sail_panel.prefab")).toBe(BUNDLE_RAFT);
    expect(classifyAssetPath("Prefabs/GUI/edit_texture_panel.prefab")).toBe(BUNDLE_RAFT);
    expect(classifyAssetPath("Prefabs/GUI/edit_texture_panel 1.prefab")).toBe(BUNDLE_RAFT);
    expect(classifyAssetPath("Prefabs/hulls-v4/hull_bow_center_wood.prefab")).toBe(
      BUNDLE_RAFT,
    );
    expect(classifyAssetPath("Prefabs/cannon_fixed.prefab")).toBe(BUNDLE_CANNONS);
    expect(classifyAssetPath("Material/debug_line_material.mat")).toBe(BUNDLE_CORE);
    expect(classifyAssetPath("Material/double_sided_transparent.mat")).toBe(BUNDLE_CORE);
    expect(classifyAssetPath("Material/TransparentDepthMask.mat")).toBe(BUNDLE_CORE);
    expect(classifyAssetPath("Material/WaterHeightMaterial.mat")).toBe(BUNDLE_CORE);
    expect(classifyAssetPath("Icons/stag.png")).toBe(BUNDLE_CORE);
    expect(classifyAssetPath("Icons/pirate_skull_uncompressed.png")).toBe(BUNDLE_CORE);
    expect(classifyAssetPath("Texture/pattern_dot.png")).toBe(BUNDLE_RAFT);
    expect(classifyAssetPath("Texture/pattern_dot2.png")).toBe(BUNDLE_RAFT);
    expect(classifyAssetPath("Prefabs/anchor_full_chain.prefab")).toBeNull();
    expect(classifyAssetPath("Prefabs/anchor_full_wood_test_variant.prefab")).toBeNull();
    expect(classifyAssetPath("Prefabs/test/EnemyWanderer.prefab")).toBeNull();
    expect(shouldClearAssetBundleLabel("Prefabs/anchor_full_chain.prefab")).toBe(true);
    expect(shouldClearAssetBundleLabel("Prefabs/anchor_full_wood_test_variant.prefab")).toBe(true);
    expect(shouldClearAssetBundleLabel("Prefabs/test/TEST_hull_slab_iron_4x4.prefab")).toBe(true);
    expect(shouldClearAssetBundleLabel("Prefabs/anchor_full_wood.prefab")).toBe(false);
    expect(classifyAssetPath("Material/wood.mat")).toBeNull();
    expect(classifyAssetPath("Texture/sail.png")).toBeNull();
    expect(classifyAssetPath("")).toBeNull();
  });

  it("explicitly clears stale assetBundleName labels on unused/test prefabs", () => {
    const tmpRoot = fs.mkdtempSync(path.join(os.tmpdir(), "vv-ab-clear-"));
    try {
      const testDir = path.join(tmpRoot, "Prefabs", "test");
      fs.mkdirSync(testDir, { recursive: true });
      const writeMeta = (rel: string, guid: string, bundle: string) => {
        const full = path.join(tmpRoot, rel);
        fs.writeFileSync(full, "prefab", "utf8");
        fs.writeFileSync(
          `${full}.meta`,
          `guid: ${guid}\n  assetBundleName: ${bundle}\n  assetBundleVariant: \n`,
          "utf8",
        );
      };
      writeMeta("Prefabs/anchor_full_chain.prefab", g(1), "valheim-vehicles");
      writeMeta("Prefabs/test/EnemyWanderer.prefab", g(2), "valheim-vehicles");

      const scanned = scanUnityAssets(tmpRoot);
      const result = computeBundleAssignments(scanned);
      expect(result.clearedAssets.map((a) => a.relativePath)).toEqual([
        "Prefabs/anchor_full_chain.prefab",
        "Prefabs/test/EnemyWanderer.prefab",
      ]);
      expect(result.unclassified).toEqual([]);

      const applied = applyBundleAssignments(scanned, result.assignments);
      expect(applied.updated).toHaveLength(2);
      const meta = fs.readFileSync(path.join(tmpRoot, "Prefabs/anchor_full_chain.prefab.meta"), "utf8");
      expect(meta).toContain("  assetBundleName: \n");
    } finally {
      fs.rmSync(tmpRoot, { recursive: true, force: true });
    }
  });

  it("keeps single-module transitive dependencies private to that module bundle", () => {
    const assets = [
      {
        guid: g(1),
        referencedGuids: [g(2)],
        relativePath: "Prefabs/cannon_fixed.prefab",
      },
      {
        guid: g(2),
        referencedGuids: [g(3)],
        relativePath: "Material/cannon_only.mat",
      },
      {
        guid: g(3),
        referencedGuids: [],
        relativePath: "Texture/cannon_only.png",
      },
    ];

    const result = computeBundleAssignments(assets);
    expect(result.assignments.get("Prefabs/cannon_fixed.prefab")).toBe(
      BUNDLE_CANNONS,
    );
    expect(result.assignments.get("Material/cannon_only.mat")).toBe(
      BUNDLE_CANNONS,
    );
    expect(result.assignments.get("Texture/cannon_only.png")).toBe(
      BUNDLE_CANNONS,
    );
    expect(result.promoted).toEqual([]);
    expect(result.unclassified).toEqual([]);
    expect(result.bundleCounts).toEqual({ [BUNDLE_CANNONS]: 3 });
  });

  it("promotes transitive dependencies referenced by 2+ modules to core and shaders to shaders bundle", () => {
    const assets = [
      {
        guid: g(10),
        referencedGuids: [g(20), g(30)],
        relativePath: "Prefabs/custom_sail.prefab",
      },
      {
        guid: g(11),
        referencedGuids: [g(20)],
        relativePath: "Prefabs/nautilus.prefab",
      },
      {
        guid: g(20),
        referencedGuids: [g(21), g(40)],
        relativePath: "Material/shared_metal.mat",
      },
      {
        guid: g(21),
        referencedGuids: [],
        relativePath: "Texture/shared_metal_albedo.png",
      },
      {
        guid: g(30),
        referencedGuids: [],
        relativePath: "Material/raft_wood.mat",
      },
      {
        guid: g(40),
        referencedGuids: [],
        relativePath: "Shaders/SharedMetal.shader",
      },
      {
        currentBundle: "valheim-vehicles",
        guid: g(99),
        referencedGuids: [],
        relativePath: "Material/orphan_labeled.mat",
      },
    ];

    const result = computeBundleAssignments(assets);

    expect(result.assignments.get("Prefabs/custom_sail.prefab")).toBe(
      BUNDLE_RAFT,
    );
    expect(result.assignments.get("Material/raft_wood.mat")).toBe(BUNDLE_RAFT);
    expect(result.assignments.get("Prefabs/nautilus.prefab")).toBe(
      BUNDLE_UNDERWATER,
    );
    expect(result.assignments.get("Material/shared_metal.mat")).toBe(
      BUNDLE_CORE,
    );
    expect(result.assignments.get("Texture/shared_metal_albedo.png")).toBe(
      BUNDLE_CORE,
    );
    expect(result.assignments.get("Shaders/SharedMetal.shader")).toBe(
      BUNDLE_SHADERS,
    );

    expect(result.promoted).toEqual([
      {
        bundle: BUNDLE_CORE,
        guid: g(20),
        owners: [BUNDLE_RAFT, BUNDLE_UNDERWATER],
        relativePath: "Material/shared_metal.mat",
      },
      {
        bundle: BUNDLE_SHADERS,
        guid: g(40),
        owners: [BUNDLE_RAFT, BUNDLE_UNDERWATER],
        relativePath: "Shaders/SharedMetal.shader",
      },
      {
        bundle: BUNDLE_CORE,
        guid: g(21),
        owners: [BUNDLE_RAFT, BUNDLE_UNDERWATER],
        relativePath: "Texture/shared_metal_albedo.png",
      },
    ]);

    expect(result.unclassified).toEqual([
      {
        currentBundle: "valheim-vehicles",
        guid: g(99),
        relativePath: "Material/orphan_labeled.mat",
      },
    ]);
  });

  it("handles cyclic GUID references and empty inputs without infinite loops", () => {
    const empty = computeBundleAssignments([]);
    expect(empty.assignments.size).toBe(0);
    expect(empty.promoted).toEqual([]);
    expect(empty.unclassified).toEqual([]);

    const cyclic = computeBundleAssignments([
      {
        guid: g(1),
        referencedGuids: [g(2), g(255)],
        relativePath: "Prefabs/vehicle_land.prefab",
      },
      {
        guid: g(2),
        referencedGuids: [g(1)],
        relativePath: "Material/land_wheel.mat",
      },
    ]);

    expect(cyclic.assignments.get("Prefabs/vehicle_land.prefab")).toBe(
      BUNDLE_LAND,
    );
    expect(cyclic.assignments.get("Material/land_wheel.mat")).toBe(BUNDLE_LAND);
    expect(cyclic.missingRefs).toEqual([
      { from: "Prefabs/vehicle_land.prefab", guid: g(255) },
    ]);
  });

  it("rewrites only assetBundleName in .meta files while preserving unrelated YAML and line endings", () => {
    const crlfMeta = [
      "fileFormatVersion: 2",
      "guid: 3ad0b9b59e9b1e94798aa29c1f2cc40c",
      "PrefabImporter:",
      "  externalObjects: {}",
      "  userData: keep-me",
      "  assetBundleName: valheim-vehicles",
      "  assetBundleVariant: hd",
      "",
    ].join("\r\n");

    const updated = updateMetaAssetBundleName(crlfMeta, BUNDLE_RAFT);
    expect(updated).toBe(
      [
        "fileFormatVersion: 2",
        "guid: 3ad0b9b59e9b1e94798aa29c1f2cc40c",
        "PrefabImporter:",
        "  externalObjects: {}",
        "  userData: keep-me",
        `  assetBundleName: ${BUNDLE_RAFT}`,
        "  assetBundleVariant: hd",
        "",
      ].join("\r\n"),
    );

    // No-op when already set to target bundle.
    expect(updateMetaAssetBundleName(updated, BUNDLE_RAFT)).toBe(updated);

    // Handles empty existing label and LF line endings.
    const lfMeta = "guid: 00000000000000000000000000000001\n  assetBundleName:\n  assetBundleVariant: \n";
    expect(updateMetaAssetBundleName(lfMeta, BUNDLE_SHADERS)).toBe(
      `guid: 00000000000000000000000000000001\n  assetBundleName: ${BUNDLE_SHADERS}\n  assetBundleVariant: \n`,
    );

    // Handles meta without assetBundleName line and empty content.
    expect(updateMetaAssetBundleName("guid: 0001\n", BUNDLE_CORE)).toBe(
      "guid: 0001\n",
    );
    expect(updateMetaAssetBundleName("", BUNDLE_CORE)).toBe("");
  });

  it("scans a real temporary Unity folder and applies non-overlapping labels end-to-end", () => {
    const tmpRoot = fs.mkdtempSync(path.join(os.tmpdir(), "vv-ab-split-"));
    try {
      const prefabsDir = path.join(tmpRoot, "Prefabs");
      const matDir = path.join(tmpRoot, "Material");
      const shaderDir = path.join(tmpRoot, "Shaders");
      fs.mkdirSync(prefabsDir, { recursive: true });
      fs.mkdirSync(matDir, { recursive: true });
      fs.mkdirSync(shaderDir, { recursive: true });

      const writeAsset = (rel: string, content: string, guid: string, bundle = "valheim-vehicles") => {
        const full = path.join(tmpRoot, rel);
        fs.writeFileSync(full, content, "utf8");
        fs.writeFileSync(
          `${full}.meta`,
          [
            "fileFormatVersion: 2",
            `guid: ${guid}`,
            "DefaultImporter:",
            "  userData: preserved",
            `  assetBundleName: ${bundle}`,
            "  assetBundleVariant: ",
            "",
          ].join("\r\n"),
          "utf8",
        );
      };

      writeAsset("Prefabs/custom_sail.prefab", `m_Mat: {guid: ${g(3)}}`, g(1));
      writeAsset("Prefabs/cannon_fixed.prefab", `m_Mat: {guid: ${g(3)}}`, g(2));
      writeAsset("Material/shared.mat", `m_Shader: {guid: ${g(4)}}`, g(3));
      writeAsset("Shaders/Hull.shader", "Shader \"VV/Hull\" {}", g(4), "");

      const scanned = scanUnityAssets(tmpRoot);
      expect(scanned).toHaveLength(4);

      const computed = computeBundleAssignments(scanned);
      expect(computed.assignments.get("Prefabs/custom_sail.prefab")).toBe(BUNDLE_RAFT);
      expect(computed.assignments.get("Prefabs/cannon_fixed.prefab")).toBe(BUNDLE_CANNONS);
      expect(computed.assignments.get("Material/shared.mat")).toBe(BUNDLE_CORE);
      expect(computed.assignments.get("Shaders/Hull.shader")).toBe(BUNDLE_SHADERS);

      const applied = applyBundleAssignments(scanned, computed.assignments);
      expect(applied.updated).toHaveLength(4);
      expect(applied.unchanged).toBe(0);

      const sharedMeta = fs.readFileSync(
        path.join(tmpRoot, "Material/shared.mat.meta"),
        "utf8",
      );
      expect(sharedMeta).toContain(`  assetBundleName: ${BUNDLE_CORE}\r\n`);
      expect(sharedMeta).toContain("  userData: preserved\r\n");

      // Second apply is idempotent.
      const reapplied = applyBundleAssignments(scanned, computed.assignments);
      expect(reapplied.updated).toHaveLength(0);
      expect(reapplied.unchanged).toBe(4);

      // Missing directory returns empty array cleanly.
      expect(scanUnityAssets(path.join(tmpRoot, "does-not-exist"))).toEqual([]);
    } finally {
      fs.rmSync(tmpRoot, { recursive: true, force: true });
    }
  });

  it("clears stale legacy unreferenced/scene-only valheim-vehicles assets", () => {
    const computed = computeBundleAssignments([
      {
        currentBundle: "valheim-vehicles",
        guid: g(50),
        referencedGuids: [],
        relativePath: "Material/iron_hull.mat",
      },
      {
        currentBundle: "valheim-vehicles",
        guid: g(51),
        referencedGuids: [],
        relativePath: "Material/WaterMaskMaterial.mat",
      },
      {
        currentBundle: "valheim-vehicles",
        guid: g(52),
        referencedGuids: [],
        relativePath: "Texture/sail_hide.png",
      },
    ]);

    expect(computed.assignments.get("Material/iron_hull.mat")).toBe("");
    expect(computed.assignments.get("Material/WaterMaskMaterial.mat")).toBe("");
    expect(computed.assignments.get("Texture/sail_hide.png")).toBe("");
    expect(computed.unclassified).toEqual([]);
    expect(computed.clearedAssets).toHaveLength(3);
  });

  it("never assigns bundles to non-bundleable script assets and clears pre-existing script labels", () => {
    expect(isNonBundleableAssetPath("SharedScripts/Land/MovingTreadComponent.cs")).toBe(true);
    expect(isNonBundleableAssetPath("Plugins/Zolantris.ModUtils.asmdef")).toBe(true);
    expect(isNonBundleableAssetPath("Scenes/RailNetworkTesting.unity")).toBe(true);
    expect(isNonBundleableAssetPath("Shaders/SharedHeightShader.cginc")).toBe(true);
    expect(isNonBundleableAssetPath("Shaders/Custom.hlsl")).toBe(true);
    expect(isNonBundleableAssetPath("Prefabs/vehicle_land.prefab")).toBe(false);

    const computed = computeBundleAssignments([
      {
        guid: g(100),
        referencedGuids: [g(101), g(102)],
        relativePath: "Prefabs/vehicle_land.prefab",
      },
      {
        currentBundle: BUNDLE_LAND,
        guid: g(101),
        referencedGuids: [],
        relativePath: "SharedScripts/Land/MovingTreadComponent.cs",
      },
      {
        guid: g(102),
        referencedGuids: [],
        relativePath: "SharedScripts/Land/OtherComponent.cs",
      },
      {
        currentBundle: BUNDLE_SHADERS,
        guid: g(103),
        referencedGuids: [],
        relativePath: "Shaders/SharedHeightShader.cginc",
      },
    ]);

    expect(computed.assignments.get("Prefabs/vehicle_land.prefab")).toBe(BUNDLE_LAND);
    expect(computed.assignments.get("SharedScripts/Land/MovingTreadComponent.cs")).toBe("");
    expect(computed.assignments.get("Shaders/SharedHeightShader.cginc")).toBe("");
    expect(computed.assignments.has("SharedScripts/Land/OtherComponent.cs")).toBe(false);
    expect(computed.clearedAssets).toEqual([
      {
        currentBundle: BUNDLE_SHADERS,
        guid: g(103),
        relativePath: "Shaders/SharedHeightShader.cginc",
      },
      {
        currentBundle: BUNDLE_LAND,
        guid: g(101),
        relativePath: "SharedScripts/Land/MovingTreadComponent.cs",
      },
    ]);
    expect(computed.unclassified).toEqual([]);
  });
});
