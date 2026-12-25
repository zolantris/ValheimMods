# ValheimMods Build, Sync & Release Scripts

> Part of the **[ValheimMods Monorepo](../README.md)** ([`zolantris/ValheimMods`](https://github.com/zolantris/ValheimMods)).

This directory contains PowerShell automation scripts for building and archiving any mod under `src/` via **ModSync**, syncing to local client/server profiles, bumping versions, generating changelogs, publishing GitHub Releases, uploading to Nexus Mods (API v3), and AI-assisted commits/PRs via local Ollama.

---

## Unified CLI (`.\mod.ps1`)

Run everything from the repo root through **`.\mod.ps1`**:

```powershell
# List all mods under src/, their versions, ModSync targets, and Nexus config status
.\mod.ps1 list

# Enable Git commit hooks (.githooks -> AI commit message generation)
.\mod.ps1 hooks

# Build & generate ModSync archive(s) for any mod in src/
.\mod.ps1 build ValheimRAFT
.\mod.ps1 build ValheimRAFT -Bump patch
.\mod.ps1 build Eldritch.Valheim -BuildType Thunderstore

# Deploy / sync mod files to local client or server via ModSync
.\mod.ps1 deploy ValheimRAFT -Scope client
.\mod.ps1 deploy ValheimRAFT -Scope server -Release
.\mod.ps1 build-deploy ValheimScalability -Scope client

# Bump or inspect a mod's version (syncs build/*_version.props, .csproj, and Thunderstore manifests)
.\mod.ps1 bump ValheimRAFT
.\mod.ps1 bump ValheimRAFT patch

# Update folder-scoped Git changelog (includes companion ProjectReference folders like ValheimVehicles)
.\mod.ps1 changelog ValheimRAFT

# Preview or publish a tagged GitHub Release (builds ModSync archives + tags + gh release create)
.\mod.ps1 release ValheimRAFT --dry-run
.\mod.ps1 release ValheimRAFT -Bump patch
.\mod.ps1 release ValheimRAFT --force-update

# Preview or publish directly to Thunderstore (uses $env:THUNDERSTORE_TOKEN)
.\mod.ps1 thunderstore ValheimRAFT --dry-run
.\mod.ps1 thunderstore ValheimRAFT -Channel beta --dry-run
.\mod.ps1 thunderstore Eldritch.Valheim --dry-run

# Preview or publish a GitHub release archive to Hexium.gg (uses $env:HEXIUM_AUTH_TOKEN or $env:HEXIUM_TOKEN)
.\mod.ps1 hexium ValheimRAFT --dry-run
.\mod.ps1 hexium ValheimRAFT -ReleaseTag ValheimRAFT-v5.1.4 --dry-run

# Preview or publish to Nexus Mods (ValheimRAFT only; requires src/ValheimRAFT/nexus.json and $env:NEXUSMODS_API_KEY)
.\mod.ps1 nexus ValheimRAFT --dry-run
.\mod.ps1 nexus ValheimRAFT

# Export src/<Mod>/README.md to Nexus Mods BBCode
.\mod.ps1 nexus-desc ValheimRAFT -Copy

# Create or update a GitHub PR with local Ollama AI summary & risk table
.\mod.ps1 pr
.\mod.ps1 pr -u
.\mod.ps1 pr --squash --dry-run

# Start, inspect, or stop the secondary Ollama instance pinned to an AMD eGPU (port 11435)
.\mod.ps1 egpu
.\mod.ps1 egpu status
.\mod.ps1 egpu stop
```

---

## Available Scripts

| Script | Purpose |
| :--- | :--- |
| **`..\mod.ps1`** | Unified root CLI for all `src/` mods (`list`, `build`, `deploy`, `build-deploy`, `bump`, `release`, `nexus`, `nexus-desc`, `changelog`, `pr`, `hooks`). |
| **`mod-common.ps1`** | Shared module for `src/` mod discovery, JSON5 parsing of `modSync.json5`, version reading/bumping (`build/*_version.props`, `.csproj`, `Thunderstore*/manifest.json`), changelog note extraction, and `ModSync` invocation. |
| **`build-mod.ps1`** | Compiles the mod's `.csproj` via `dotnet build` (unless `-SkipCompile`), optionally bumps versions, and calls `ModSync generateArchive` to produce release `.zip` files in `mod-releases/versions/`. |
| **`deploy-mod.ps1`** | Thin wrapper around `ModSync sync` targeting the mod's `syncTargets` (`client`, `server`, `vm`, or `all`). |
| **`update-changelog.ps1`** | Collects Git commits since the previous `<ModName>-v*` tag across `src/<Mod>` (and its companion `<ProjectReference>` folders) and updates `CHANGELOG.md` (or `README.md` if no `CHANGELOG.md` exists). |
| **`publish-release.ps1`** | Optionally bumps version, updates changelog, builds ModSync archive(s), auto-commits updated release metadata, creates and pushes `<ModName>-v<Version>`, and publishes a GitHub Release with all generated `.zip` assets via `gh`. |
| **`publish-thunderstore.ps1`** | Builds the Thunderstore archive via `build-mod.ps1` (supports stable and `-Channel beta`) and uploads directly to Thunderstore's experimental upload/submission API using `$env:THUNDERSTORE_TOKEN` (optional `src/<Mod>/thunderstore.json` for custom namespace/categories). |
| **`publish-hexium.ps1`** | Downloads the `*Thunderstore*.zip` asset from a GitHub release tag, validates root `manifest.json`/`README.md`/`icon.png`, and publishes to Hexium.gg's experimental multipart upload/submission API using `$env:HEXIUM_AUTH_TOKEN` (or `$env:HEXIUM_TOKEN`; optional `src/<Mod>/hexium.json` for `authorName` and `communityCategories`). |
| **`publish-nexus.ps1`** | Reads `src/<Mod>/nexus.json` (configured for `ValheimRAFT`), builds the Nexus archive via `build-mod.ps1`, syncs BBCode description & changelog, and uploads the new file version via Nexus Mods Upload API v3 (`$env:NEXUSMODS_API_KEY`). |
| **`export-nexus-description.ps1`** | Converts `src/<Mod>/README.md` into clean Nexus Mods BBCode with GitHub raw image URLs. |
| **`create-pr.ts`** | Creates or updates GitHub PRs via `gh` with local Ollama AI summaries & risk tables. |
| **`ai-commit-msg.ps1`** | Generates Conventional Commit messages from staged diffs (invoked by `.githooks/prepare-commit-msg`). |
| **`ai-ollama-tier.ps1`** | Shared VRAM-aware Ollama GPU/CPU routing helper used by `create-pr.ps1` and `ai-commit-msg.ps1`. |
| **`start-ollama-egpu.ps1`** | Launches, checks (`-Status`), or stops (`-Stop`) a secondary Vulkan Ollama server on port `11435` pinned to a discrete AMD eGPU (e.g. Radeon VII 16GB) for dual-GPU parallel PR/commit summarization. |

---

## Setting Up Nexus Mods (`src/<Mod>/nexus.json`)

To publish a mod to Nexus Mods, create `src/<Mod>/nexus.json` (never store your API key in this file — use `$env:NEXUSMODS_API_KEY`):

```json
{
  "gameDomain": "valheim",
  "modId": 1136,
  "uniqueModId": "<your-nexus-unique-mod-id>",
  "fileId": 12345,
  "category": "main",
  "archiveExistingVersion": true,
  "updateModVersion": true
}
```
