#!/usr/bin/env node
/**
 * Release-time Public API / ABI snapshot exporter & diff checker (Section 0.4.4).
 *
 * Keeps zero PublicAPI.*.txt snapshot files in git history. Instead:
 *   1. On each release, export `*.api.txt` snapshots for `Zolantris.ModUtils`,
 *      `ConvexHullLib`, and `VehicleCore` into the release asset directory.
 *   2. Before publishing a patch/minor release, compare the new snapshots against
 *      the previous GitHub Release's snapshots (or a local baseline directory)
 *      and fail if any shipped public symbol was removed or changed signature.
 *
 * Zero external dependencies (Node built-ins only).
 */

import { execFileSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);

export const DEFAULT_TRACKED_ASSEMBLIES = [
  "Zolantris.ModUtils",
  "ConvexHullLib",
  "VehicleCore",
];

/**
 * Parses snapshot text into a deduplicated Set of non-empty, non-comment lines.
 * @param {string} text
 * @returns {Set<string>}
 */
export function parseSnapshotText(text) {
  const result = new Set();
  for (const rawLine of String(text ?? "").split(/\r?\n/)) {
    const line = rawLine.trim();
    if (!line || line.startsWith("#")) continue;
    result.add(line);
  }
  return result;
}

/**
 * Diffs a baseline (previous release) snapshot against a current snapshot.
 * Breaking = symbols present in baseline but missing/changed in current.
 * Added = purely additive symbols present in current but not in baseline.
 */
export function diffPublicApiSnapshots(baselineText, currentText) {
  const baseline = parseSnapshotText(baselineText);
  const current = parseSnapshotText(currentText);

  const breaking = [];
  for (const sig of baseline) {
    if (!current.has(sig)) breaking.push(sig);
  }
  breaking.sort();

  const added = [];
  for (const sig of current) {
    if (!baseline.has(sig)) added.push(sig);
  }
  added.sort();

  return {
    ok: breaking.length === 0,
    breaking,
    added,
  };
}

/**
 * Compares `<AssemblyName>.api.txt` files across two directories.
 */
export function compareSnapshotDirectories(
  baselineDir,
  currentDir,
  assemblyNames = DEFAULT_TRACKED_ASSEMBLIES,
) {
  const results = [];
  let allOk = true;

  for (const name of assemblyNames) {
    const baselinePath = path.join(baselineDir, `${name}.api.txt`);
    const currentPath = path.join(currentDir, `${name}.api.txt`);

    if (!fs.existsSync(baselinePath)) {
      results.push({
        assembly: name,
        skipped: true,
        reason: `No baseline snapshot found at '${baselinePath}'.`,
        ok: true,
        breaking: [],
        added: [],
      });
      continue;
    }

    if (!fs.existsSync(currentPath)) {
      allOk = false;
      results.push({
        assembly: name,
        skipped: false,
        ok: false,
        breaking: [`Missing current snapshot '${currentPath}' for '${name}'.`],
        added: [],
      });
      continue;
    }

    const diff = diffPublicApiSnapshots(
      fs.readFileSync(baselinePath, "utf8"),
      fs.readFileSync(currentPath, "utf8"),
    );
    if (!diff.ok) allOk = false;
    results.push({
      assembly: name,
      skipped: false,
      ...diff,
    });
  }

  return { ok: allOk, results };
}

export function exportSnapshotsWithDotnet(exportDir, options = {}) {
  const {
    repoRoot = path.resolve(__dirname, ".."),
    configuration = "Release",
    noBuild = false,
  } = options;

  const absExportDir = path.resolve(exportDir);
  fs.mkdirSync(absExportDir, { recursive: true });
  const testProj = path.join(
    repoRoot,
    "tests",
    "ValheimVehicles.Tests",
    "ValheimVehicles.Tests.csproj",
  );
  const args = [
    "test",
    testProj,
    "-c",
    configuration,
    "--filter",
    "FullyQualifiedName~ReleasePublicApiSnapshot_ExportsOrComparesAgainstPreviousRelease_WhenConfigured",
    "--verbosity",
    "minimal",
  ];
  if (noBuild) args.push("--no-build");

  execFileSync("dotnet", args, {
    cwd: repoRoot,
    stdio: "inherit",
    env: {
      ...process.env,
      EXPORT_PUBLIC_API_SNAPSHOT_DIR: absExportDir,
    },
  });

  return absExportDir;
}

export function parseArgs(argv) {
  const opts = {
    baselineDir: "",
    currentDir: "",
    exportDir: "",
    fromGithubRelease: "",
    configuration: "Release",
    noBuild: false,
    allowBreaking: false,
  };
  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    if (arg === "--baseline-dir" && i + 1 < argv.length) opts.baselineDir = argv[++i];
    else if (arg === "--current-dir" && i + 1 < argv.length) opts.currentDir = argv[++i];
    else if (arg === "--export-dir" && i + 1 < argv.length) opts.exportDir = argv[++i];
    else if (arg === "--from-github-release" && i + 1 < argv.length) opts.fromGithubRelease = argv[++i];
    else if (arg === "--configuration" && i + 1 < argv.length) opts.configuration = argv[++i];
    else if (arg === "--no-build") opts.noBuild = true;
    else if (arg === "--allow-breaking") opts.allowBreaking = true;
  }
  return opts;
}

const isMainModule =
  process.argv[1] && path.resolve(process.argv[1]) === path.resolve(__filename);

if (isMainModule) {
  const opts = parseArgs(process.argv.slice(2));
  const tempDirs = [];

  try {
    let currentDir = opts.currentDir;
    if (opts.exportDir) {
      currentDir = exportSnapshotsWithDotnet(opts.exportDir, {
        configuration: opts.configuration,
        noBuild: opts.noBuild,
      });
      console.log(`Exported public API snapshots to: ${currentDir}`);
    }

    let baselineDir = opts.baselineDir;
    if (!baselineDir && opts.fromGithubRelease) {
      baselineDir = fs.mkdtempSync(path.join(os.tmpdir(), "vv-api-baseline-"));
      tempDirs.push(baselineDir);
      execFileSync(
        "gh",
        [
          "release",
          "download",
          opts.fromGithubRelease,
          "--pattern",
          "*.api.txt",
          "--dir",
          baselineDir,
          "--clobber",
        ],
        { stdio: "inherit" },
      );
    }

    if (baselineDir) {
      if (!currentDir) {
        currentDir = fs.mkdtempSync(path.join(os.tmpdir(), "vv-api-current-"));
        tempDirs.push(currentDir);
        exportSnapshotsWithDotnet(currentDir, {
          configuration: opts.configuration,
          noBuild: opts.noBuild,
        });
      }

      const comparison = compareSnapshotDirectories(baselineDir, currentDir);
      for (const r of comparison.results) {
        if (r.skipped) {
          console.log(`[SKIP] ${r.assembly}: ${r.reason}`);
        } else if (r.ok) {
          console.log(`[PASS] ${r.assembly}: 0 breaking, +${r.added.length} additive`);
        } else {
          console.error(`[FAIL] ${r.assembly}: ${r.breaking.length} breaking removal(s)/signature change(s):`);
          for (const sig of r.breaking.slice(0, 25)) {
            console.error(`  - ${sig}`);
          }
        }
      }

      if (!comparison.ok && !opts.allowBreaking) {
        console.error(
          "Public API ABI check failed. Restore backwards compatibility or pass --allow-breaking for a MAJOR bump.",
        );
        process.exit(1);
      }
    } else if (!opts.exportDir) {
      console.error(
        "Usage: check-public-api.mjs [--export-dir <dir>] [--baseline-dir <dir> | --from-github-release <tag>] [--current-dir <dir>] [--allow-breaking]",
      );
      process.exit(1);
    }
  } finally {
    for (const dir of tempDirs) {
      fs.rmSync(dir, { recursive: true, force: true });
    }
  }
}
