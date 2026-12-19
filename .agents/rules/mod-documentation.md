---
trigger: model_decision
description: Use when adding or modifying player-registered prefabs, items, large feature sets, or mod README/documentation files.
---

# Mod README & Feature Documentation Standards

All player-facing prefabs, items, and major feature sets must be documented in the corresponding mod's `README.md` (for example, `src/ValheimRAFT/README.md`, `src/Eldritch.Valheim/README.md`, etc.) following these rules.

## 1. Document Every New Player-Registered Prefab & Item
- Whenever you add a new player-registered prefab or item, add an entry to the mod's `README.md` under `## Prefabs` or `## Items` (or the mod's equivalent HTML table).
- Include the **Name**, **Icon**, and a clear player-facing **Description** (mentioning where to find it, e.g. build tool/tab, or its canonical prefab ID `<code>prefab_name</code>` when relevant for spawning/config).

## 2. GitHub `main` Icon Links & Local Verification
- Every player-registered prefab entry **must** include an `<img .../>` icon link pointing to the GitHub `main` raw URL:
  - `https://raw.githubusercontent.com/zolantris/ValheimMods/main/<path-to-icon>.png`
  - Use the mod's generated assets folder (`GeneratedIcons/`) or `Icons/` folder (for example, `src/ValheimRAFT.Unity/Assets/ValheimVehicles/GeneratedIcons/<name>.png` or `src/ValheimRAFT.Unity/Assets/ValheimVehicles/Icons/<name>.png`).
- **Verify the icon exists locally**: Because new assets may not be merged to `main` yet, verify that the `.png` file exists in the local working tree at the exact (case-sensitive) path corresponding to the GitHub `main` URL.
- Keep embedded icons **under 500 KB** (`MarkdownDocumentParser.MaxEmbeddedImageBytes`) so the in-game GUI can embed them.
- Use consistent `width` (e.g., `width="64"` or `width="100"`) and include an `alt="<Prefab Name>"` attribute.

## 3. Dedicated READMEs for Large Feature Sets
- Any large feature set (multi-prefab system, new mechanic, or complex UI/workflow) must have a dedicated markdown guide under `src/<ModName>/docs/` (or `src/<ModName>/docs/tutorials/`).
- Link the dedicated guide from the mod's main `README.md` using a full GitHub `main` URL (`https://github.com/zolantris/ValheimMods/blob/main/...`) so links work on Thunderstore and Nexus where only `README.md` is published standalone.
- Keep the main `README.md` `<!-- TOC -->` and `## Features` summary (with version tags like `[>=6.0.0]` when applicable) in sync.
- Recommended sections for a dedicated feature guide: *Overview*, *Prefabs / Pieces* (with icons), *Setup / How to Use*, *Controls & UI*, *Config Options*, and *Multiplayer / Known Limitations*.

## 4. In-Game GUI Parser Compatibility (`MarkdownDocumentParser`)
Anything added to a mod `README.md` or dedicated feature guide **must** be parsable by the in-game GUI (`src/ValheimVehicles/ValheimVehicles.Services/MarkdownDocumentParser.cs`):
- **Supported blocks**: `#`–`######` headings, paragraphs, bullet lists (`-` / `*`), fenced code blocks (` ``` `), standalone images (`![alt](url)` or `<img src="..." width="..." alt="..."/>`), standalone links (`[label](url)`), and HTML tables (`<table>`, `<thead>`, `<tbody>`, `<tr>`, `<th>`, `<td>`).
- **Supported inline formatting**: `**bold**`, `_italic_`, `` `inline code` ``, `[label](url)`, and `<br/>`.
- **Table cells**: Keep `<td>` / `<th>` cells simple (plain text, `<br/>`, and `<img src="..." width="..." alt="..."/>`). Avoid nested HTML wrappers (`<div>`, `<details>`, `<summary>`, `<ul>` inside `<td>`), as unsupported HTML tags are stripped by the parser.
- **Image size limit**: Keep embedded images `<= 500 KB` (`512,000` bytes).
