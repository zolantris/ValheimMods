import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

export const BUNDLE_CORE = "valheim-vehicles-core";
export const BUNDLE_SHADERS = "valheim-vehicles-shaders";
export const BUNDLE_POWER = "power-system";
export const BUNDLE_RAILS = "valheim-vehicles-rails";
export const BUNDLE_LOGISTICS = "valheim-vehicles-logistics";
export const BUNDLE_TOOLS = "valheim-vehicles-tools";
export const BUNDLE_UNDERWATER = "valheim-vehicles-underwater";
export const BUNDLE_LAND = "valheim-vehicles-land";
export const BUNDLE_RAFT = "valheim-vehicles-raft";
export const BUNDLE_CANNONS = "valheim-vehicles-cannons";
export const BUNDLE_SWIVELS = "valheim-vehicles-swivels";

export const ALL_BUNDLES = Object.freeze([
  BUNDLE_CORE,
  BUNDLE_SHADERS,
  BUNDLE_POWER,
  BUNDLE_RAILS,
  BUNDLE_LOGISTICS,
  BUNDLE_TOOLS,
  BUNDLE_UNDERWATER,
  BUNDLE_LAND,
  BUNDLE_RAFT,
  BUNDLE_CANNONS,
  BUNDLE_SWIVELS,
]);

export const DEFAULT_ASSETS_ROOT =
  "src/ValheimRAFT.Unity/Assets/ValheimVehicles";

const SHADER_EXTENSIONS = new Set([
  ".shader",
  ".shadervariants",
]);

const NON_BUNDLEABLE_EXTENSIONS = new Set([
  ".cs",
  ".js",
  ".boo",
  ".asmdef",
  ".asmref",
  ".cginc",
  ".hlsl",
  ".glslinc",
  ".dll",
  ".mdb",
  ".pdb",
  ".rsp",
  ".unity",
  ".md",
  ".txt",
]);

const YAML_ASSET_EXTENSIONS = new Set([
  ".anim",
  ".asset",
  ".controller",
  ".lighting",
  ".mat",
  ".mixer",
  ".overridecontroller",
  ".physicmaterial",
  ".prefab",
  ".rendertexture",
  ".spriteatlas",
  ".spriteatlasv2",
  ".unity",
]);

const META_GUID_RE = /^guid:\s*([0-9a-f]{32})\b/im;
const META_BUNDLE_NAME_RE = /^([ \t]*assetBundleName:)([^\r\n]*)$/m;
const YAML_GUID_RE = /\bguid:\s*([0-9a-f]{32})\b/gi;

/**
 * Normalizes a relative asset path to lowercase POSIX separators.
 * @param {string} assetPath
 * @returns {string}
 */
function normalizeRelPath(assetPath) {
  return String(assetPath ?? "")
    .replace(/\\/g, "/")
    .replace(/^\.?\//, "")
    .trim();
}

/**
 * Returns true if the asset path has a shader extension (.shader, .cginc, .hlsl, .shadervariants).
 * @param {string} assetPath
 * @returns {boolean}
 */
export function isShaderAssetPath(assetPath) {
  const ext = path.posix.extname(normalizeRelPath(assetPath).toLowerCase());
  return SHADER_EXTENSIONS.has(ext);
}

/**
 * Returns true if the asset path is a script, assembly definition, plugin, scene,
 * or text/doc file that Unity forbids inside regular AssetBundles.
 * @param {string} assetPath
 * @returns {boolean}
 */
export function isNonBundleableAssetPath(assetPath) {
  const ext = path.posix.extname(normalizeRelPath(assetPath).toLowerCase());
  return NON_BUNDLEABLE_EXTENSIONS.has(ext);
}

/**
 * Parses the Unity GUID from a `.meta` file's text contents.
 * @param {string} metaContent
 * @returns {string | null}
 */
export function parseMetaGuid(metaContent) {
  if (typeof metaContent !== "string" || metaContent.length === 0) {
    return null;
  }
  const match = META_GUID_RE.exec(metaContent);
  return match ? match[1].toLowerCase() : null;
}

/**
 * Parses the current `assetBundleName` value from a `.meta` file's text contents.
 * @param {string} metaContent
 * @returns {string}
 */
export function parseMetaAssetBundleName(metaContent) {
  if (typeof metaContent !== "string" || metaContent.length === 0) {
    return "";
  }
  const match = META_BUNDLE_NAME_RE.exec(metaContent);
  return match ? match[2].trim() : "";
}

/**
 * Extracts all unique, sorted 32-hex Unity GUID references from a YAML asset file.
 * @param {string} yamlContent
 * @returns {string[]}
 */
export function extractReferencedGuids(yamlContent) {
  if (typeof yamlContent !== "string" || yamlContent.length === 0) {
    return [];
  }
  const guids = new Set();
  YAML_GUID_RE.lastIndex = 0;
  let match = YAML_GUID_RE.exec(yamlContent);
  while (match !== null) {
    guids.add(match[1].toLowerCase());
    match = YAML_GUID_RE.exec(yamlContent);
  }
  return Array.from(guids).sort();
}

const EXPLICIT_CLEAR_PREFABS = new Set([
  "prefabs/anchor_full_chain.prefab",
  "prefabs/anchor_full_wood_test_variant.prefab",
]);

const EXPLICIT_CLEAR_LEGACY_ASSETS = new Set([
  // Completely unreferenced legacy assets
  "material/bronze_metal.mat",
  "material/bronze_nautilus_metal_rib 1.mat",
  "material/bronze_nautilus_metal_rib.mat",
  "material/cutout_wood_alt_piece_bg_valheim_wood_debug_1.mat",
  "material/dirtfloor 2.mat",
  "material/iron variant.mat",
  "material/iron_hull.mat",
  "material/masktest_wall.mat",
  "material/stake_iron.mat",
  "material/testmat.mat",
  "material/wood_alt_piece_bg_masked.mat",
  "material/wood_alt_piece_bg_rib variant.mat",
  "material/wood_alt_piece_bg_rib_2x2.mat",
  "material/wood_alt_piece_bg_rib_8x4.mat",
  "material/wood_piece_worn.mat",
  "texture/sail_hide.png",
  "texture/sail_hide_normal.png",
  // Scene/test-only or non-production references (zero C# LoadAsset refs)
  "material/boat_wood_worn.mat",
  "material/dirtfloor 1.mat",
  "material/doublesidedtransparentstencilmask.mat",
  "material/flametal_rustic.mat",
  "material/masktest_objectthroughwall.mat",
  "material/transparentdepthmasklayer3000.mat",
  "material/watermaskmaterial.mat",
  "material/wood_piece_rib.mat",
  "texture/sail_diffuse.png",
]);

/**
 * Returns true if an asset should have its `assetBundleName` explicitly cleared to `""`
 * (unused/test prefabs and verified unreferenced/scene-only legacy `valheim-vehicles` assets).
 * @param {string} relativePath
 * @returns {boolean}
 */
export function shouldClearAssetBundleLabel(relativePath) {
  const norm = normalizeRelPath(relativePath).toLowerCase();
  if (!norm) {
    return false;
  }
  if (EXPLICIT_CLEAR_PREFABS.has(norm) || EXPLICIT_CLEAR_LEGACY_ASSETS.has(norm)) {
    return true;
  }
  if (norm.startsWith("prefabs/test/") && norm.endsWith(".prefab")) {
    return true;
  }
  return false;
}

/**
 * Classifies a module-owned root asset path (relative to Assets/ValheimVehicles/)
 * into its target split AssetBundle name, or returns `null` for non-root dependencies
 * (materials, textures, meshes, audio, etc.) so transitive reference walking determines
 * single-module ownership vs promotion to `valheim-vehicles-core`.
 *
 * @param {string} relativePath
 * @returns {string | null}
 */
export function classifyAssetPath(relativePath) {
  const norm = normalizeRelPath(relativePath).toLowerCase();
  if (!norm) {
    return null;
  }

  // Unused/test prefabs must never be assigned to a split bundle.
  if (shouldClearAssetBundleLabel(norm)) {
    return null;
  }

  // Shaders always live in the dedicated shaders bundle regardless of directory.
  if (isShaderAssetPath(norm)) {
    return BUNDLE_SHADERS;
  }

  const base = path.posix.basename(norm);
  const ext = path.posix.extname(norm);

  // Top-level icon atlas, shared physic materials, and directly loaded core materials.
  if (base === "vehicle_icons.spriteatlasv2") {
    return BUNDLE_CORE;
  }
  if (base === "nonbouncymaterial.physicmaterial") {
    return BUNDLE_CORE;
  }
  if (
    norm === "material/debug_line_material.mat" ||
    norm === "material/double_sided_transparent.mat" ||
    norm === "material/transparentdepthmask.mat" ||
    norm === "material/waterheightmaterial.mat"
  ) {
    return BUNDLE_CORE;
  }

  // Icons packed by vehicle_icons.spriteatlasv2 live in core to avoid core -> raft dependency.
  if (
    norm === "icons/stag.png" ||
    norm === "icons/pirate_skull_uncompressed.png"
  ) {
    return BUNDLE_CORE;
  }

  // Directly loaded raft sail patterns (LoadValheimRaftAssets.cs).
  if (
    norm === "texture/pattern_dot.png" ||
    norm === "texture/pattern_dot2.png"
  ) {
    return BUNDLE_RAFT;
  }

  // Module-scoped non-prefab folders.
  if (norm.startsWith("vfx/eitrtransferbeam/")) {
    return BUNDLE_CORE;
  }
  if (norm.startsWith("externalassets/lightningbolt/")) {
    return BUNDLE_CORE;
  }
  if (norm.startsWith("externalassets/sounds/")) {
    if (
      base.includes("cannon") ||
      base.includes("explosion") ||
      base.includes("impact-hit") ||
      base.includes("motar") ||
      base.includes("mortar") ||
      base.includes("tank-reload")
    ) {
      return BUNDLE_CANNONS;
    }
    return BUNDLE_CORE;
  }

  // Only classify prefabs (and GUI/core roots above) as module roots.
  // Materials, textures, icons, and meshes stay null so single-owner deps stay private
  // to their module bundle and shared deps (2+ modules) promote to core.
  if (ext !== ".prefab") {
    return null;
  }

  const stem = base.slice(0, -ext.length);

  // Folder-based overrides under Prefabs/.
  if (
    norm === "prefabs/gui/edit_sail_panel.prefab" ||
    norm === "prefabs/gui/edit_texture_panel.prefab" ||
    norm === "prefabs/gui/edit_texture_panel 1.prefab"
  ) {
    return BUNDLE_RAFT;
  }
  if (norm.includes("/gui/")) {
    return BUNDLE_CORE;
  }
  if (norm.includes("/eitristoragenetwork/") || norm.includes("/eitrstoragenetwork/")) {
    return BUNDLE_LOGISTICS;
  }
  if (norm.includes("/eitrlavagenerator/")) {
    return BUNDLE_POWER;
  }
  if (norm.includes("/railrelayspire/") || norm.includes("/railvehicle/")) {
    return BUNDLE_RAILS;
  }
  if (norm.includes("/harnesssystem/")) {
    return BUNDLE_TOOLS;
  }
  if (norm.includes("/hulls-v4/")) {
    return BUNDLE_RAFT;
  }

  // Power module.
  if (
    stem.startsWith("mechanism_power_") ||
    stem === "pyloncoilbase" ||
    stem.includes("eitr_generator") ||
    stem.includes("eitr_lava")
  ) {
    return BUNDLE_POWER;
  }

  // Logistics module.
  if (stem.startsWith("storage-") || stem.startsWith("storage_")) {
    return BUNDLE_LOGISTICS;
  }

  // Rails module.
  if (
    stem === "vehicle_rail" ||
    stem.startsWith("rail_") ||
    stem.startsWith("railthruster")
  ) {
    return BUNDLE_RAILS;
  }

  // Tools module.
  if (
    stem === "telescope" ||
    stem === "player_harness" ||
    stem === "harness_mechanism" ||
    stem === "connector_panel" ||
    stem === "anchor_rope" ||
    stem === "anchor_dock" ||
    stem === "rope_ladder"
  ) {
    return BUNDLE_TOOLS;
  }

  // Underwater module.
  if (
    stem === "nautilus" ||
    stem.startsWith("nautilus_") ||
    stem === "shared_nautilus"
  ) {
    return BUNDLE_UNDERWATER;
  }

  // Land vehicles module.
  if (
    stem === "vehicle_land" ||
    stem.startsWith("wheel_") ||
    stem === "shared_tank_tread" ||
    stem.startsWith("tank_tread") ||
    stem === "rotation_engine"
  ) {
    return BUNDLE_LAND;
  }

  // Cannons module.
  if (stem.startsWith("cannon_") || stem === "powder_barrel") {
    return BUNDLE_CANNONS;
  }

  // SwivelMechanisms module.
  if (stem === "mechanism_swivel") {
    return BUNDLE_SWIVELS;
  }

  // Core shared prefabs (station, hammer, switches, activator plates,
  // base vehicle containers, steering wheel, keel, dirt floor, rams, and iron floor).
  if (
    stem === "vehicle_hammer" ||
    stem === "vehicle_station" ||
    stem === "mechanism_switch" ||
    stem === "mechanism_activator_plate" ||
    stem === "vehicle_ship" ||
    stem === "vehicle_ship_pieces" ||
    stem === "steering_wheel" ||
    stem === "dirt_floor" ||
    stem === "keel" ||
    stem === "keel_prow" ||
    stem.startsWith("ram_") ||
    stem.startsWith("shared_ram_") ||
    stem === "side_ram" ||
    stem === "hull_floor_4x4_iron"
  ) {
    return BUNDLE_CORE;
  }

  // Raft / ship module.
  if (
    stem === "shared_example_raft" ||
    stem.startsWith("hull_") ||
    stem.startsWith("shared_hull_") ||
    stem.startsWith("mast_") ||
    stem.startsWith("custom_sail") ||
    stem.startsWith("anchor_") ||
    stem === "chain_link" ||
    stem === "boarding_ramp" ||
    stem.startsWith("rudder_") ||
    stem.startsWith("shared_rudder_") ||
    stem === "propeller" ||
    stem === "bottom_stand" ||
    stem === "window_porthole_standalone" ||
    stem.startsWith("corner_windows")
  ) {
    return BUNDLE_RAFT;
  }

  return null;
}

/**
 * Updates only the `assetBundleName:` line inside a Unity `.meta` file while
 * preserving all unrelated YAML lines, indentation, and line endings.
 *
 * @param {string} metaContent
 * @param {string} bundleName
 * @returns {string}
 */
export function updateMetaAssetBundleName(metaContent, bundleName) {
  if (typeof metaContent !== "string" || metaContent.length === 0) {
    return "";
  }
  const normalizedTarget = String(bundleName ?? "").trim();
  const replacementSuffix = normalizedTarget.length > 0 ? ` ${normalizedTarget}` : " ";

  return metaContent.replace(META_BUNDLE_NAME_RE, (fullMatch, prefix, currentRaw) => {
    if (currentRaw.trim() === normalizedTarget) {
      return fullMatch;
    }
    return `${prefix}${replacementSuffix}`;
  });
}

/**
 * Recursively scans a Unity assets directory for `.meta` files and extracts
 * GUIDs, existing bundle labels, and YAML GUID references.
 *
 * @param {string} rootDir
 * @returns {Array<{
 *   assetPath: string,
 *   metaPath: string,
 *   relativePath: string,
 *   guid: string | null,
 *   currentBundle: string,
 *   extension: string,
 *   referencedGuids: string[],
 *   isDirectory: boolean,
 * }>}
 */
export function scanUnityAssets(rootDir) {
  const absRoot = path.resolve(rootDir);
  if (!fs.existsSync(absRoot)) {
    return [];
  }

  const stat = fs.statSync(absRoot);
  if (!stat.isDirectory()) {
    return [];
  }

  const results = [];

  const walk = (dir) => {
    const entries = fs
      .readdirSync(dir, { withFileTypes: true })
      .sort((a, b) => a.name.localeCompare(b.name));

    for (const entry of entries) {
      const fullPath = path.join(dir, entry.name);
      if (entry.isDirectory()) {
        walk(fullPath);
        continue;
      }
      if (!entry.name.endsWith(".meta")) {
        continue;
      }

      const assetPath = fullPath.slice(0, -".meta".length);
      if (!fs.existsSync(assetPath)) {
        continue;
      }

      const assetStat = fs.statSync(assetPath);
      const isDirectory = assetStat.isDirectory();
      const relativePath = path
        .relative(absRoot, assetPath)
        .replace(/\\/g, "/");
      const metaContent = fs.readFileSync(fullPath, "utf8");
      const guid = parseMetaGuid(metaContent);
      const currentBundle = parseMetaAssetBundleName(metaContent);
      const extension = isDirectory
        ? ""
        : path.posix.extname(relativePath).toLowerCase();

      let referencedGuids = [];
      if (!isDirectory && YAML_ASSET_EXTENSIONS.has(extension)) {
        const assetContent = fs.readFileSync(assetPath, "utf8");
        referencedGuids = extractReferencedGuids(assetContent);
      }

      results.push({
        assetPath,
        currentBundle,
        extension,
        guid,
        isDirectory,
        metaPath: fullPath,
        referencedGuids,
        relativePath,
      });
    }
  };

  walk(absRoot);
  return results;
}

/**
 * Computes non-overlapping split AssetBundle assignments via transitive GUID reference
 * traversal from each classified module root asset.
 *
 * - Shader assets (`.shader`, `.cginc`, `.hlsl`, `.shadervariants`) are always assigned
 *   to `valheim-vehicles-shaders`.
 * - Dependencies referenced by exactly 1 module bundle stay private to that module.
 * - Dependencies referenced by 2+ module bundles are automatically promoted to
 *   `valheim-vehicles-core` (or `valheim-vehicles-shaders` for shader files).
 *
 * @param {Array<{
 *   relativePath: string,
 *   guid: string | null,
 *   currentBundle?: string,
 *   referencedGuids?: string[],
 *   isDirectory?: boolean,
 *   assetPath?: string,
 *   metaPath?: string,
 * }>} assets
 * @param {{ classify?: (relativePath: string) => string | null }} [options]
 */
export function computeBundleAssignments(assets, options = {}) {
  const classify = options.classify ?? classifyAssetPath;
  const assignments = new Map();
  const clearedAssets = [];
  const bundleCounts = {};
  const promoted = [];
  const unclassified = [];
  const missingRefs = [];

  if (!Array.isArray(assets) || assets.length === 0) {
    return {
      assignments,
      bundleCounts,
      clearedAssets,
      missingRefs,
      promoted,
      unclassified,
    };
  }

  const guidToAsset = new Map();
  const fileAssets = [];

  for (const asset of assets) {
    if (!asset || asset.isDirectory) {
      continue;
    }
    const normRel = normalizeRelPath(asset.relativePath);
    if (!normRel) {
      continue;
    }
    fileAssets.push(asset);
    if (
      !isNonBundleableAssetPath(normRel) &&
      typeof asset.guid === "string" &&
      /^[0-9a-f]{32}$/i.test(asset.guid)
    ) {
      guidToAsset.set(asset.guid.toLowerCase(), asset);
    }
  }

  // Track which module bundles reach each asset GUID.
  /** @type {Map<string, Set<string>>} */
  const ownersByGuid = new Map();
  /** @type {Map<string, string | null>} */
  const directByAsset = new Map();

  for (const asset of fileAssets) {
    if (isNonBundleableAssetPath(asset.relativePath)) {
      directByAsset.set(asset, null);
      continue;
    }

    const directBundle = classify(asset.relativePath) ?? null;
    directByAsset.set(asset, directBundle);

    const guid = asset.guid ? asset.guid.toLowerCase() : null;
    if (!directBundle || directBundle === BUNDLE_SHADERS || !guid) {
      continue;
    }

    // BFS transitive walk from this module root.
    const queue = [guid];
    const visited = new Set([guid]);

    while (queue.length > 0) {
      const currentGuid = queue.shift();
      const currentAsset = guidToAsset.get(currentGuid);
      if (!currentAsset || isNonBundleableAssetPath(currentAsset.relativePath)) {
        continue;
      }

      let owners = ownersByGuid.get(currentGuid);
      if (!owners) {
        owners = new Set();
        ownersByGuid.set(currentGuid, owners);
      }
      owners.add(directBundle);

      if (!Array.isArray(currentAsset.referencedGuids)) {
        continue;
      }

      for (const rawRef of currentAsset.referencedGuids) {
        if (typeof rawRef !== "string") {
          continue;
        }
        const refGuid = rawRef.toLowerCase();
        const refAsset = guidToAsset.get(refGuid);
        if (!refAsset) {
          missingRefs.push({
            from: currentAsset.relativePath,
            guid: refGuid,
          });
          continue;
        }
        if (isNonBundleableAssetPath(refAsset.relativePath)) {
          continue;
        }
        if (!visited.has(refGuid)) {
          visited.add(refGuid);
          queue.push(refGuid);
        }
      }
    }
  }

  for (const asset of fileAssets) {
    const guid = asset.guid ? asset.guid.toLowerCase() : null;
    if (isNonBundleableAssetPath(asset.relativePath)) {
      if (
        typeof asset.currentBundle === "string" &&
        asset.currentBundle.trim().length > 0
      ) {
        assignments.set(asset.relativePath, "");
        clearedAssets.push({
          currentBundle: asset.currentBundle,
          guid,
          relativePath: asset.relativePath,
        });
      }
      continue;
    }

    const directBundle = directByAsset.get(asset) ?? null;
    const owners = guid ? ownersByGuid.get(guid) : undefined;
    const ownerList = owners ? Array.from(owners).sort() : [];
    const shader = isShaderAssetPath(asset.relativePath);

    let assignedBundle = null;

    if (shader) {
      assignedBundle = BUNDLE_SHADERS;
      if (ownerList.length >= 2) {
        promoted.push({
          bundle: BUNDLE_SHADERS,
          guid,
          owners: ownerList,
          relativePath: asset.relativePath,
        });
      }
    } else if (directBundle === BUNDLE_CORE) {
      assignedBundle = BUNDLE_CORE;
      if (ownerList.length >= 2) {
        promoted.push({
          bundle: BUNDLE_CORE,
          guid,
          owners: ownerList,
          relativePath: asset.relativePath,
        });
      }
    } else if (ownerList.length >= 2) {
      assignedBundle = BUNDLE_CORE;
      promoted.push({
        bundle: BUNDLE_CORE,
        guid,
        owners: ownerList,
        relativePath: asset.relativePath,
      });
    } else if (ownerList.length === 1) {
      assignedBundle = ownerList[0];
    } else if (directBundle) {
      assignedBundle = directBundle;
    }

    if (assignedBundle) {
      assignments.set(asset.relativePath, assignedBundle);
      bundleCounts[assignedBundle] = (bundleCounts[assignedBundle] ?? 0) + 1;
    } else if (shouldClearAssetBundleLabel(asset.relativePath)) {
      assignments.set(asset.relativePath, "");
      clearedAssets.push({
        currentBundle: asset.currentBundle ?? "",
        guid,
        relativePath: asset.relativePath,
      });
    } else if (
      (typeof asset.currentBundle === "string" &&
        asset.currentBundle.trim().length > 0) ||
      path.posix.extname(asset.relativePath).toLowerCase() === ".prefab"
    ) {
      unclassified.push({
        currentBundle: asset.currentBundle ?? "",
        guid,
        relativePath: asset.relativePath,
      });
    }
  }

  clearedAssets.sort((a, b) => a.relativePath.localeCompare(b.relativePath));
  promoted.sort((a, b) => a.relativePath.localeCompare(b.relativePath));
  unclassified.sort((a, b) => a.relativePath.localeCompare(b.relativePath));

  const sortedBundleCounts = {};
  for (const key of Object.keys(bundleCounts).sort()) {
    sortedBundleCounts[key] = bundleCounts[key];
  }

  return {
    assignments,
    bundleCounts: sortedBundleCounts,
    clearedAssets,
    missingRefs,
    promoted,
    unclassified,
  };
}

/**
 * Applies computed bundle assignments to `.meta` files on disk.
 * Values equal to `""` explicitly clear `assetBundleName` in the `.meta` file.
 * @param {Array<{ metaPath: string, relativePath: string }>} assets
 * @param {Map<string, string>} assignments
 * @returns {{ updated: string[], unchanged: number }}
 */
export function applyBundleAssignments(assets, assignments) {
  const updated = [];
  let unchanged = 0;

  for (const asset of assets) {
    if (!asset || asset.isDirectory || !asset.metaPath) {
      continue;
    }
    if (!assignments.has(asset.relativePath)) {
      continue;
    }
    const targetBundle = assignments.get(asset.relativePath);
    if (targetBundle === null || targetBundle === undefined) {
      continue;
    }
    const original = fs.readFileSync(asset.metaPath, "utf8");
    const next = updateMetaAssetBundleName(original, targetBundle);
    if (next !== original) {
      fs.writeFileSync(asset.metaPath, next, "utf8");
      updated.push(asset.relativePath);
    } else {
      unchanged += 1;
    }
  }

  return { unchanged, updated };
}

/**
 * Parses CLI flags (`--root <path>`, `--apply`, `--dry-run`).
 * @param {string[]} argv
 */
function parseCliArgs(argv) {
  let root = DEFAULT_ASSETS_ROOT;
  let apply = false;

  for (let i = 0; i < argv.length; i += 1) {
    const arg = argv[i];
    if (arg === "--apply") {
      apply = true;
    } else if (arg === "--dry-run") {
      apply = false;
    } else if (arg === "--root" && i + 1 < argv.length) {
      root = argv[i + 1];
      i += 1;
    } else if (arg.startsWith("--root=")) {
      root = arg.slice("--root=".length);
    } else {
      throw new Error(`Unknown argument: ${arg}`);
    }
  }

  return { apply, root };
}

function printReport(root, result, modeLabel) {
  console.log(`AssetBundle split report (${modeLabel})`);
  console.log(`Root: ${root}`);
  console.log(`Total assigned assets: ${result.assignments.size}`);
  console.log("Bundle counts:");
  for (const [bundle, count] of Object.entries(result.bundleCounts)) {
    console.log(`  - ${bundle}: ${count}`);
  }

  console.log(`Promoted shared assets (2+ modules): ${result.promoted.length}`);
  for (const item of result.promoted) {
    console.log(
      `  - ${item.relativePath} -> ${item.bundle} (from: ${item.owners.join(", ")})`,
    );
  }

  if (result.clearedAssets?.length) {
    console.log(`Cleared unused/test prefab labels: ${result.clearedAssets.length}`);
    for (const item of result.clearedAssets) {
      const label = item.currentBundle ? ` [was: ${item.currentBundle}]` : "";
      console.log(`  - ${item.relativePath}${label}`);
    }
  }

  console.log(`Unclassified assets: ${result.unclassified.length}`);
  for (const item of result.unclassified) {
    const label = item.currentBundle ? ` [current: ${item.currentBundle}]` : "";
    console.log(`  - ${item.relativePath}${label}`);
  }
}

const isMainModule =
  process.argv[1] &&
  path.resolve(process.argv[1]) ===
    path.resolve(fileURLToPath(import.meta.url));

if (isMainModule) {
  try {
    const { apply, root } = parseCliArgs(process.argv.slice(2));
    const absRoot = path.resolve(root);
    if (!fs.existsSync(absRoot)) {
      console.error(`Assets root not found: ${absRoot}`);
      process.exit(1);
    }

    const assets = scanUnityAssets(absRoot);
    const result = computeBundleAssignments(assets);
    printReport(absRoot, result, apply ? "apply" : "dry-run");

    if (apply) {
      const { updated, unchanged } = applyBundleAssignments(
        assets,
        result.assignments,
      );
      console.log(
        `Applied updates: ${updated.length} file(s) modified, ${unchanged} unchanged.`,
      );
    }
  } catch (err) {
    console.error(err instanceof Error ? err.message : String(err));
    process.exit(1);
  }
}
