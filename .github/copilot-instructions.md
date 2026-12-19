# ValheimMods Copilot Instructions

## Core Rules
- Always read and follow `.agents/rules/debugging.md` and `.agents/rules/mod-documentation.md`.
- **C# & Testing:** Before writing or modifying C# code or unit tests, read `.agents/rules/csharp-testing.md`. Never add `[ExcludeFromCodeCoverage]` to classes containing runtime state mutations, event handlers, or business logic.
- **Python Scripts:** When editing `.py` files, follow `.agents/rules/python-scripts.md`.
- **UI Panels:** When modifying UI or panel code, follow `.agents/rules/ui-panels.md`.
- **Production logic in simulations and tests:** Test scenes, standalone Unity simulations, and offline NUnit tests must use the same production shared/game logic as in-game controllers/components. Do not copy or reimplement domain rules in harnesses.
- **Mock only integration boundaries:** Mock game-specific Valheim/Unity/BepInEx/platform integration code when required (ZNet/ZDO, native lifecycle/physics APIs, persistence, and similar boundaries). Do not mock or replace production domain cores such as schedules, routing, power/fuel, state machines, or movement calculations.
- **Thin adapters only:** Harnesses may seed production state and translate production commands/results to scene/test objects, but must not create parallel scene-only game rules.
