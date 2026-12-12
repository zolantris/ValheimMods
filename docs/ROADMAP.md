# ValheimMods Roadmap

Central index of planned features, tooling improvements, and architectural work across the repository. Individual plans live under [`docs/plans/`](./plans/).

## Planned

| Plan | Area | Status | Summary |
| :--- | :--- | :--- | :--- |
| [Node.js / TypeScript CLI & Script Migration](./plans/nodejs-ts-cli-migration.md) | Tooling / Scripts | Planned | Migrate `mod.ps1` and `scripts/*.ps1` to Node.js + TypeScript with thin `mod.ps1` and binary/shim forwarders for better readability and testability. |

## Conventions

- Create a new file under `docs/plans/<plan-name>.md` for each feature or initiative.
- Link every plan from the table above and update its status (`Planned`, `In Progress`, `Done`, `On Hold`) as work progresses.
