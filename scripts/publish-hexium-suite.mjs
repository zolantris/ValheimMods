#!/usr/bin/env node
/**
 * Hexium.gg DAG batching upload checker & publisher (Section 0.4.7).
 *
 * Mirrors `scripts/publish-thunderstore-suite.mjs` with zero external dependencies
 * (Node built-ins only) so it runs identically in GitHub Actions `ubuntu-latest`.
 *
 * Consumes a `release-manifest.json` produced by `scripts/release-suite.mjs`,
 * runs a pre-flight gate before uploading package #1, publishes strictly
 * bottom-up by `dagTierIndex` via Hexium's multipart upload/submission API,
 * verifies each upstream tier is live before advancing, aborts incomplete
 * multipart uploads on error, halts on rejection/timeout, and persists chain
 * state for idempotent resume.
 */

import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { groupPackagesByTier, splitPackageId } from "./publish-thunderstore-suite.mjs";

const __filename = fileURLToPath(import.meta.url);
const DEFAULT_API_BASE_URL = "https://hexium.gg/api/experimental";
const DEFAULT_CATEGORIES = ["Client & Server", "Open Source"];
const REQUIRED_ARCHIVE_ROOT_FILES = ["manifest.json", "README.md", "icon.png"];

/**
 * Zero-dependency ZIP End-of-Central-Directory + Central Directory reader.
 * Returns a lowercase Set of root entry names (entries without '/').
 * @param {string} zipPath
 * @returns {Set<string>}
 */
export function listZipRootEntries(zipPath) {
  if (!zipPath || !fs.existsSync(zipPath)) {
    throw new Error(`Hexium archive not found at '${zipPath}'.`);
  }

  const buf = fs.readFileSync(zipPath);
  if (buf.length < 22) {
    throw new Error(`Hexium archive '${zipPath}' is too small to be a valid ZIP file.`);
  }

  // EOCD signature 0x06054b50, max comment length is 65535
  const minOffset = Math.max(0, buf.length - 22 - 65535);
  let eocdOffset = -1;
  for (let i = buf.length - 22; i >= minOffset; i--) {
    if (buf.readUInt32LE(i) === 0x06054b50) {
      eocdOffset = i;
      break;
    }
  }
  if (eocdOffset < 0) {
    throw new Error(`Hexium archive '${zipPath}' is missing ZIP End-of-Central-Directory record.`);
  }

  const totalEntries = buf.readUInt16LE(eocdOffset + 10);
  const centralDirOffset = buf.readUInt32LE(eocdOffset + 16);
  const rootEntries = new Set();

  let cursor = centralDirOffset;
  for (let idx = 0; idx < totalEntries; idx++) {
    if (cursor + 46 > buf.length || buf.readUInt32LE(cursor) !== 0x02014b50) {
      throw new Error(`Hexium archive '${zipPath}' has a corrupt ZIP Central Directory entry at index ${idx}.`);
    }
    const fileNameLength = buf.readUInt16LE(cursor + 28);
    const extraLength = buf.readUInt16LE(cursor + 30);
    const commentLength = buf.readUInt16LE(cursor + 32);
    const nameStart = cursor + 46;
    const nameEnd = nameStart + fileNameLength;
    if (nameEnd > buf.length) {
      throw new Error(`Hexium archive '${zipPath}' has truncated ZIP entry name at index ${idx}.`);
    }

    const rawName = buf.subarray(nameStart, nameEnd).toString("utf8");
    const normalized = rawName.replace(/\\/g, "/").replace(/^\/+/, "");
    if (normalized && !normalized.includes("/")) {
      rootEntries.add(normalized.toLowerCase());
    }

    cursor = nameEnd + extraLength + commentLength;
  }

  return rootEntries;
}

function readJsonIfExists(filePath) {
  if (!filePath || !fs.existsSync(filePath)) {
    return null;
  }
  const raw = fs.readFileSync(filePath, "utf8");
  return JSON.parse(raw);
}

/**
 * Resolves per-package Hexium publishing configuration matching `scripts/publish-hexium.ps1`.
 */
export function resolveHexiumPackageConfig(pkg, options = {}) {
  const {
    repoRoot = "",
    authorNameOverride = "",
    apiBaseUrlOverride = "",
  } = options;

  const { namespace: idNamespace, name: idPackageName } = splitPackageId(pkg.id);

  let hexiumConfigPath = "";
  if (pkg.hexiumConfigPath && repoRoot) {
    hexiumConfigPath = path.resolve(repoRoot, String(pkg.hexiumConfigPath).replace(/\\/g, path.sep));
  } else if (pkg.folder && repoRoot) {
    hexiumConfigPath = path.resolve(repoRoot, String(pkg.folder).replace(/\\/g, path.sep), "hexium.json");
  }

  const tsConfigPath =
    pkg.folder && repoRoot
      ? path.resolve(repoRoot, String(pkg.folder).replace(/\\/g, path.sep), "thunderstore.json")
      : "";

  const hxCfg = readJsonIfExists(hexiumConfigPath);
  const tsCfg = readJsonIfExists(tsConfigPath);

  const authorName = String(
    authorNameOverride ||
      hxCfg?.authorName ||
      hxCfg?.namespace ||
      tsCfg?.namespace ||
      idNamespace ||
      "zolantris",
  ).trim();

  if (!authorName) {
    throw new Error(`Package '${pkg.id}' resolved an empty Hexium authorName.`);
  }

  const apiBaseUrl = String(
    apiBaseUrlOverride || hxCfg?.apiBaseUrl || DEFAULT_API_BASE_URL,
  )
    .trim()
    .replace(/\/+$/, "");

  const communityCategories = {};
  if (hxCfg?.communityCategories) {
    if (typeof hxCfg.communityCategories !== "object" || Array.isArray(hxCfg.communityCategories)) {
      throw new Error(`Package '${pkg.id}' hexium.json communityCategories must be an object.`);
    }
    for (const [rawKey, rawCats] of Object.entries(hxCfg.communityCategories)) {
      const key = String(rawKey).trim();
      if (!key) continue;
      const cats = Array.isArray(rawCats)
        ? rawCats.map((c) => String(c).trim()).filter(Boolean)
        : [];
      if (cats.length === 0) {
        throw new Error(`Package '${pkg.id}' hexium.json community '${key}' must have at least one category.`);
      }
      communityCategories[key] = cats;
    }
  } else {
    const comms = Array.isArray(hxCfg?.communities)
      ? hxCfg.communities
      : Array.isArray(tsCfg?.communities)
        ? tsCfg.communities
        : ["valheim"];
    const cats = Array.isArray(hxCfg?.categories)
      ? hxCfg.categories.map((c) => String(c).trim()).filter(Boolean)
      : [...DEFAULT_CATEGORIES];
    for (const rawComm of comms) {
      const comm = String(rawComm).trim();
      if (!comm) continue;
      communityCategories[comm] = [...cats];
    }
  }

  const communities = Object.keys(communityCategories);
  if (communities.length === 0) {
    throw new Error(`At least one community must be configured for Hexium package '${pkg.id}'.`);
  }

  const hasNsfwContent =
    hxCfg && hxCfg.hasNsfwContent !== undefined
      ? Boolean(hxCfg.hasNsfwContent)
      : tsCfg && tsCfg.hasNsfwContent !== undefined
        ? Boolean(tsCfg.hasNsfwContent)
        : false;

  return {
    authorName,
    packageName: idPackageName,
    versionNumber: String(pkg.version ?? "").trim(),
    apiBaseUrl,
    communities,
    communityCategories,
    hasNsfwContent,
    configSource: hxCfg ? hexiumConfigPath : tsCfg ? tsConfigPath : "<defaults>",
  };
}

export function convertToHexiumSubmitPayload(config, uploadUuid) {
  return {
    author_name: config.authorName,
    categories: [],
    communities: [...config.communities],
    has_nsfw_content: Boolean(config.hasNsfwContent),
    upload_uuid: uploadUuid,
    community_categories: config.communityCategories,
  };
}

export async function isHexiumVersionLive(
  pkg,
  config,
  { fetchImpl = fetch } = {},
) {
  const apiBase = String(config.apiBaseUrl ?? DEFAULT_API_BASE_URL).replace(/\/+$/, "");
  const url = `${apiBase}/package/${config.authorName}/${config.packageName}/${pkg.version}/`;
  const resp = await fetchImpl(url, { method: "GET" });
  return resp.status === 200;
}

function getHeaderCaseInsensitive(headers, name) {
  if (!headers) return "";
  if (typeof headers.get === "function") {
    return String(headers.get(name) ?? headers.get(name.toLowerCase()) ?? "").trim();
  }
  const target = name.toLowerCase();
  for (const [k, v] of Object.entries(headers)) {
    if (k.toLowerCase() === target) {
      return Array.isArray(v) ? String(v[0] ?? "").trim() : String(v ?? "").trim();
    }
  }
  return "";
}

async function postJson(fetchImpl, uri, token, body) {
  const resp = await fetchImpl(uri, {
    method: "POST",
    headers: {
      Authorization: `Bearer ${token}`,
      "Content-Type": "application/json",
    },
    body: JSON.stringify(body),
  });
  if (typeof resp.ok === "boolean" && !resp.ok) {
    throw new Error(`Hexium POST ${uri} failed with HTTP ${resp.status}.`);
  }
  return typeof resp.json === "function" ? await resp.json() : resp.body;
}

export function createHexiumUploader({
  assetsDir = "",
  token = "",
  repoRoot = "",
  fetchImpl = fetch,
  apiBaseUrlOverride = "",
  authorNameOverride = "",
} = {}) {
  return async (pkg, preResolvedConfig = null) => {
    const resolvedToken = String(token ?? "").trim();
    if (!resolvedToken) {
      throw new Error(
        "Missing Hexium API token (set HEXIUM_AUTH_TOKEN, HEXIUM_TOKEN, or pass --token).",
      );
    }

    const config =
      preResolvedConfig ||
      resolveHexiumPackageConfig(pkg, {
        repoRoot,
        authorNameOverride,
        apiBaseUrlOverride,
      });

    const apiBase = config.apiBaseUrl.replace(/\/+$/, "");
    const zipPath = assetsDir
      ? path.resolve(assetsDir, pkg.zipAsset)
      : path.resolve(String(pkg.zipAsset ?? ""));
    const archiveBytes = fs.readFileSync(zipPath);
    const filename = path.basename(zipPath);

    // 1. Initiate multipart upload
    const initiated = await postJson(
      fetchImpl,
      `${apiBase}/usermedia/initiate-upload/`,
      resolvedToken,
      {
        filename,
        file_size_bytes: archiveBytes.length,
      },
    );

    const uploadUuid = String(initiated?.user_media?.uuid ?? "").trim();
    const uploadUrls = initiated?.upload_urls;
    if (!uploadUuid || !Array.isArray(uploadUrls)) {
      throw new Error(`Hexium initiate-upload returned an invalid response for '${pkg.id}'.`);
    }

    // 2. Upload parts + 3. Finish upload (abort on any failure)
    const completedParts = [];
    try {
      for (const part of uploadUrls) {
        const offset = Number(part.offset);
        const length = Number(part.length);
        const partNumber = Number(part.part_number);
        if (
          !Number.isInteger(offset) ||
          !Number.isInteger(length) ||
          offset < 0 ||
          length < 0 ||
          offset + length > archiveBytes.length
        ) {
          throw new Error(`Upload part ${partNumber} exceeds the package size for '${pkg.id}'.`);
        }

        const chunk = archiveBytes.subarray(offset, offset + length);
        const putResp = await fetchImpl(String(part.url), {
          method: "PUT",
          headers: {
            "Content-Type": "application/octet-stream",
          },
          body: chunk,
        });
        if (typeof putResp.ok === "boolean" && !putResp.ok) {
          throw new Error(`Hexium upload part ${partNumber} failed with HTTP ${putResp.status}.`);
        }
        const etag = getHeaderCaseInsensitive(putResp.headers, "ETag");
        if (!etag) {
          throw new Error(`Hexium upload part ${partNumber} did not return an ETag.`);
        }
        completedParts.push({
          ETag: etag,
          PartNumber: partNumber,
        });
      }

      await postJson(
        fetchImpl,
        `${apiBase}/usermedia/${uploadUuid}/finish-upload/`,
        resolvedToken,
        { parts: completedParts },
      );
    } catch (err) {
      try {
        await postJson(
          fetchImpl,
          `${apiBase}/usermedia/${uploadUuid}/abort-upload/`,
          resolvedToken,
          { uuid: uploadUuid },
        );
      } catch {
        // Preserve the original upload failure.
      }
      throw err;
    }

    // 4. Submit package
    const submitPayload = convertToHexiumSubmitPayload(config, uploadUuid);
    const submitResp = await postJson(
      fetchImpl,
      `${apiBase}/submission/submit/`,
      resolvedToken,
      submitPayload,
    );

    return {
      hidden: submitResp?.hidden === true,
      uploadUuid,
      response: submitResp,
    };
  };
}

export async function runHexiumPreFlightGate(manifest, options = {}) {
  const {
    assetsDir = "",
    repoRoot = "",
    apiBaseUrlOverride = "",
    authorNameOverride = "",
    fetchImpl = fetch,
    checkZipExists = true,
    token = "",
    requireToken = false,
  } = options;

  const errors = [];
  const alreadyLive = new Set();
  const configsById = new Map();

  if (requireToken && !String(token ?? "").trim()) {
    errors.push(
      "Missing Hexium API token (set HEXIUM_AUTH_TOKEN, HEXIUM_TOKEN, or pass --token).",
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
        `Package '${pkg.id}' has non-Hexium SemVer version '${String(pkg.version)}'.`,
      );
      continue;
    }

    let config;
    try {
      config = resolveHexiumPackageConfig(pkg, {
        repoRoot,
        authorNameOverride,
        apiBaseUrlOverride,
      });
      configsById.set(pkg.id, config);
    } catch (err) {
      errors.push(
        `Hexium config validation failed for '${pkg.id}': ${err instanceof Error ? err.message : String(err)}`,
      );
      continue;
    }

    if (checkZipExists && assetsDir) {
      const zipPath = path.join(assetsDir, pkg.zipAsset);
      if (!fs.existsSync(zipPath)) {
        errors.push(`Missing release archive '${zipPath}' for '${pkg.id}'.`);
        continue;
      }
      try {
        const rootEntries = listZipRootEntries(zipPath);
        for (const required of REQUIRED_ARCHIVE_ROOT_FILES) {
          if (!rootEntries.has(required.toLowerCase())) {
            errors.push(
              `Hexium archive '${zipPath}' for '${pkg.id}' is missing required root file '${required}'.`,
            );
          }
        }
      } catch (err) {
        errors.push(err instanceof Error ? err.message : String(err));
        continue;
      }
    }

    try {
      if (await isHexiumVersionLive(pkg, config, { fetchImpl })) {
        alreadyLive.add(pkg.id);
      }
    } catch (err) {
      errors.push(
        `Pre-flight Hexium check failed for '${pkg.id}@${pkg.version}': ${err instanceof Error ? err.message : String(err)}`,
      );
    }
  }

  return {
    ok: errors.length === 0,
    errors,
    alreadyLive,
    configsById,
  };
}

export async function publishHexiumSuiteManifest(manifest, options = {}) {
  const {
    assetsDir = "",
    repoRoot = "",
    apiBaseUrlOverride = "",
    authorNameOverride = "",
    fetchImpl = fetch,
    uploadPackage,
    token = process.env.HEXIUM_AUTH_TOKEN ?? process.env.HEXIUM_TOKEN ?? "",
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
    : createHexiumUploader({
        assetsDir,
        token,
        repoRoot,
        fetchImpl,
        apiBaseUrlOverride,
        authorNameOverride,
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

  const preflight = await runHexiumPreFlightGate(manifest, {
    assetsDir,
    repoRoot,
    apiBaseUrlOverride,
    authorNameOverride,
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
      const config = preflight.configsById.get(pkg.id);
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
          await effectiveUploader(pkg, config);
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
            `Halting batch at Tier ${tier.tierIndex}: Hexium upload failed for '${pkg.id}@${pkg.version}': ${lastErr}`,
          ],
          manifest,
        };
      }

      uploadedInTier.push({ pkg, config });
    }

    if (!dryRun && uploadedInTier.length > 0) {
      for (const { pkg, config } of uploadedInTier) {
        let live = false;
        for (let attempt = 1; attempt <= pollAttempts; attempt++) {
          if (await isHexiumVersionLive(pkg, config, { fetchImpl })) {
            live = true;
            break;
          }
          if (attempt < pollAttempts) {
            await sleepMs(pollDelayMs);
          }
        }

        if (!live) {
          pkg.submissionState = "rejected";
          pkg.lastError = `Timed out waiting for '${pkg.id}@${pkg.version}' to become live on Hexium.`;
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
    repoRoot: "",
    apiBaseUrl: "",
    authorName: "",
    token: "",
    dryRun: false,
  };
  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    if (arg === "--manifest" && i + 1 < argv.length) opts.manifestPath = argv[++i];
    else if (arg === "--assets-dir" && i + 1 < argv.length) opts.assetsDir = argv[++i];
    else if (arg === "--state-output" && i + 1 < argv.length) opts.stateOutputPath = argv[++i];
    else if (arg === "--repo-root" && i + 1 < argv.length) opts.repoRoot = argv[++i];
    else if (arg === "--api-base-url" && i + 1 < argv.length) opts.apiBaseUrl = argv[++i];
    else if (arg === "--author-name" && i + 1 < argv.length) opts.authorName = argv[++i];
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
    console.error(
      "Usage: publish-hexium-suite.mjs --manifest <release-manifest.json> [--assets-dir <dir>] [--repo-root <dir>] [--author-name <name>] [--api-base-url <url>] [--token <token>] [--dry-run]",
    );
    process.exit(1);
  }

  const token = opts.token || process.env.HEXIUM_AUTH_TOKEN || process.env.HEXIUM_TOKEN || "";
  const resolvedRepoRoot = opts.repoRoot
    ? path.resolve(opts.repoRoot)
    : path.resolve(path.dirname(__filename), "..");
  const manifest = JSON.parse(fs.readFileSync(path.resolve(opts.manifestPath), "utf8"));
  const result = await publishHexiumSuiteManifest(manifest, {
    assetsDir: opts.assetsDir,
    repoRoot: resolvedRepoRoot,
    apiBaseUrlOverride: opts.apiBaseUrl,
    authorNameOverride: opts.authorName,
    token,
    requireToken: !opts.dryRun,
    dryRun: opts.dryRun,
    stateOutputPath: opts.stateOutputPath || opts.manifestPath,
  });

  if (!result.ok) {
    console.error(`Hexium suite publish halted (${result.haltedReason}):`);
    for (const err of result.errors) console.error(`  - ${err}`);
    process.exit(1);
  }
  console.log(`Hexium suite publish completed (${manifest.packages.length} package(s)).`);
}
