---
trigger: model_decision
description: Use when debugging crashes, runtime errors, Harmony patch issues, or inspecting BepInEx and Valheim Unity logs.
---

# Valheim / BepInEx Crash & Game Logs

- **BepInEx Log**: Check `BepInEx\LogOutput.log` in the active Valheim / r2modman / Thunderstore profile directory (or run `.\logValheim.ps1` if configured locally).
- **Unity Player Log**: Check `%USERPROFILE%\AppData\LocalLow\IronGate\Valheim\Player.log` (and `Player-prev.log`) for native Unity crashes, shader/asset bundle errors, and unhandled Mono exceptions.
- **Read from the bottom first**: Logs can be large; inspect the tail and search for `ValheimRAFT`, `ValheimVehicles`, `Eldritch`, `YggdrasilTerrain`, `Exception`, `NullReferenceException`, or `MissingMethodException` rather than dumping the entire file.
- **Step Debugging**: For live Mono step-debugging in Rider, see the `Step Debugging ValheimMods` section in root `README.md` (Doorstop 4.x + `mono-remote` on `127.0.0.1:10000`).

## MultiPeer Logs

- For an active repository-managed MultiPeer topology, run `.\mod.ps1 launch status`. It prints one copy/paste-ready BepInEx and Player log path for `dedicated` and each `peer-N`.
- When the user names a peer (for example, "check logs for multipeer peer2"), resolve it to `peer-2`, read only that peer's `BepInEx\LogOutput.log` and `Player.log`, and include the named log paths. Do not load or explain the full MultiPeer implementation just to inspect logs.
- The dedicated server is named `dedicated`; inspect its BepInEx path for server/mod errors and its Player path when Unity/native server output is relevant.
