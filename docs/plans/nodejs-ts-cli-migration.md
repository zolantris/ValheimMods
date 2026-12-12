# Node.js / TypeScript CLI & Script Migration (`mod`)

**Status:** Planned  
**Roadmap:** [`docs/ROADMAP.md`](../ROADMAP.md)

## Goal

Replace the PowerShell-heavy CLI and helper scripts (`mod.ps1` and `scripts/*.ps1`) with a Node.js + TypeScript CLI and modules under `scripts/`, while keeping thin automatic forwarders (`mod.ps1` and a runnable binary/shim) so existing commands and workflows continue to work seamlessly.

## Why

- **Easier to read & maintain:** Strongly typed TypeScript modules, clean async/await flows, and standard CLI argument parsing instead of complex PowerShell parameter/splatting scripts.
- **Easier to test:** Standard TypeScript/Node test tooling (`vitest` / `node:test`) under `scripts/tests/` instead of ad-hoc `.ps1` test scripts.
- **Cross-platform friendly:** Works consistently on Windows and Linux CI runners (GitHub Actions) without PowerShell 5.1 vs 7 quirks.

## Architecture

1. **Primary Node.js / TypeScript Entrypoint**
   - Unified CLI entrypoint (e.g., `scripts/cli/mod.ts` or root `mod.ts` / `package.json` `bin` entry) mirroring `mod.ps1` subcommands (`test`, `build`, `deploy`, `publish`, `pr`, `changelog`, etc.).
   - Delegates to modular TypeScript modules under `scripts/`.

2. **Automatic Forwarders**
   - **`mod.ps1` (thin wrapper):** Automatically forwards all arguments and exit codes directly to the Node.js/TypeScript CLI so existing docs, muscle memory, and scripts invoking `.\mod.ps1 ...` keep working unchanged.
   - **Executable / binary shim (e.g., `mod` / `mod.cmd` or compiled/packaged binary):** Provides a direct CLI entrypoint that forwards to the Node.js/TypeScript interface.

3. **Script Migration (`scripts/*.ps1` -> TypeScript)**
   Convert most PowerShell scripts to TypeScript equivalents:
   - `scripts/mod-common.ps1` -> shared TypeScript utilities module
   - `scripts/test-mods.ps1` -> TypeScript test runner + coverage gate
   - `scripts/build-mod.ps1` -> TypeScript build script
   - `scripts/deploy-mod.ps1` -> TypeScript deploy script
   - `scripts/publish-release.ps1`, `publish-thunderstore.ps1`, `publish-nexus.ps1` -> TypeScript release/publish modules
   - `scripts/update-changelog.ps1`, `export-nexus-description.ps1`, `create-pr.ps1` -> TypeScript helpers
   - `scripts/ai-commit-msg.ps1`, `ai-ollama-tier.ps1` -> TypeScript AI helpers
   - `scripts/install-tcli.ps1` -> TypeScript installer (or keep minimal OS-specific shell wrapper if needed)

4. **Tests (`scripts/tests/`)**
   - Migrate existing PowerShell script tests (`test-ai-diff-priority.ps1`, `test-coverage-gate.ps1`, `test-publish-thunderstore.ps1`) to TypeScript tests.
   - Add unit tests for CLI argument forwarding, command dispatch, and each migrated script module.

## Milestones

- [ ] Set up Node.js + TypeScript tooling (`package.json`, `tsconfig.json`, test runner, and runner/build setup) for `scripts/`.
- [ ] Create the TypeScript CLI entrypoint plus thin `mod.ps1` and binary/shim forwarders.
- [ ] Migrate core dev loop scripts first (`mod-common`, `test-mods`, `build-mod`, `deploy-mod`) with TypeScript tests.
- [ ] Migrate release, changelog, PR, and AI helper scripts with TypeScript tests.
- [ ] Update GitHub Actions workflows and `AGENTS.md` / docs to reference the Node.js/TypeScript tooling where appropriate.
- [ ] Remove deprecated `.ps1` implementations once parity and tests are verified.
