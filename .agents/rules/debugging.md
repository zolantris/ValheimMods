---
trigger: model_decision
description: Use when debugging crashes, runtime errors, Harmony patch issues, or inspecting BepInEx and Valheim Unity logs.
---

# Valheim / BepInEx Crash & Game Logs

- **BepInEx Log**: Check `BepInEx\LogOutput.log` in the active Valheim / r2modman / Thunderstore profile directory (or run `.\logValheim.ps1` if configured locally).
- **Unity Player Log**: Check `%USERPROFILE%\AppData\LocalLow\IronGate\Valheim\Player.log` (and `Player-prev.log`) for native Unity crashes, shader/asset bundle errors, and unhandled Mono exceptions.
- **Read from the bottom first**: Logs can be large; inspect the tail and search for `ValheimRAFT`, `ValheimVehicles`, `Eldritch`, `YggdrasilTerrain`, `Exception`, `NullReferenceException`, or `MissingMethodException` rather than dumping the entire file.
- **Step Debugging**: For live Mono step-debugging in Rider, see the `Step Debugging ValheimMods` section in root `README.md` (Doorstop 4.x + `mono-remote` on `127.0.0.1:10000`).
