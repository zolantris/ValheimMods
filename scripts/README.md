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

# Modular ValheimVehicles suite deploy modes (driven by build/packages.json)
.\mod.ps1 build-deploy ValheimVehiclesFull           # single folder: BepInEx/plugins/zolantris-ValheimVehiclesFull
.\mod.ps1 build-deploy ValheimVehiclesFull -Modular  # Thunderstore-style separate folder per package
.\mod.ps1 build-deploy ValheimRAFT                   # isolated (prunes other suite add-ons; keeps Jotunn/MultiPeer/etc.)
.\mod.ps1 build-deploy ValheimRAFT -KeepModules      # update only ModUtils, VehicleCore, ValheimRAFT in place

# Quick-use launch modes & new-world overrides (-AllowCreateWorld works for both local & dedicated worlds)
.\mod.ps1 launch singleplayer -World zolraft -AllowCreateWorld
.\mod.ps1 launch clientHost -World zolraft -AllowCreateWorld     # first player hosts LAN + 1 joining peer (no dedicated server)
.\mod.ps1 launch clientServer -HostMode lan -World zolraft -AllowCreateWorld
.\mod.ps1 launch clientDedicated -World zolraft -AllowCreateWorld
.\mod.ps1 launch multipeer -World zolraft -AllowCreateWorld -Peers 2
.\mod.ps1 build-deploy ValheimRAFT -Launch singleplayer -World zolraft -AllowCreateWorld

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

# Manage AI agents (status, Wake-on-LAN, prime/load/unload VRAM models, eGPU, stats, and AI scripts)
.\mod.ps1 ai status --gpu
.\mod.ps1 ai wake mac-studio --wait
.\mod.ps1 ai prime
.\mod.ps1 ai load win-primary --model gemma4:12b
.\mod.ps1 ai load mac-studio --model qwen4:35b-a3b
.\mod.ps1 ai unload all
.\mod.ps1 ai egpu status
.\mod.ps1 ai stats

# Late-2026 MoE tier recommendations:
#   - 16 GB VRAM (RTX 5080 primary :11434):      gemma4:12b (~8 GB, large KV headroom) / qwen3.5:9b
#   - 24 GB VRAM (RTX 3090 Ti eGPU :11435):      hf.co/bartowski/Nemotron-Labs-Cascade-3-30B-A3B-GGUF:Q4_0 (~18.2 GB) / qwen3.6:35b-a3b / qwen3-coder:30b / gemma4:26b
#   - 64 GB Unified (Mac Studio :11434):         qwen4:35b-a3b (default ~48 GB wired limit)

# Shortcut for `.\mod.ps1 ai egpu` (secondary Ollama server pinned to secondary GPU / eGPU on port 11435)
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
| **`publish-hexium-suite.mjs`** | Zero-dependency Hexium.gg DAG batching upload checker & publisher for umbrella GitHub Releases (`release-manifest.json`), verifying ZIP root files, uploading bottom-up by `dagTierIndex` with multipart `abort-upload` cleanup, polling per-tier availability, and persisting state for idempotent resume. |
| **`check-public-api.mjs`** | Release-time Public API / ABI snapshot exporter and diff checker (`Zolantris.ModUtils`, `ConvexHullLib`, `VehicleCore`) comparing current builds against a previous GitHub Release's `*.api.txt` snapshots without committing `PublicAPI.*.txt` files to git. |
| **`publish-nexus.ps1`** | Reads `src/<Mod>/nexus.json` (configured for `ValheimRAFT`), builds the Nexus archive via `build-mod.ps1`, syncs BBCode description & changelog, and uploads the new file version via Nexus Mods Upload API v3 (`$env:NEXUSMODS_API_KEY`). |
| **`export-nexus-description.ps1`** | Converts `src/<Mod>/README.md` into clean Nexus Mods BBCode with GitHub raw image URLs. |
| **`create-pr.ts`** | Creates or updates GitHub PRs via `gh` with local Ollama AI summaries & risk tables. |
| **`ai-commit-msg.ps1`** | Generates Conventional Commit messages from staged diffs (invoked by `.githooks/prepare-commit-msg`). |
| **`ai-ollama-tier.ps1`** | Shared VRAM-aware Ollama GPU/CPU routing helper used by `create-pr.ps1` and `ai-commit-msg.ps1`. |
| **`ai-agents.ts`** | Unified AI agents CLI (`.\mod.ps1 ai`): LAN health & loaded VRAM model status, Wake-on-LAN (`wake --wait`), agent priming/preloading (`prime`, `load`, `unload`), local eGPU delegation (`egpu`, `start`, `stop`, `restart`, `stats`), and AI script passthrough (`commit`, `pr`, `changelog`). |
| **`start-ollama-egpu.ps1`** | Launches, checks (`-Status`), or stops (`-Stop`) a secondary CUDA/Vulkan Ollama server on port `11435` pinned to a secondary discrete GPU / eGPU for dual-GPU parallel PR/commit summarization (invoked via `.\mod.ps1 ai egpu` or `.\mod.ps1 egpu`). |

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
