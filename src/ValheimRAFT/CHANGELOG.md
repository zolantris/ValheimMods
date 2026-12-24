# Changelog

All notable changes to ValheimRAFT are documented here.
For full commit history see
the [GitHub Releases](https://github.com/zolantris/ValheimMods/releases) page.

---

## v6.x.x Highlights

For the full player-facing release guide — including why each major feature was built and how to use it — see the **[v6.x.x Release Guide & Changelog](https://github.com/zolantris/ValheimMods/blob/main/src/ValheimRAFT/docs/changelogs/v6.0.0.md)**.

- **Dedicated Server Ownership:** Moves vehicle control to server-owned authority to eliminate multiplayer ownership and desync issues.
- **Underwater Travel & Building:** Displace water with the Watermesh exclusion system, pilot submarines, and build dry underwater bases.
- **Vehicle Harness (`ValheimVehicles_HarnessMechanism`):** Stay tethered while diving underwater or flying at max speed, with fall-damage suppression, hang-glide bounce mode, hover line controls, and instant pull-back.
- **Eitr Rail Network & Logistics Storage:** Automate long-distance resource transport across bases and vehicles using Eitr power instead of risking all valuables on a single voyage.
- **Survival Vehicle Fabrication & Scrapping:** Legitimately build vehicles from saved templates using real materials, and break down old vehicles with a single **Scrap** button into chests.
- **GUI Overhaul:** Modernized interfaces across v6 prefabs and an expanded, far more usable Vehicle Dev Menu.

### Bug Fixes & Stability Resolved

- **Multiplayer Vehicle Ownership (`#373`):** Resolves player-owned control handoff and desync issues via server-owned vehicle handling.
- **Ammo Controller Null-Safety (`#374`):** Adds defensive null checks to prevent runtime exceptions during combat and vehicle state transitions.
- **Power Cluster & Logistics Reliability:** Fixes transfer loops and improves power cluster/logistics network handling.
- **Vehicle Harness Stability (`#377`):** Hardens fall-damage suppression, tether clamping, hover controls, and safe wind-back behavior.
- **Sail Shaders Fixed:** Resolves sail shader rendering issues so custom and tiered sails render properly.
- **Streamlined Asset Loading:** Removes the need for external `Assets` to be loaded outside of `Translations`, simplifying mod installation and packaging.
- **Automatic Translations & Key Validation:** Automates syncing, pruning, and validating all mod translation keys across supported languages against the English source of truth.
- **Automated Offline Testing & Coverage:** Adds a centralized offline NUnit test suite and 90%+ changed-file coverage gate (`.\mod.ps1 test`) to validate core gameplay systems and prevent regressions.
- **Build & Packaging:** Ensures AssetBundles are always bundled reliably during build and publish.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [4.2.2] - 2026-03-14

### Fixed

- fixes land vehicles. They now work again.
- Warning: Still a bit of sway when idle/braked on uneven terrain.

## [4.2.2] - 2026-03-14

### Fixed

- ensure that sails request a sync to other peers
- ensure peers can send a message that sail has been updated.
- ensure sail data is not corrupted
- ensure a failed claim of a sail can be recalled to request ownership.

## [4.2.1] - 2026-03-14

### Fixed

- fixes a constant stutter issue with valheim raft on non-dedicated servers and
  likely fixes dedicated server stuttering. Issue introduced in 4.2.0 with
  server sync fixes
- ensure that syncs only happen on vehicles for servers within 250 unit
  radius of an active player. This ensures only active vehicles are
  force synced to these positions.

## [4.2.0] — 2026-03-13

### Added

- Vehicle Name field — set a custom name per-vehicle, saved to ZDO and shown on
  the minimap pin as `V:<name>`.
- Custom minimap pin icons for all vehicle types (water, land, air) sourced from
  the asset bundle.
- `AddTextInputRow` UI helper — reusable TMP input field that scales to its
  container, with `onChanged` and `onEndEdit` callbacks.
- Documentation overhaul — new tutorials for Basics, Cannons, Power System, and
  a Changelog.

### Fixed

- Map pin sync stability improvements and NRE guards on server reconnect.
- Vehicle config panel input text rendering white-on-white (was inheriting label
  colour instead of input text colour).
- Server sync and GUI inconsistencies across clients.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [4.1.3] — 2025-12-04

### Fixed

- Archive step in the release build pipeline.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [4.1.2] — 2025-12-03

### Fixed

- Optimised `HumanoidOnAttackTrigger` patch to better support external mods that
  hook the same method.
- Versioning chores and dependency bump to Jotunn 2.27.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [4.1.1] — 2025-10-20

### Fixed

- Sail normals rendering incorrectly on some mesh variants.
- Flight stability issues when sails were attached to a flying vehicle.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [4.1.0-beta.1] — 2025-10-14

### Added

- Vehicle chunk boundary limits — constrain the physics bounds of a vehicle to a
  defined area using Boundary Chunk Addition prefabs.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [4.0.4] / [4.0.3] — 2025-10-12

### Fixed

- Removed the 4×4 Dirt Planter prefab which was accidentally included in the
  release build.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [4.0.2] — 2025-10-12

### Added

- Vehicle boundary safety — prevents hull collision bounds from expanding
  dangerously when pieces are placed at extreme offsets.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [4.0.1] — 2025-10-03

### Fixed

- Unity 6 compatibility for Water Vehicle ships and Air Vehicles.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [4.0.0] — 2025-08-25

### Added

- Full Unity 6 compatibility pass across all vehicle types.
- Power System: Eitr Power Generator, Eitr Power Storage (battery), Power
  Pylons (BETA), and Drain/Charge Activator Plates.
- Swivels — rotate or move any placed prefab using Mechanism Toggle triggers.
  Requires power by default.
- Mechanism Toggle (mechanism switch) — configure swivels, open the vehicle
  debug panel, and trigger docking sequences.

### Changed

- Swivels now require a connected power network and charge to activate (
  configurable).

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [3.7.2] — 2025-08-24

### Added

- Prefab naming snapshots — prefab names are now stable across saves.
- Various quality-of-life improvements to piece placement and snapping.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [3.7.1-beta] — 2025-08-16

### Added

- New hull pieces and updated existing hull geometry.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [3.6.6] — 2025-07-31

### Fixed

- Steering wheel not detecting the player when standing at certain positions.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [3.6.5] — 2025-07-30

### Fixed

- Null reference exception on equip patch affecting some item interactions.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [3.6.4] — 2025-07-26

### Added

- Cannonballs (solid bronze, explosive blackmetal) added to the items section.

### Fixed

- Multiple stability fixes across the 3.6.x cannon release series.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [3.6.3-beta] / [3.6.1-beta.2] / [3.6.0-beta.1] — 2025-07-21

### Added

- Fixed Cannons — mount to any vehicle or base. Controlled from the Steering
  Wheel on a vehicle or from the Cannon Control Center off-vehicle.
- Cannon Control Center (telescope) — fire-control station for fixed cannons.
  Manages all cannons within its discovery radius (default 15 units). Supports
  four directional groups (forward / port / starboard / aft).
- Handheld Cannon — mobile cannon with auto-aim mechanics. Fully multiplayer
  compatible.
- Cannonball ammunition — solid (piercing) and explosive (AoE blackmetal)
  variants.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [3.5.4] — 2025-07-03

### Fixed

- Compile error in swivel stability changes.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [3.5.3] — 2025-06-24

### Fixed

- Missing prefabs added back to the build.
- Scale of corner floor hull pieces corrected.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [3.5.2] — 2025-06-23

### Added

- Improved vehicle docking — child vehicles now align anchor-to-anchor with lerp
  smoothing.
- Mast ZDO syncing across clients.

### Fixed

- Sail mesh and rotation sync issues.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [3.4.3] — 2025-05-30

### Fixed

- Eitr Drain Conduit multiplayer sync issues.
- Swivel multiplayer sync reliability.
- Power network logic sync across clients.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [3.4.0-beta.1] — 2025-05-10

### Added

- Swivel GUI improvements — configure rotation axes, speed, and power
  requirements from a dedicated panel.
- Swivel rotators with visible connection lines.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [3.3.0] — 2025-04-29

### Added

- Custom masts with crow's nest — tier 1–3 mast variants with a climbable crow's
  nest platform.
- Vehicle Save & Spawn system — save a vehicle blueprint to disk and spawn it
  later anywhere.
  See [Vehicle Storage Tutorial](./docs/tutorials/Tutorial_VehicleStorage.md).

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [3.2.1] — 2025-04-28

### Added

- Russian and Chinese Simplified translations.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [3.2.0] — 2025-04-28

### Added

- Vehicle Hammer — dedicated build tool replacing the vanilla hammer for all
  ValheimRAFT pieces. All vehicle prefabs now live under its tabbed build menu.
- Custom floatation height per vehicle — set a fixed height or use the
  Floatation Prefab for per-vehicle control.
- Toggle switch persistence — mechanism switch state is now saved to ZDO.

### Changed

- Removed V1 raft support. Use `vehicle recover` to migrate old V1 rafts.
- `Custom` floatation mode is now locked to local vehicles only to prevent sync
  bugs on shared ships.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [3.1.0] — 2025-04-04

### Added

- Collision object parenting optimisations — large ships with many pieces load
  faster.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [3.0.8] / [3.0.7] / [3.0.5] / [3.0.4] — 2025-04-01

### Fixed

- NRE in collection rebuild bounds on ship load.
- Convex hull optimisation — large ships compute collision bounds significantly
  faster.
- Valheim game update regressions.
- Land vehicle stability and tread rotation logic.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [3.0.0-beta] — 2025-02-01

### Added

- Land Vehicle (tank) — wheeled/tread ground vehicle. Drive it overland or load
  it onto a water vehicle for transport.
- Tank tread rotation logic — treads animate based on vehicle velocity and
  turning.
- Boundary alignment tools for large vehicle builds.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [2.5.3] — 2025-01-20

### Added

- Anchor HUD — shows anchor state on screen when near your vehicle.

### Fixed

- Stability tweaks for anchor physics and multiplayer sync.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [2.5.0-beta.1] — 2025-01-12

### Added

- Anchors — physically anchor the ship when the anchor touches the seabed or
  terrain. Synced across clients. Requires swamp-tier materials.
- Window Porthole walls and floors (2×2, 4×4, 6×4, 8×4 iron variants) — see
  through hull sections with half the health of solid iron pieces.
- New hull geometry: corner floors (2×2, 2×4, 2×8 left/right wood and iron).

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [2.4.3] — 2024-11-30

### Fixed

- Player control responsiveness tweaks while helming a vehicle.
- Ship lean cosmetics towards wind direction.
- Boat ownership transfer stability.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [2.4.2] — 2024-11-24

### Fixed

- Water damping minimum and maximum values clamped correctly — ships no longer
  oscillate uncontrollably in rough weather.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [2.4.1] — 2024-11-11

### Fixed

- Auto-ascend/descend logic for flying ships.
- Target height offset when flying causing incorrect vertical positioning.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [2.4.0] — 2024-11-10

### Added

- Water ballast mass system — hull pieces affect buoyancy dynamically.
- Flight mode — vehicles can be made to fly using ballast controls.
- Vehicle map pins — vehicles now show on the minimap.
- Translocations (teleport vehicle to player position, admin only).
- Rope Ladder — climbable ladder that extends to the ground or seafloor
  automatically.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [2.4.0-beta.1] — 2024-11-09

### Added

- Water mesh masking (water opacity bucket) — hide water inside or around a
  sealed hull to create submarine-like interiors.
- Dynamic location system for world-space vehicle placement.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [2.2.4] / [2.2.3] / [2.2.2] — 2024-08-25

### Fixed

- Ship floatation logic regressions.
- Flying vehicle height and ballast stability.
- Sail asset and ladder tweaks.
- Hull piece sizing corrections.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [2.2.0] — 2024-07-06

### Added

- Fully sealable hull — new rib, corner, prow, and seal pieces allow building a
  watertight ship.
- Yggdrassil iron reinforced prefab variants for hull walls and floors.

### Fixed

- Rudder turning speed optimisations.
- Sail rotation, physics, and anchor behaviour tweaks.
- Many hull wall and floor collision bug fixes.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [2.1.1] / [2.1.0] — 2024-05-22

### Fixed

- Sail 3-point mesh not rendering correctly.
- `raftcreative` rotation fix — no longer rotates the vehicle unexpectedly.
- Multiplayer RPC stability improvements.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [2.0.3] / [2.0.2] / [2.0.1] / [2.0.0] — 2024-05-17

### Added

- V2 WaterVehicle — completely rewritten vehicle system with proper physics, ZDO
  syncing, and hull floatation.
- `vehicle recover` command — migrates V1 raft pieces to the new V2 system.
- Boarding Ramp — extendable ramp (1–50+ units) for boarding ships from the
  water or shore.
- Dirt Floor (1×1, 2×2) — grow vanilla Valheim crops on your ship.

### Changed

- Plugin GUID changed from the original ValheimRaft GUID to
  `zolantris.ValheimRAFT`. Existing V1 ships must be recovered with
  `vehicle recover`.

### Fixed

- ZDO logging spam on rope anchors removed.
- Multiplayer ship sync regressions from 2.0.x patch series.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [1.6.14] — 2024-01-21

### Fixed

- Local server (LAN host) ship rendering on connecting clients.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [1.6.13] — 2024-01-20

### Fixed

- Rendering regression introduced in 1.6.12 for locally hosted servers.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [1.6.12] — 2024-01-07

### Fixed

- Nexus/Vortex folder structure install path.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [1.6.11] — 2023-12-30

### Added

- Vulkan graphics API support (Windows and Linux).

### Fixed

- Collider placement moved below the lowest deck to stop clutter items flipping
  the boat.
- Config options added for collider sensitivity.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [1.6.9] / [1.6.10] — 2023-12-30

### Fixed

- Anchor now correctly stops a flying raft.
- Sail component NRE guards to prevent log spam.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [1.6.7] / [1.6.8] — 2023-12-29

### Added

- Boat size-based sailing calculations — larger ships are proportionally faster.
- Admin-only build mode config option.

### Fixed

- Thunderstore folder structure for manual installs.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [1.6.5] / [1.6.6] — 2023-12-27

### Fixed

- Sail mesh generation errors.
- Rope anchor duplicate WearNTear NRE spam.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [1.6.4] — 2023-12-26

### Added

- Sail area calculations — sail speed is now based on the cubic volume of each
  sail.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [1.6.3] — 2023-12-24

### Fixed

- Stable dedicated server and client raft rendering.

---


<!-- CHANGELOG:START -->
### v6.0.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-24** - chore: build stability and gui translations (#387) ([5f240d9a](https://github.com/zolantris/ValheimMods/commit/5f240d9a49b02363a6dd831f77174fc5600fd094))
- **2026-12-24** - feat: enhance rail map overlay functionality ([580b9a17](https://github.com/zolantris/ValheimMods/commit/580b9a171c128c8affe12283a9d586495ada1a4b))
- **2026-12-24** - feat: enhance testing coverage and mod stability (#386) ([36064547](https://github.com/zolantris/ValheimMods/commit/36064547ab9d99773ac2ea0442f9b9160e064cc8))
- **2026-12-23** - feat(mod): ValheimVehicles Mod Updates (#382) ([b608c599](https://github.com/zolantris/ValheimMods/commit/b608c59900de9a8fdd5a8dd4bd3283ab9992edaa))
- **2026-12-21** - fix(scripts): fix and enhance translation tools and updates ([1782f4ad](https://github.com/zolantris/ValheimMods/commit/1782f4ad2eb1a91abd214d2b67271fe97e534373))
- **2026-12-21** - V6 Stability (#380) ([6a94b83f](https://github.com/zolantris/ValheimMods/commit/6a94b83fdd177a6518eca994206369cffa60be00))
- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))
- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))
- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v6.0.3-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.3-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.2-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.2-beta)_

- **2026-12-20** - feat(valheimmods): multipeer package, 2x1 wall prefab, and fix server ownership issues (#378) ([43d067a8](https://github.com/zolantris/ValheimMods/commit/43d067a86b4af2d80ccac0f2c1f1ce3fb656f489))
- **2026-12-19** - feat(valheimvehicles): added support for vehicle rope and sail serialization (#376) ([d251238b](https://github.com/zolantris/ValheimMods/commit/d251238bff26f7c594db6aaed3cd72369df474e6))

### v6.0.2-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.2-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.1-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.1-beta)_

- **2026-12-18** - fix(scripts): ensure assetbundle presence during build and publish ([1b21c0c7](https://github.com/zolantris/ValheimMods/commit/1b21c0c71bb4feda272807c70f77b12306362d87))

### v6.0.1-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.1-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v6.0.0-beta](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v6.0.0-beta)_

- **2026-12-18** - refactor(major)!: valheimvehicles: refactor harness system and add new tests (#377) ([b8640d72](https://github.com/zolantris/ValheimMods/commit/b8640d720ceb1300b650f6bcc54e224b473b238a))

### v6.0.0-beta ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v6.0.0-beta/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.4](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.4)_

- **2026-12-15** - refactor(valheimvehicles): refactor power cluster and logistics network handling ([fdfd6184](https://github.com/zolantris/ValheimMods/commit/fdfd6184a62403fd5e8ecb0230c6b28ea1c42906))
- **2026-12-15** - feat(valheimvehicles): add logistics power cost helper and related features ([8ac4f53b](https://github.com/zolantris/ValheimMods/commit/8ac4f53b2a8ab75c1224dfe446641e01492b74d1))
- **2026-12-15** - chore(valheimraft): update translations for vehicle categories ([7faf11d3](https://github.com/zolantris/ValheimMods/commit/7faf11d33329143bb1ecd2b417f1ad7dd8ac0343))
- **2026-12-15** - feat(valheimvehicles): add rail network system, logistics, fabrication, and underwater rendering (v6.0.0) ([6b9eca96](https://github.com/zolantris/ValheimMods/commit/6b9eca96ae5eaadbab89e649e0f7bb3b73992b98))
- **2026-12-12** - refactor(valheimvehicles): refactor ammo controller and add null checks (#374) ([1241e399](https://github.com/zolantris/ValheimMods/commit/1241e399fe4fd1467a270a82ffc835f4eb8f60d2))
- **2026-12-12** - feat(valheimvehicles): add dedicated server ownership handling for vehicles (#373) ([f95d4a6a](https://github.com/zolantris/ValheimMods/commit/f95d4a6a7d0f07fa29f58e52755f6783f78b48ef))
- **2026-12-11** - feat: Valheim/Unity C# Mod Repo Updates ([3955f4b7](https://github.com/zolantris/ValheimMods/commit/3955f4b794dc435b93b8f8d019c6e7cd8880943e))

### v5.1.4 ([Docs](https://github.com/zolantris/ValheimMods/blob/ValheimRAFT-v5.1.4/src/ValheimRAFT/README.md))
_Changes since [ValheimRAFT-v5.1.3](https://github.com/zolantris/ValheimMods/releases/tag/ValheimRAFT-v5.1.3)_

- **2026-12-11** - feat(valheimvehicles): enhance vehicle anchor stability and interaction handling ([1f3b1edb](https://github.com/zolantris/ValheimMods/commit/1f3b1edb16327a45780771dae7a943fb689db7c5))
- **2026-12-11** - feat: introduced new automation scripts and features for managing Valheim mods (#367) ([c01898dc](https://github.com/zolantris/ValheimMods/commit/c01898dcc85102bccd717fb1d1c17dd288d021b7))
- **2026-12-10** - fix(wheel interaction stability) (#366) ([7a1011b2](https://github.com/zolantris/ValheimMods/commit/7a1011b262cd6bc0ea59e7c5c3729a540a46d033))
- **2026-12-10** - Eliminate respawn hang and crop floor fps lag (#360) ([3d375239](https://github.com/zolantris/ValheimMods/commit/3d375239f53edc9209d55bcf65073ac19e1f275e))
<!-- CHANGELOG:END -->

## [1.6.2] — 2023-12-21

### Fixed

- Server stability for zone-based raft updates.
- Plugin patch compatibility fixes for mods hooking ValheimRaft classes.

