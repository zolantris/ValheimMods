#!/usr/bin/env node
/**
 * Thunderstore DAG batching upload checker & publisher (Section 0.4.5).
 *
 * Consumes a `release-manifest.json` produced by `scripts/release-suite.mjs`,
 * runs a pre-flight gate before uploading package #1, publishes strictly
 * bottom-up by `dagTierIndex`, verifies each upstream tier is live via
 * Thunderstore's experimental package endpoint before advancing, halts on
 * rejection/timeout, and persists chain state for idempotent resume.
 */

import { execFile } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { promisify } from "node:util";

const execFileAsync = promisify(execFile);
const __filename = fileURLToPath(import.meta.url);

export function createTcliUploader({
  assetsDir = "",
  token = "",
  tcliPath = "tcli",
  execFileImpl = execFileAsync,
} = {}) {
  return async (pkg) => {
    const resolvedToken = String(token ?? "").trim();
    if (!resolvedToken) {
      throw new Error(
        "Missing Thunderstore API token (set TS_TOKEN or pass --token).",
      );
    }
    const zipPath = assetsDir
      ? path.resolve(assetsDir, pkg.zipAsset)
      : String(pkg.zipAsset ?? "");
    await execFileImpl(tcliPath, [
      "publish",
      "--file",
      zipPath,
      "--token",
      resolvedToken,
    ]);
  };
}

export function splitPackageId(packageId) {
  const trimmed = String(packageId ?? "").trim();
  const dash = trimmed.indexOf("-");
  if (dash <= 0 || dash === trimmed.length - 1) {
    throw new Error(
      `Invalid Thunderstore package id '${packageId}'. Expected 'namespace-name'.`,
    );
  }
  return {
    namespace: trimmed.slice(0, dash),
    name: trimmed.slice(dash + 1),
  };
}

export function groupPackagesByTier(packages) {
  const byTier = new Map();
  for (const pkg of packages) {
    const tier = Number(pkg.dagTierIndex ?? 0);
    if (!byTier.has(tier)) {
      byTier.set(tier, []);
    }
    byTier.get(tier).push(pkg);
  }
  return Array.from(byTier.entries())
    .sort(([a], [b]) => a - b)
    .map(([tierIndex, entries]) => ({
      tierIndex,
      entries: [...entries].sort(
        (a, b) => Number(a.publishOrder ?? 0) - Number(b.publishOrder ?? 0),
      ),
    }));
}

export async function isVersionLive(
  pkg,
  {
    repository = "https://thunderstore.io",
    fetchImpl = fetch,
  } = {},
) {
  const { namespace, name } = splitPackageId(pkg.id);
  const url = `${repository.replace(/\/+$/, "")}/api/experimental/package/${namespace}/${name}/${pkg.version}/`;
  const resp = await fetchImpl(url, { method: "GET" });
  return resp.status === 200;
}

export async function runPreFlightGate(
  manifest,
  {
    assetsDir = "",
    repository = "https://thunderstore.io",
    fetchImpl = fetch,
    checkZipExists = true,
    token = "",
    requireToken = false,
  } = {},
) {
  const errors = [];
  const alreadyLive = new Set();

  if (requireToken && !String(token ?? "").trim()) {
    errors.push(
      "Missing Thunderstore API token (set TS_TOKEN or pass --token).",
    );
  }

  for (const pkg of manifest.packages ?? []) {
    try {
      splitPackageId(pkg.id);
    } catch (err) {
      errors.push(err instanceof Error ? err.message : String(err));
      continue;
    }

    if (!/^\d+\.\d+\.\d+$/.test(String(pkg.version ?? ""))) {
      errors.push(
        `Package '${pkg.id}' has non-Thunderstore version '${String(pkg.version)}'.`,
      );
      continue;
    }

    if (checkZipExists && assetsDir) {
      const zipPath = path.join(assetsDir, pkg.zipAsset);
      if (!fs.existsSync(zipPath)) {
        errors.push(`Missing release archive '${zipPath}' for '${pkg.id}'.`);
        continue;
      }
    }

    try {
      if (await isVersionLive(pkg, { repository, fetchImpl })) {
        alreadyLive.add(pkg.id);
      }
    } catch (err) {
      errors.push(
        `Pre-flight Thunderstore check failed for '${pkg.id}@${pkg.version}': ${err instanceof Error ? err.message : String(err)}`,
      );
    }
  }

  return {
    ok: errors.length === 0,
    errors,
    alreadyLive,
  };
}

export async function publishSuiteManifest(manifest, options = {}) {
  const {
    assetsDir = "",
    repository = "https://thunderstore.io",
    fetchImpl = fetch,
    uploadPackage,
    token = process.env.TS_TOKEN ?? "",
    tcliPath = "tcli",
    execFileImpl = execFileAsync,
    requireToken,
    sleepMs = async () => {},
    pollAttempts = 12,
    pollDelayMs = 5000,
    maxUploadRetries = 3,
    dryRun = false,
    checkZipExists = true,
    stateOutputPath = "",
    now = () => new Date().toISOString(),
  } = options;

  const hasCustomUploader = typeof uploadPackage === "function";
  const effectiveRequireToken =
    requireToken !== undefined
      ? Boolean(requireToken)
      : !dryRun && !hasCustomUploader;
  const effectiveUploader = hasCustomUploader
    ? uploadPackage
    : createTcliUploader({
        assetsDir,
        token,
        tcliPath,
        execFileImpl,
      });

  const persistState = () => {
    if (stateOutputPath) {
      fs.mkdirSync(path.dirname(stateOutputPath), { recursive: true });
      fs.writeFileSync(
        stateOutputPath,
        `${JSON.stringify(manifest, null, 2)}\n`,
        "utf8",
      );
    }
  };

  const preflight = await runPreFlightGate(manifest, {
    assetsDir,
    repository,
    fetchImpl,
    checkZipExists,
    token,
    requireToken: effectiveRequireToken,
  });

  if (!preflight.ok) {
    return {
      ok: false,
      haltedReason: "preflight_failed",
      errors: preflight.errors,
      manifest,
    };
  }

  const tiers = groupPackagesByTier(manifest.packages ?? []);
  for (const tier of tiers) {
    const uploadedInTier = [];

    for (const pkg of tier.entries) {
      pkg.attemptCount = Number(pkg.attemptCount ?? 0);
      pkg.lastError = pkg.lastError ?? null;

      if (preflight.alreadyLive.has(pkg.id)) {
        pkg.submissionState = "skipped_already_live";
        pkg.verifiedAtUtc = pkg.verifiedAtUtc ?? now();
        persistState();
        continue;
      }

      if (dryRun) {
        pkg.submissionState = "dry_run_ready";
        persistState();
        continue;
      }

      let uploaded = false;
      let lastErr = null;
      for (let attempt = 1; attempt <= maxUploadRetries; attempt++) {
        pkg.attemptCount += 1;
        try {
          await effectiveUploader(pkg);
          uploaded = true;
          pkg.submissionState = "uploaded";
          pkg.lastError = null;
          persistState();
          break;
        } catch (err) {
          lastErr = err instanceof Error ? err.message : String(err);
          pkg.lastError = lastErr;
          if (attempt < maxUploadRetries) {
            await sleepMs(Math.min(30000, 1000 * 2 ** (attempt - 1)));
          }
        }
      }

      if (!uploaded) {
        pkg.submissionState = "rejected";
        persistState();
        return {
          ok: false,
          haltedReason: "upload_failed",
          haltedTier: tier.tierIndex,
          haltedPackage: pkg.id,
          errors: [
            `Halting batch at Tier ${tier.tierIndex}: upload failed for '${pkg.id}@${pkg.version}': ${lastErr}`,
          ],
          manifest,
        };
      }

      uploadedInTier.push(pkg);
    }

    // Per-tier live availability verification before starting dependent tiers
    if (!dryRun && uploadedInTier.length > 0) {
      for (const pkg of uploadedInTier) {
        let live = false;
        for (let attempt = 1; attempt <= pollAttempts; attempt++) {
          if (await isVersionLive(pkg, { repository, fetchImpl })) {
            live = true;
            break;
          }
          if (attempt < pollAttempts) {
            await sleepMs(pollDelayMs);
          }
        }

        if (!live) {
          pkg.submissionState = "rejected";
          pkg.lastError = `Timed out waiting for '${pkg.id}@${pkg.version}' to become live on Thunderstore.`;
          persistState();
          return {
            ok: false,
            haltedReason: "verification_timeout",
            haltedTier: tier.tierIndex,
            haltedPackage: pkg.id,
            errors: [pkg.lastError],
            manifest,
          };
        }

        pkg.submissionState = "verified_live";
        pkg.verifiedAtUtc = now();
        persistState();
      }
    }
  }

  return {
    ok: true,
    haltedReason: null,
    errors: [],
    manifest,
  };
}

export function parseArgs(argv) {
  const opts = {
    manifestPath: "",
    assetsDir: "",
    stateOutputPath: "",
    repository: "https://thunderstore.io",
    token: "",
    dryRun: false,
  };
  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    if (arg === "--manifest" && i + 1 < argv.length) opts.manifestPath = argv[++i];
    else if (arg === "--assets-dir" && i + 1 < argv.length) opts.assetsDir = argv[++i];
    else if (arg === "--state-output" && i + 1 < argv.length) opts.stateOutputPath = argv[++i];
    else if (arg === "--repository" && i + 1 < argv.length) opts.repository = argv[++i];
    else if (arg === "--token" && i + 1 < argv.length) opts.token = argv[++i];
    else if (arg === "--dry-run") opts.dryRun = true;
  }
  return opts;
}

const isMainModule =
  process.argv[1] && path.resolve(process.argv[1]) === path.resolve(__filename);

if (isMainModule) {
  const opts = parseArgs(process.argv.slice(2));
  if (!opts.manifestPath) {
    console.error("Usage: publish-thunderstore-suite.mjs --manifest <release-manifest.json> [--assets-dir <dir>] [--token <token>] [--dry-run]");
    process.exit(1);
  }

  const token = opts.token || process.env.TS_TOKEN || "";
  const manifest = JSON.parse(fs.readFileSync(path.resolve(opts.manifestPath), "utf8"));
  const result = await publishSuiteManifest(manifest, {
    assetsDir: opts.assetsDir,
    repository: opts.repository,
    token,
    requireToken: !opts.dryRun,
    dryRun: opts.dryRun,
    stateOutputPath: opts.stateOutputPath || opts.manifestPath,
  });

  if (!result.ok) {
    console.error(`Thunderstore suite publish halted (${result.haltedReason}):`);
    for (const err of result.errors) console.error(`  - ${err}`);
    process.exit(1);
  }
  console.log(`Thunderstore suite publish completed (${manifest.packages.length} package(s)).`);
}
