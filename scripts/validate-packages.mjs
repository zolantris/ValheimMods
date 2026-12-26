import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const VALID_TIERS = new Set(["lib", "standalone", "core", "addon", "meta"]);

const ALLOWED_DEPENDENCY_TIERS = {
  lib: new Set(["lib"]),
  standalone: new Set(["lib"]),
  core: new Set(["lib"]),
  addon: new Set(["lib", "standalone", "core"]),
  meta: new Set(["lib", "standalone", "core", "addon"]),
};

const RAFT_PACKAGE_ID = "zolantris-ValheimRAFT";

// Explicit non-cyclic addon-to-addon dependencies allowed by design
// (ValheimRAFT includes VehicleTools for classic ropes, ladders, and dock anchors).
const ALLOWED_ADDON_DEPENDENCIES = {
  [RAFT_PACKAGE_ID]: new Set(["zolantris-VehicleTools"]),
};

const SEMVER_RE = /^(\d+)\.(\d+)\.(\d+)$/;

/**
 * Extracts package id ("Author-Name") from a Thunderstore dependency string ("Author-Name-1.2.3").
 * @param {string} depString
 * @returns {string}
 */
export function parseThunderstoreDependencyId(depString) {
  const trimmed = String(depString ?? "").trim();
  const lastDash = trimmed.lastIndexOf("-");
  return lastDash > 0 ? trimmed.slice(0, lastDash) : trimmed;
}

/**
 * Extracts version ("1.2.3") from a Thunderstore dependency string ("Author-Name-1.2.3").
 * @param {string} depString
 * @returns {string | null}
 */
export function parseThunderstoreDependencyVersion(depString) {
  const trimmed = String(depString ?? "").trim();
  const lastDash = trimmed.lastIndexOf("-");
  if (lastDash <= 0 || lastDash === trimmed.length - 1) return null;
  const ver = trimmed.slice(lastDash + 1);
  return SEMVER_RE.test(ver) ? ver : null;
}

/**
 * Compares two plain MAJOR.MINOR.PATCH SemVer strings.
 * Returns -1 if a < b, 0 if a === b, 1 if a > b.
 * @param {string} a
 * @param {string} b
 * @returns {number}
 */
export function compareSemVer(a, b) {
  const ma = SEMVER_RE.exec(String(a ?? "").trim());
  const mb = SEMVER_RE.exec(String(b ?? "").trim());
  if (!ma || !mb) {
    throw new Error(`Invalid SemVer comparison: '${a}' vs '${b}'.`);
  }
  for (let i = 1; i <= 3; i++) {
    const da = Number(ma[i]);
    const db = Number(mb[i]);
    if (da < db) return -1;
    if (da > db) return 1;
  }
  return 0;
}

/**
 * Validates Section 0.8 dependency invariants on a declarative package registry,
 * optionally checking real .csproj ProjectReferences and Thunderstore manifest.json files.
 * @param {object} registry
 * @param {{ repoRoot?: string, checkFiles?: boolean }} [options]
 */
export function validatePackageGraph(registry, options = {}) {
  const errors = [];
  const byId = new Map();

  if (
    !registry ||
    !Array.isArray(registry.packages) ||
    registry.packages.length === 0
  ) {
    return {
      valid: false,
      errors: ["Registry must contain at least one package."],
      publishTiers: [],
    };
  }

  for (const pkg of registry.packages) {
    if (!pkg.id || String(pkg.id).trim().length === 0) {
      errors.push("Encountered package entry with empty id.");
      continue;
    }
    if (byId.has(pkg.id)) {
      errors.push(`Duplicate package id '${pkg.id}'.`);
      continue;
    }
    if (!VALID_TIERS.has(pkg.tier)) {
      errors.push(
        `Package '${pkg.id}' has invalid tier '${String(pkg.tier)}'.`,
      );
    }
    byId.set(pkg.id, pkg);
  }

  const checkDependencyEdge = (pkg, target, sourceLabel) => {
    if (pkg.tier === "addon" && target.id === RAFT_PACKAGE_ID) {
      errors.push(
        `Invariant violation (Rule 1, ${sourceLabel}): Add-on '${pkg.id}' must not depend on '${RAFT_PACKAGE_ID}'.`,
      );
      return;
    }

    if (target.tier === "meta") {
      errors.push(
        `Invariant violation (Rule 1, ${sourceLabel}): Package '${pkg.id}' must not depend on metapackage '${target.id}'.`,
      );
      return;
    }

    const allowedAddonTargets = ALLOWED_ADDON_DEPENDENCIES[pkg.id];
    if (
      pkg.tier === "addon" &&
      target.tier === "addon" &&
      allowedAddonTargets?.has(target.id)
    ) {
      return;
    }

    const allowedTargets = ALLOWED_DEPENDENCY_TIERS[pkg.tier];
    if (allowedTargets && !allowedTargets.has(target.tier)) {
      errors.push(
        `Invariant violation (Rule 2/3, ${sourceLabel}): ${pkg.tier} '${pkg.id}' cannot have hard dependency on ${target.tier} '${target.id}'.`,
      );
    }
  };

  for (const pkg of registry.packages) {
    // Rule 3: Metapackage must not contain code or a csproj.
    if (pkg.tier === "meta") {
      if (pkg.hasCode) {
        errors.push(`Metapackage '${pkg.id}' must have hasCode=false.`);
      }
      if (pkg.csproj) {
        errors.push(
          `Metapackage '${pkg.id}' must not declare a csproj ('${pkg.csproj}').`,
        );
      }
    }

    for (const depId of pkg.dependsOn ?? []) {
      if (depId === pkg.id) {
        errors.push(`Package '${pkg.id}' cannot depend on itself.`);
        continue;
      }

      const target = byId.get(depId);
      if (!target) {
        errors.push(
          `Package '${pkg.id}' declares unknown dependency '${depId}'.`,
        );
        continue;
      }

      checkDependencyEdge(pkg, target, "packages.json");
    }

    for (const softId of pkg.softDependsOn ?? []) {
      if (softId === pkg.id) {
        errors.push(`Package '${pkg.id}' cannot soft-depend on itself.`);
        continue;
      }
      const target = byId.get(softId);
      if (!target) {
        errors.push(
          `Package '${pkg.id}' declares unknown soft dependency '${softId}'.`,
        );
        continue;
      }
      if (target.tier === "meta") {
        errors.push(
          `Package '${pkg.id}' must not soft-depend on metapackage '${target.id}'.`,
        );
      }
    }
  }

  // Optional live file checks against real .csproj ProjectReferences and manifest.json files
  if (options.checkFiles && options.repoRoot) {
    const repoRoot = path.resolve(options.repoRoot);
    const csprojToPackage = new Map();
    const manifestById = new Map();
    for (const pkg of registry.packages) {
      if (pkg.csproj) {
        const abs = path
          .resolve(repoRoot, pkg.csproj.replace(/\\/g, path.sep))
          .toLowerCase();
        csprojToPackage.set(abs, pkg);
      }
      if (pkg.manifestPath) {
        const absManifest = path.resolve(
          repoRoot,
          pkg.manifestPath.replace(/\\/g, path.sep),
        );
        if (fs.existsSync(absManifest)) {
          try {
            const manifest = JSON.parse(fs.readFileSync(absManifest, "utf8"));
            manifestById.set(pkg.id, { absManifest, manifest });
          } catch (err) {
            errors.push(
              `Package '${pkg.id}' has invalid JSON manifest '${pkg.manifestPath}': ${err instanceof Error ? err.message : String(err)}`,
            );
          }
        }
      }
    }

    for (const pkg of registry.packages) {
      if (pkg.csproj) {
        const absCsproj = path.resolve(
          repoRoot,
          pkg.csproj.replace(/\\/g, path.sep),
        );
        if (fs.existsSync(absCsproj)) {
          const content = fs.readFileSync(absCsproj, "utf8");
          const dir = path.dirname(absCsproj);
          const refRe = /<ProjectReference\s+Include="([^"]+)"/gi;
          for (const match of content.matchAll(refRe)) {
            const refAbs = path
              .resolve(dir, match[1].replace(/\\/g, path.sep))
              .toLowerCase();
            const target = csprojToPackage.get(refAbs);
            if (target && target.id !== pkg.id) {
              checkDependencyEdge(pkg, target, path.basename(absCsproj));
            }
          }
        }
      }

      const isActiveStandalone = pkg.status === "active" && !pkg.bundledIn;
      const loaded = manifestById.get(pkg.id);

      if (isActiveStandalone) {
        if (!pkg.manifestPath) {
          errors.push(
            `Active non-bundled package '${pkg.id}' must declare a manifestPath.`,
          );
        } else if (!loaded) {
          const absManifest = path.resolve(
            repoRoot,
            pkg.manifestPath.replace(/\\/g, path.sep),
          );
          if (!fs.existsSync(absManifest)) {
            errors.push(
              `Active non-bundled package '${pkg.id}' manifest not found at '${pkg.manifestPath}'.`,
            );
          }
        } else {
          const ver = String(loaded.manifest.version_number ?? "").trim();
          if (!SEMVER_RE.test(ver)) {
            errors.push(
              `Package '${pkg.id}' has invalid SemVer version_number '${String(loaded.manifest.version_number)}' in '${pkg.manifestPath}'.`,
            );
          }
          const iconPath = path.join(path.dirname(loaded.absManifest), "icon.png");
          if (!fs.existsSync(iconPath)) {
            errors.push(
              `Active non-bundled package '${pkg.id}' is missing sibling icon.png next to '${pkg.manifestPath}'.`,
            );
          }
        }

        if (!pkg.folder) {
          errors.push(
            `Active non-bundled package '${pkg.id}' must declare a folder containing README.md.`,
          );
        } else {
          const readmePath = path.resolve(
            repoRoot,
            pkg.folder.replace(/\\/g, path.sep),
            "README.md",
          );
          if (!fs.existsSync(readmePath)) {
            errors.push(
              `Active non-bundled package '${pkg.id}' is missing README.md in '${pkg.folder}'.`,
            );
          }
        }

        if (!pkg.hexiumConfigPath) {
          errors.push(
            `Active non-bundled package '${pkg.id}' must declare a hexiumConfigPath.`,
          );
        } else {
          const absHexium = path.resolve(
            repoRoot,
            pkg.hexiumConfigPath.replace(/\\/g, path.sep),
          );
          if (!fs.existsSync(absHexium)) {
            errors.push(
              `Active non-bundled package '${pkg.id}' hexiumConfigPath not found at '${pkg.hexiumConfigPath}'.`,
            );
          } else {
            try {
              const hx = JSON.parse(fs.readFileSync(absHexium, "utf8"));
              const author = String(hx?.authorName ?? hx?.namespace ?? "").trim();
              if (!author) {
                errors.push(
                  `Package '${pkg.id}' hexium.json '${pkg.hexiumConfigPath}' must specify a non-empty authorName (or namespace).`,
                );
              }
              const cc = hx?.communityCategories;
              if (!cc || typeof cc !== "object" || Array.isArray(cc)) {
                errors.push(
                  `Package '${pkg.id}' hexium.json '${pkg.hexiumConfigPath}' must specify communityCategories as an object.`,
                );
              } else {
                const entries = Object.entries(cc).filter(
                  ([k]) => String(k).trim().length > 0,
                );
                if (entries.length === 0) {
                  errors.push(
                    `Package '${pkg.id}' hexium.json '${pkg.hexiumConfigPath}' must specify at least one community in communityCategories.`,
                  );
                } else {
                  for (const [community, cats] of entries) {
                    if (
                      !Array.isArray(cats) ||
                      cats.length === 0 ||
                      cats.some((c) => typeof c !== "string" || c.trim().length === 0)
                    ) {
                      errors.push(
                        `Package '${pkg.id}' hexium.json '${pkg.hexiumConfigPath}' community '${community}' must have a non-empty array of category strings.`,
                      );
                    }
                  }
                }
              }
              if (
                hx?.hasNsfwContent !== undefined &&
                typeof hx.hasNsfwContent !== "boolean"
              ) {
                errors.push(
                  `Package '${pkg.id}' hexium.json '${pkg.hexiumConfigPath}' field hasNsfwContent must be a boolean.`,
                );
              }
            } catch (err) {
              errors.push(
                `Package '${pkg.id}' has invalid JSON hexium.json '${pkg.hexiumConfigPath}': ${err instanceof Error ? err.message : String(err)}`,
              );
            }
          }
        }
      }

      if (loaded) {
        const deps = Array.isArray(loaded.manifest.dependencies)
          ? loaded.manifest.dependencies
          : [];
        for (const depStr of deps) {
          const depId = parseThunderstoreDependencyId(depStr);
          const target = byId.get(depId);
          if (target && target.id !== pkg.id) {
            checkDependencyEdge(pkg, target, "manifest.json");
          }
          if (depId.startsWith("zolantris-")) {
            const depVer = parseThunderstoreDependencyVersion(depStr);
            const targetManifest = manifestById.get(depId);
            const targetVer = targetManifest
              ? String(targetManifest.manifest.version_number ?? "").trim()
              : "";
            if (depVer && SEMVER_RE.test(targetVer)) {
              if (compareSemVer(depVer, targetVer) > 0) {
                errors.push(
                  `Version regression in '${pkg.id}' manifest.json: dependency '${depStr}' exceeds '${depId}' version '${targetVer}'.`,
                );
              }
            }
          }
        }
      }
    }
  }

  const { tiers, cycleNodes } = computePublishTiers(registry.packages);
  if (cycleNodes.length > 0) {
    errors.push(
      `Dependency cycle detected involving: ${cycleNodes.sort().join(", ")}.`,
    );
  }

  return {
    valid: errors.length === 0,
    errors,
    publishTiers: errors.length === 0 ? tiers : [],
  };
}

/**
 * Computes deterministic bottom-up publish tiers via Kahn's algorithm.
 */
export function computePublishTiers(packages) {
  const inDegree = new Map();
  const dependents = new Map();
  const knownIds = new Set(packages.map((p) => p.id));

  for (const pkg of packages) {
    inDegree.set(pkg.id, 0);
    dependents.set(pkg.id, []);
  }

  for (const pkg of packages) {
    for (const depId of pkg.dependsOn ?? []) {
      if (!knownIds.has(depId) || depId === pkg.id) continue;
      inDegree.set(pkg.id, (inDegree.get(pkg.id) ?? 0) + 1);
      dependents.get(depId)?.push(pkg.id);
    }
  }

  const tiers = [];
  let ready = Array.from(inDegree.entries())
    .filter(([, deg]) => deg === 0)
    .map(([id]) => id)
    .sort();

  let visited = 0;
  while (ready.length > 0) {
    tiers.push(ready);
    visited += ready.length;
    const nextReady = [];

    for (const id of ready) {
      for (const child of dependents.get(id) ?? []) {
        const nextDeg = (inDegree.get(child) ?? 0) - 1;
        inDegree.set(child, nextDeg);
        if (nextDeg === 0) {
          nextReady.push(child);
        }
      }
    }

    ready = nextReady.sort();
  }

  const cycleNodes =
    visited < knownIds.size
      ? Array.from(inDegree.entries())
          .filter(([, deg]) => deg > 0)
          .map(([id]) => id)
      : [];

  return { tiers, cycleNodes };
}

export function validateRegistryFile(registryPath, options = {}) {
  const absPath = path.resolve(registryPath);
  const raw = fs.readFileSync(absPath, "utf8");
  const parsed = JSON.parse(raw);
  const repoRoot = options.repoRoot ?? path.resolve(path.dirname(absPath), "..");
  return validatePackageGraph(parsed, {
    repoRoot,
    checkFiles: options.checkFiles ?? true,
  });
}

const isMainModule =
  process.argv[1] &&
  path.resolve(process.argv[1]) ===
    path.resolve(fileURLToPath(import.meta.url));

if (isMainModule) {
  const defaultPath = path.resolve(
    path.dirname(fileURLToPath(import.meta.url)),
    "..",
    "build",
    "packages.json",
  );
  const targetPath = process.argv[2]
    ? path.resolve(process.argv[2])
    : defaultPath;
  const result = validateRegistryFile(targetPath);

  if (!result.valid) {
    console.error(`Package validation failed for ${targetPath}:`);
    for (const err of result.errors) {
      console.error(`  - ${err}`);
    }
    process.exit(1);
  }

  console.log(
    `Package graph valid (${result.publishTiers.length} publish tiers):`,
  );
  result.publishTiers.forEach((tier, idx) => {
    console.log(`  Tier ${idx}: ${tier.join(", ")}`);
  });
}
