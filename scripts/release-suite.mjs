import { execFileSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { validateRegistryFile } from "./validate-packages.mjs";

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);

/**
 * Bumps a plain MAJOR.MINOR.PATCH SemVer string.
 * @param {string} version
 * @param {"patch" | "minor" | "major"} bump
 * @returns {string}
 */
export function bumpSemVer(version, bump = "patch") {
  const match = String(version ?? "")
    .trim()
    .match(/^(\d+)\.(\d+)\.(\d+)$/);
  if (!match) {
    throw new Error(
      `Invalid SemVer '${version}'. Thunderstore packages require plain MAJOR.MINOR.PATCH.`,
    );
  }

  let major = Number(match[1]);
  let minor = Number(match[2]);
  let patch = Number(match[3]);

  if (bump === "major") {
    major += 1;
    minor = 0;
    patch = 0;
  } else if (bump === "minor") {
    minor += 1;
    patch = 0;
  } else if (bump === "patch") {
    patch += 1;
  } else {
    throw new Error(
      `Invalid bump kind '${bump}'. Expected 'patch', 'minor', or 'major'.`,
    );
  }

  return `${major}.${minor}.${patch}`;
}

/**
 * Reads a package's current version from its Thunderstore manifest.json if present,
 * otherwise falls back to `<suiteMajorVersion>.0.0` (or `1.0.0` for Tier-1 foundation libs).
 */
export function resolveCurrentPackageVersion(pkg, suiteMajorVersion, repoRoot) {
  if (pkg.manifestPath && repoRoot) {
    const abs = path.resolve(
      repoRoot,
      pkg.manifestPath.replace(/\\/g, path.sep),
    );
    if (fs.existsSync(abs)) {
      const manifest = JSON.parse(fs.readFileSync(abs, "utf8"));
      if (manifest.version_number) {
        return String(manifest.version_number).trim();
      }
    }
  }

  return pkg.tier === "lib" ? "1.0.0" : `${suiteMajorVersion}.0.0`;
}

/**
 * Selects which packages should be included in a release-suite run.
 * - `all: true`: all active (non-bundled) packages (or all packages when `includePlanned: true`).
 * - `changedOnly: true`: packages whose folder/csproj/manifestPath intersect `changedFiles`,
 *   plus transitive dependents when `bump === "major"` (per Section 0.4.1 Major-Break Cascade Matrix).
 */
export function selectPackagesForRelease(registry, options = {}) {
  const {
    all = false,
    includePlanned = false,
    changedFiles = [],
    bump = "patch",
  } = options;

  const eligible = registry.packages.filter(
    (pkg) => !pkg.bundledIn && (includePlanned || pkg.status === "active"),
  );
  const byId = new Map(eligible.map((p) => [p.id, p]));

  if (all) {
    return eligible.map((p) => p.id);
  }

  const normalizedFiles = changedFiles.map((f) =>
    String(f).replace(/\\/g, "/").toLowerCase(),
  );
  const selected = new Set();

  for (const pkg of eligible) {
    const prefixes = [];
    if (pkg.folder) prefixes.push(`${pkg.folder.replace(/\\/g, "/").toLowerCase()}/`);
    if (pkg.csproj) prefixes.push(pkg.csproj.replace(/\\/g, "/").toLowerCase());
    if (pkg.manifestPath)
      prefixes.push(pkg.manifestPath.replace(/\\/g, "/").toLowerCase());

    const touched = normalizedFiles.some((file) =>
      prefixes.some((p) => (p.endsWith("/") ? file.startsWith(p) : file === p)),
    );
    if (touched) {
      selected.add(pkg.id);
    }
  }

  // On a MAJOR bump, cascade to direct and transitive dependents (Section 0.4.1)
  if (bump === "major" && selected.size > 0) {
    let added = true;
    while (added) {
      added = false;
      for (const pkg of eligible) {
        if (selected.has(pkg.id)) continue;
        if ((pkg.dependsOn ?? []).some((dep) => selected.has(dep))) {
          selected.add(pkg.id);
          added = true;
        }
      }
    }
  }

  return Array.from(selected).filter((id) => byId.has(id));
}

/**
 * Generates an umbrella `release-manifest.json` ordered strictly bottom-up by DAG publish tier
 * for consumption by `.github/workflows/publish-thunderstore.yml` (Sections 0.4.2 & 0.4.5).
 */
export function buildReleaseManifest(registry, publishTiers, selectedIds, options = {}) {
  const {
    bump = "patch",
    repoRoot = "",
    releaseTag = "",
    timestamp = new Date().toISOString(),
  } = options;

  const selectedSet = new Set(selectedIds);
  const byId = new Map(registry.packages.map((p) => [p.id, p]));
  const entries = [];
  let publishOrder = 0;

  for (let tierIndex = 0; tierIndex < publishTiers.length; tierIndex++) {
    for (const id of publishTiers[tierIndex]) {
      if (!selectedSet.has(id)) continue;
      const pkg = byId.get(id);
      if (!pkg) continue;

      const previousVersion = resolveCurrentPackageVersion(
        pkg,
        registry.suiteMajorVersion,
        repoRoot,
      );
      const nextVersion = bumpSemVer(previousVersion, bump);
      const zipAsset = `${pkg.id}-${nextVersion}.zip`;

      entries.push({
        id: pkg.id,
        guid: pkg.guid,
        tier: pkg.tier,
        dagTierIndex: tierIndex,
        publishOrder: publishOrder++,
        folder: pkg.folder ?? "",
        hexiumConfigPath: pkg.hexiumConfigPath ?? "",
        previousVersion,
        version: nextVersion,
        zipAsset,
        dependsOn: pkg.dependsOn ?? [],
        submissionState: "pending",
        attemptCount: 0,
        lastError: null,
        verifiedAtUtc: null,
      });
    }
  }

  const computedTag =
    releaseTag ||
    `ValheimVehicles-Suite-v${registry.suiteMajorVersion}-${timestamp.slice(0, 10).replace(/-/g, ".")}`;

  return {
    schemaVersion: 1,
    releaseTag: computedTag,
    generatedAtUtc: timestamp,
    bump,
    packages: entries,
  };
}

export function getGitChangedFiles(repoRoot, baseRef = "origin/main") {
  try {
    const committed = execFileSync(
      "git",
      ["diff", "--name-only", `${baseRef}...HEAD`],
      { cwd: repoRoot, encoding: "utf8" },
    )
      .split(/\r?\n/)
      .filter(Boolean);
    const local = execFileSync("git", ["diff", "--name-only"], {
      cwd: repoRoot,
      encoding: "utf8",
    })
      .split(/\r?\n/)
      .filter(Boolean);
    return Array.from(new Set([...committed, ...local]));
  } catch {
    return [];
  }
}

const PACKAGE_DLLS = {
  "zolantris-ModUtils": ["Zolantris.ModUtils.dll", "ZdoWatcher.dll", "ServerSync.dll"],
  "zolantris-RemoteJsonLib": ["RemoteJsonLib.dll"],
  "zolantris-VehicleCore": ["VehicleCore.dll", "ConvexHullLib.dll", "DynamicLocations.dll"],
  "zolantris-ConvexHullLib": ["ConvexHullLib.dll"],
  "zolantris-PowerSystem": ["PowerSystem.dll"],
  "zolantris-ValheimRAFT": ["ValheimRAFT.dll"],
  "zolantris-Cannons": ["Cannons.dll"],
  "zolantris-Logistics": ["VehicleLogistics.dll"],
  "zolantris-VehicleUnderwater": ["VehicleUnderwater.dll"],
  "zolantris-VehicleLand": ["VehicleLand.dll"],
  "zolantris-VehicleRails": ["VehicleRails.dll"],
  "zolantris-VehicleTools": ["VehicleTools.dll"],
  "zolantris-SwivelMechanisms": ["SwivelMechanisms.dll"],
};

function findPluginCsFiles(folderPath, maxDepth = 2) {
  const results = [];
  if (!fs.existsSync(folderPath)) return results;
  const walk = (dir, depth) => {
    if (depth > maxDepth) return;
    for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
      const fullPath = path.join(dir, entry.name);
      if (entry.isDirectory()) {
        if (entry.name === "bin" || entry.name === "obj") continue;
        walk(fullPath, depth + 1);
      } else if (entry.isFile() && /Plugin\.cs$/i.test(entry.name)) {
        results.push(fullPath);
      }
    }
  };
  walk(folderPath, 0);
  return results.sort();
}

function defaultCompressDirectory(sourceDir, destinationZip) {
  if (fs.existsSync(destinationZip)) {
    fs.rmSync(destinationZip, { force: true });
  }
  fs.mkdirSync(path.dirname(destinationZip), { recursive: true });
  if (process.platform === "win32") {
    const escapedSrc = path.join(sourceDir, "*").replace(/'/g, "''");
    const escapedDest = destinationZip.replace(/'/g, "''");
    execFileSync(
      "powershell",
      [
        "-NoProfile",
        "-NonInteractive",
        "-Command",
        `Compress-Archive -Path '${escapedSrc}' -DestinationPath '${escapedDest}' -Force`,
      ],
      { stdio: "inherit" },
    );
  } else {
    execFileSync("zip", ["-r", destinationZip, "."], {
      cwd: sourceDir,
      stdio: "inherit",
    });
  }
}

function copyDirRecursive(srcDir, destDir) {
  fs.mkdirSync(destDir, { recursive: true });
  for (const entry of fs.readdirSync(srcDir, { withFileTypes: true })) {
    const src = path.join(srcDir, entry.name);
    const dest = path.join(destDir, entry.name);
    if (entry.isDirectory()) {
      copyDirRecursive(src, dest);
    } else if (entry.isFile()) {
      fs.copyFileSync(src, dest);
    }
  }
}

function resolvePackageDllNames(pkg) {
  if (PACKAGE_DLLS[pkg.id]) {
    return PACKAGE_DLLS[pkg.id];
  }
  if (pkg.csproj) {
    const stem = path.basename(pkg.csproj, path.extname(pkg.csproj));
    return [`${stem}.dll`];
  }
  return [];
}

function findDllPath(dllName, pkg, buildBinDir, configuration) {
  const candidates = [];
  if (pkg.folder) {
    const folderName = path.basename(pkg.folder.replace(/\\/g, "/"));
    candidates.push(path.join(buildBinDir, folderName, configuration, dllName));
  }
  if (pkg.csproj) {
    const projName = path.basename(pkg.csproj, path.extname(pkg.csproj));
    candidates.push(path.join(buildBinDir, projName, configuration, dllName));
  }
  const dllStem = path.basename(dllName, path.extname(dllName));
  candidates.push(path.join(buildBinDir, dllStem, configuration, dllName));
  candidates.push(path.join(buildBinDir, "VehicleCore", configuration, dllName));
  candidates.push(path.join(buildBinDir, "ModUtils", configuration, dllName));
  candidates.push(path.join(buildBinDir, "ValheimRAFT", configuration, dllName));

  for (const candidate of candidates) {
    if (fs.existsSync(candidate)) {
      return candidate;
    }
  }
  return null;
}

/**
 * Rewrites Thunderstore `manifest.json` files (`version_number` and matching
 * minimum `dependencies` versions), `build/valheimraft_version.props`, and
 * plugin `.cs` version/dependency constants for all entries in a release manifest.
 */
export function applyReleaseManifest(registry, manifest, repoRoot) {
  const byId = new Map(registry.packages.map((p) => [p.id, p]));
  const nextVersions = new Map(manifest.packages.map((p) => [p.id, p.version]));
  const updatedFiles = [];

  for (const entry of manifest.packages) {
    const pkg = byId.get(entry.id);
    if (!pkg?.manifestPath) continue;
    const absManifest = path.resolve(
      repoRoot,
      pkg.manifestPath.replace(/\\/g, path.sep),
    );
    if (!fs.existsSync(absManifest)) continue;

    const data = JSON.parse(fs.readFileSync(absManifest, "utf8"));
    data.version_number = entry.version;
    if (Array.isArray(data.dependencies)) {
      data.dependencies = data.dependencies.map((depStr) => {
        const trimmed = String(depStr).trim();
        const lastDash = trimmed.lastIndexOf("-");
        if (lastDash <= 0) return depStr;
        const depId = trimmed.slice(0, lastDash);
        const nextDepVer = nextVersions.get(depId);
        return nextDepVer ? `${depId}-${nextDepVer}` : depStr;
      });
    }

    fs.writeFileSync(absManifest, `${JSON.stringify(data, null, 2)}\n`, "utf8");
    updatedFiles.push(absManifest);
  }

  // Update build/valheimraft_version.props when VehicleCore or ValheimRAFT changes
  const propsVersion =
    nextVersions.get("zolantris-VehicleCore") ??
    nextVersions.get("zolantris-ValheimRAFT") ??
    null;
  if (propsVersion) {
    const propsPath = path.resolve(repoRoot, "build", "valheimraft_version.props");
    if (fs.existsSync(propsPath)) {
      const original = fs.readFileSync(propsPath, "utf8");
      const majorMatch = /^(\d+)\./.exec(propsVersion);
      let updated = original.replace(
        /(<Version>)([^<]+)(<\/Version>)/,
        `$1${propsVersion}$3`,
      );
      if (majorMatch) {
        updated = updated.replace(
          /(<AssemblyVersion>)([^<]+)(<\/AssemblyVersion>)/,
          `$1${majorMatch[1]}.0.0.0$3`,
        );
      }
      if (updated !== original) {
        fs.writeFileSync(propsPath, updated, "utf8");
        updatedFiles.push(propsPath);
      }
    }
  }

  // Update plugin .cs files: `const string Version = "<ver>"` for bumped packages,
  // and `[BepInDependency(VehicleCoreApi.PluginGuid, "<ver>")]` when VehicleCore is bumped.
  const nextCoreVersion = nextVersions.get("zolantris-VehicleCore") ?? null;
  const touchedPluginFiles = new Set();

  for (const pkg of registry.packages) {
    if (!pkg.folder || !pkg.hasCode) continue;
    const pkgNextVer = nextVersions.get(pkg.id) ?? null;
    if (!pkgNextVer && !nextCoreVersion) continue;

    const absFolder = path.resolve(
      repoRoot,
      pkg.folder.replace(/\\/g, path.sep),
    );
    const pluginFiles = findPluginCsFiles(absFolder);
    for (const pluginFile of pluginFiles) {
      if (touchedPluginFiles.has(pluginFile)) continue;
      const original = fs.readFileSync(pluginFile, "utf8");
      let updated = original;

      if (pkgNextVer) {
        updated = updated.replace(
          /(\bconst\s+string\s+Version\s*=\s*")([^"]+)(")/g,
          `$1${pkgNextVer}$3`,
        );
      }
      if (nextCoreVersion) {
        updated = updated.replace(
          /(\[BepInDependency\(\s*VehicleCoreApi\.PluginGuid\s*,\s*")([^"]+)("\s*\)\])/g,
          `$1${nextCoreVersion}$3`,
        );
      }

      if (updated !== original) {
        fs.writeFileSync(pluginFile, updated, "utf8");
        updatedFiles.push(pluginFile);
        touchedPluginFiles.add(pluginFile);
      }
    }
  }

  return updatedFiles;
}

/**
 * Generates a staging plan for Nexus / manual / beta packaging flavors (Section 0.5).
 */
export function buildFlavorBundlePlan(registry, flavor = "modular") {
  const normalized = String(flavor ?? "modular").toLowerCase();
  if (normalized === "beta") {
    return {
      flavor: "beta",
      archiveName: `ValheimVehicles-Beta-v${registry.suiteMajorVersion}.0.0.zip`,
      manifestPath: "src/ValheimVehiclesFull/ThunderstoreBeta/manifest.json",
      includedPackages: registry.packages
        .filter((p) => p.hasCode)
        .map((p) => p.id),
      externalDependencies: ["denikson-BepInExPack_Valheim", "ValheimModding-Jotunn"],
    };
  }
  if (normalized === "all-in-one") {
    return {
      flavor: "all-in-one",
      archiveName: `ValheimVehicles-Complete-AllInOne-v${registry.suiteMajorVersion}.0.0.zip`,
      manifestPath: "src/ValheimVehiclesFull/Thunderstore/manifest.json",
      includedPackages: registry.packages
        .filter((p) => p.hasCode)
        .map((p) => p.id),
      externalDependencies: ["denikson-BepInExPack_Valheim", "ValheimModding-Jotunn"],
    };
  }
  if (normalized === "lite") {
    const liteIds = new Set([
      "zolantris-ModUtils",
      "zolantris-ConvexHullLib",
      "zolantris-VehicleCore",
      "zolantris-VehicleTools",
      "zolantris-ValheimRAFT",
    ]);
    return {
      flavor: "lite",
      archiveName: `ValheimRAFT-Lite-WaterOnly-v${registry.suiteMajorVersion}.0.0.zip`,
      manifestPath: "src/ValheimVehiclesFull/Thunderstore/manifest.json",
      includedPackages: registry.packages
        .filter((p) => liteIds.has(p.id))
        .map((p) => p.id),
      externalDependencies: ["denikson-BepInExPack_Valheim", "ValheimModding-Jotunn"],
    };
  }
  return {
    flavor: "modular",
    archiveName: null,
    manifestPath: null,
    includedPackages: registry.packages
      .filter((p) => !p.bundledIn)
      .map((p) => p.id),
    externalDependencies: ["denikson-BepInExPack_Valheim", "ValheimModding-Jotunn"],
  };
}

/**
 * Stages and compresses modular or monolith (all-in-one / lite / beta) release archives.
 */
export function stageAndPackArchives(registry, manifest, options = {}) {
  const {
    repoRoot = path.resolve(__dirname, ".."),
    flavor = "modular",
    outputDir = path.join(repoRoot, "build", "release-suite"),
    buildBinDir = path.join(repoRoot, "build", "bin"),
    configuration = "Release",
    compressFn = defaultCompressDirectory,
  } = options;

  const absOutputDir = path.resolve(outputDir);
  const stagingRoot = path.join(absOutputDir, ".staging");
  fs.mkdirSync(absOutputDir, { recursive: true });
  if (fs.existsSync(stagingRoot)) {
    fs.rmSync(stagingRoot, { recursive: true, force: true });
  }
  fs.mkdirSync(stagingRoot, { recursive: true });

  const byId = new Map(registry.packages.map((p) => [p.id, p]));
  const normalizedFlavor = String(flavor ?? "modular").toLowerCase();
  const results = [];

  const copyPackageAssets = (pkg, stageDir, stagedFiles) => {
    if (!pkg?.folder) return;
    const absFolder = path.resolve(repoRoot, pkg.folder.replace(/\\/g, path.sep));
    const translationsDir = path.join(absFolder, "Assets", "Translations");
    if (fs.existsSync(translationsDir)) {
      const dest = path.join(stageDir, "Assets", "Translations");
      copyDirRecursive(translationsDir, dest);
      stagedFiles.push("Assets/Translations");
    }
    for (const bundleRel of ["Assets/AssetBundle", "AssetBundle"]) {
      const bundleDir = path.join(absFolder, bundleRel.replace(/\//g, path.sep));
      if (fs.existsSync(bundleDir)) {
        const dest = path.join(stageDir, bundleRel.replace(/\//g, path.sep));
        copyDirRecursive(bundleDir, dest);
        stagedFiles.push(bundleRel);
      }
    }
  };

  const copyPackageDlls = (pkg, stageDir, stagedFiles) => {
    if (!pkg?.hasCode) return;
    for (const dllName of resolvePackageDllNames(pkg)) {
      const src = findDllPath(dllName, pkg, buildBinDir, configuration);
      if (src) {
        fs.copyFileSync(src, path.join(stageDir, dllName));
        stagedFiles.push(dllName);
      }
    }
  };

  if (normalizedFlavor === "modular") {
    for (const entry of manifest.packages ?? []) {
      const pkg = byId.get(entry.id);
      if (!pkg) continue;

      const stageDir = path.join(stagingRoot, entry.id);
      fs.mkdirSync(stageDir, { recursive: true });
      const stagedFiles = [];

      copyPackageDlls(pkg, stageDir, stagedFiles);
      copyPackageAssets(pkg, stageDir, stagedFiles);

      if (pkg.manifestPath) {
        const absManifest = path.resolve(repoRoot, pkg.manifestPath.replace(/\\/g, path.sep));
        if (fs.existsSync(absManifest)) {
          fs.copyFileSync(absManifest, path.join(stageDir, "manifest.json"));
          stagedFiles.push("manifest.json");
          const iconPath = path.join(path.dirname(absManifest), "icon.png");
          if (fs.existsSync(iconPath)) {
            fs.copyFileSync(iconPath, path.join(stageDir, "icon.png"));
            stagedFiles.push("icon.png");
          }
        }
      }

      if (pkg.folder) {
        const readmePath = path.resolve(
          repoRoot,
          pkg.folder.replace(/\\/g, path.sep),
          "README.md",
        );
        if (fs.existsSync(readmePath)) {
          fs.copyFileSync(readmePath, path.join(stageDir, "README.md"));
          stagedFiles.push("README.md");
        }
      }

      const zipName = entry.zipAsset || `${entry.id}-${entry.version}.zip`;
      const zipPath = path.join(absOutputDir, zipName);
      compressFn(stageDir, zipPath);
      results.push({ id: entry.id, zipPath, stageDir, files: stagedFiles });
    }
    return results;
  }

  // Monolith flavors: all-in-one / lite / beta
  const plan = buildFlavorBundlePlan(registry, normalizedFlavor);
  const stageDir = path.join(stagingRoot, plan.flavor);
  fs.mkdirSync(stageDir, { recursive: true });
  const stagedFiles = [];
  const copiedDlls = new Set();

  for (const pkgId of plan.includedPackages) {
    const pkg = byId.get(pkgId);
    if (!pkg) continue;
    for (const dllName of resolvePackageDllNames(pkg)) {
      if (copiedDlls.has(dllName)) continue;
      const src = findDllPath(dllName, pkg, buildBinDir, configuration);
      if (src) {
        fs.copyFileSync(src, path.join(stageDir, dllName));
        stagedFiles.push(dllName);
        copiedDlls.add(dllName);
      }
    }
    copyPackageAssets(pkg, stageDir, stagedFiles);
  }

  if (plan.manifestPath) {
    const absManifest = path.resolve(
      repoRoot,
      plan.manifestPath.replace(/\\/g, path.sep),
    );
    if (fs.existsSync(absManifest)) {
      const destManifest = path.join(stageDir, "manifest.json");
      if (normalizedFlavor === "all-in-one" || normalizedFlavor === "lite") {
        const manifestData = JSON.parse(fs.readFileSync(absManifest, "utf8"));
        const rawDeps = Array.isArray(manifestData.dependencies)
          ? manifestData.dependencies
          : [];
        const externalDeps = rawDeps.filter(
          (dep) => !String(dep).trim().startsWith("zolantris-"),
        );
        if (externalDeps.length === 0) {
          const fallbackManifests = [
            path.resolve(repoRoot, "src/ValheimVehiclesFull/ThunderstoreBeta/manifest.json"),
            path.resolve(repoRoot, "src/VehicleCore/Thunderstore/manifest.json"),
          ];
          const discovered = [];
          for (const fbPath of fallbackManifests) {
            if (!fs.existsSync(fbPath)) continue;
            try {
              const fbData = JSON.parse(fs.readFileSync(fbPath, "utf8"));
              if (!Array.isArray(fbData.dependencies)) continue;
              for (const dep of fbData.dependencies) {
                const depStr = String(dep).trim();
                if (!depStr || depStr.startsWith("zolantris-")) continue;
                if (!discovered.includes(depStr)) discovered.push(depStr);
              }
              if (discovered.length > 0) break;
            } catch {
              // ignore malformed fallback manifest
            }
          }
          manifestData.dependencies =
            discovered.length > 0 ? discovered : [...plan.externalDependencies];
        } else {
          manifestData.dependencies = externalDeps;
        }
        fs.writeFileSync(
          destManifest,
          `${JSON.stringify(manifestData, null, 2)}\n`,
          "utf8",
        );
      } else {
        fs.copyFileSync(absManifest, destManifest);
      }
      stagedFiles.push("manifest.json");
      const iconCandidates = [
        path.join(path.dirname(absManifest), "icon.png"),
        path.resolve(repoRoot, "src/ValheimVehiclesFull/Thunderstore/icon.png"),
      ];
      for (const iconPath of iconCandidates) {
        if (fs.existsSync(iconPath)) {
          fs.copyFileSync(iconPath, path.join(stageDir, "icon.png"));
          stagedFiles.push("icon.png");
          break;
        }
      }
    }
  }

  const readmeCandidates = [
    path.resolve(repoRoot, "src/ValheimVehiclesFull/README.md"),
    path.resolve(repoRoot, "src/ValheimRAFT/README.md"),
  ];
  for (const readmePath of readmeCandidates) {
    if (fs.existsSync(readmePath)) {
      fs.copyFileSync(readmePath, path.join(stageDir, "README.md"));
      stagedFiles.push("README.md");
      break;
    }
  }

  const zipPath = path.join(absOutputDir, plan.archiveName);
  compressFn(stageDir, zipPath);
  results.push({ id: plan.flavor, zipPath, stageDir, files: stagedFiles });
  return results;
}

export function parseArgs(argv) {
  const opts = {
    all: false,
    changedOnly: true,
    bump: "patch",
    dryRun: false,
    apply: false,
    pack: false,
    flavor: "modular",
    includePlanned: false,
    baseRef: "origin/main",
    outputPath: "",
    outputDir: "build/release-suite",
    configuration: "Release",
    registryPath: "",
  };

  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    if (arg === "--all" || arg === "-All") {
      opts.all = true;
      opts.changedOnly = false;
    } else if (arg === "--changed-only" || arg === "-ChangedOnly") {
      opts.changedOnly = true;
      opts.all = false;
    } else if (arg === "--dry-run" || arg === "-DryRun") {
      opts.dryRun = true;
    } else if (arg === "--apply" || arg === "-Apply") {
      opts.apply = true;
    } else if (arg === "--pack" || arg === "-Pack") {
      opts.pack = true;
    } else if (arg === "--beta" || arg === "-Beta") {
      opts.flavor = "beta";
    } else if ((arg === "--flavor" || arg === "-Flavor") && i + 1 < argv.length) {
      opts.flavor = String(argv[++i]).toLowerCase();
    } else if (arg === "--include-planned" || arg === "-IncludePlanned") {
      opts.includePlanned = true;
    } else if ((arg === "--bump" || arg === "-Bump") && i + 1 < argv.length) {
      opts.bump = String(argv[++i]).toLowerCase();
    } else if (
      (arg === "--base-ref" || arg === "-BaseRef") &&
      i + 1 < argv.length
    ) {
      opts.baseRef = String(argv[++i]);
    } else if (
      (arg === "--output" || arg === "-Output") &&
      i + 1 < argv.length
    ) {
      opts.outputPath = String(argv[++i]);
    } else if (
      (arg === "--output-dir" || arg === "-OutputDir") &&
      i + 1 < argv.length
    ) {
      opts.outputDir = String(argv[++i]);
    } else if (
      (arg === "--configuration" || arg === "-Configuration") &&
      i + 1 < argv.length
    ) {
      opts.configuration = String(argv[++i]);
    } else if (
      (arg === "--registry" || arg === "-Registry") &&
      i + 1 < argv.length
    ) {
      opts.registryPath = String(argv[++i]);
    }
  }

  return opts;
}

const isMainModule =
  process.argv[1] &&
  path.resolve(process.argv[1]) === path.resolve(__filename);

if (isMainModule) {
  const opts = parseArgs(process.argv.slice(2));
  const repoRoot = path.resolve(__dirname, "..");
  const registryPath = opts.registryPath
    ? path.resolve(opts.registryPath)
    : path.join(repoRoot, "build", "packages.json");

  const validation = validateRegistryFile(registryPath, {
    repoRoot,
    checkFiles: true,
  });
  if (!validation.valid) {
    console.error("Package validation failed:");
    for (const err of validation.errors) {
      console.error(`  - ${err}`);
    }
    process.exit(1);
  }

  const registry = JSON.parse(fs.readFileSync(registryPath, "utf8"));
  const changedFiles = opts.all
    ? []
    : getGitChangedFiles(repoRoot, opts.baseRef);
  const selectedIds = selectPackagesForRelease(registry, {
    all: opts.all,
    includePlanned: opts.includePlanned,
    changedFiles,
    bump: opts.bump,
  });

  const manifest = buildReleaseManifest(
    registry,
    validation.publishTiers,
    selectedIds,
    { bump: opts.bump, repoRoot },
  );

  console.log(
    `Suite release plan (${opts.dryRun ? "DRY RUN" : "MANIFEST"}): ${manifest.releaseTag}`,
  );
  console.log(`  Packages selected: ${manifest.packages.length}`);
  for (const entry of manifest.packages) {
    console.log(
      `  [Tier ${entry.dagTierIndex} | #${entry.publishOrder}] ${entry.id}: ${entry.previousVersion} -> ${entry.version} (${entry.zipAsset})`,
    );
  }

  if (opts.flavor !== "modular") {
    const bundlePlan = buildFlavorBundlePlan(registry, opts.flavor);
    console.log(`Flavor bundle plan (${bundlePlan.flavor}): ${bundlePlan.archiveName}`);
    console.log(`  Included packages (${bundlePlan.includedPackages.length}): ${bundlePlan.includedPackages.join(", ")}`);
  }

  if (!opts.dryRun && opts.apply) {
    const updated = applyReleaseManifest(registry, manifest, repoRoot);
    console.log(`Updated ${updated.length} file(s) from release manifest.`);
  }

  if (!opts.dryRun && opts.pack) {
    const packed = stageAndPackArchives(registry, manifest, {
      repoRoot,
      flavor: opts.flavor,
      outputDir: path.resolve(repoRoot, opts.outputDir),
      configuration: opts.configuration,
    });
    console.log(`Packed ${packed.length} archive(s) into ${path.resolve(repoRoot, opts.outputDir)}:`);
    for (const item of packed) {
      console.log(`  - ${item.zipPath} (${item.files.length} item(s))`);
    }
  }

  if (!opts.dryRun && opts.outputPath) {
    const absOut = path.resolve(opts.outputPath);
    fs.mkdirSync(path.dirname(absOut), { recursive: true });
    fs.writeFileSync(absOut, `${JSON.stringify(manifest, null, 2)}\n`, "utf8");
    console.log(`Wrote release manifest to ${absOut}`);
  }
}
