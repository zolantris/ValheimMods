---
trigger: model_decision
description: Use when creating, editing, or reviewing C# files under src/ValheimRAFT.Unity/ (including Assets/ValheimVehicles/SharedScripts and Assets/Plugins) or mirrored Unity assemblies (src/ModUtils, src/Eldritch.Core).
---

# Unity C# 9.0 Compatibility Rules (`src/ValheimRAFT.Unity/**`)

The Unity project (`src/ValheimRAFT.Unity/`, Unity `6000.1.8f1`) compiles scripts with **`-langversion:9.0`**, whereas external mod `.csproj` projects build with `<LangVersion>12</LangVersion>` and the repo root `.editorconfig` defaults to file-scoped namespaces. Because `dotnet build` / `dotnet test` compiles linked `SharedScripts` with C# 12, C# 10+ syntax can appear to build in `.NET` while breaking Unity compilation immediately.

## Mandatory Rules for Unity-Compiled C# Files

Applies to every `.cs` file under:
- `src/ValheimRAFT.Unity/Assets/**/*.cs` (including `SharedScripts/`, `Plugins/`, `Editor/`, `Scripts/`, `Tests/`)
- Mirrored Unity `.asmdef` source folders (`src/ModUtils/**/*.cs`, `src/Eldritch.Core/**/*.cs`)

1. **Block-Scoped Namespaces Only (Curly Braces Required)**
   - Every `namespace` declaration **must** use C# 9.0 block-scoped syntax with `{ ... }` braces:
     ```csharp
     namespace ValheimVehicles.SharedScripts.Example
     {
       public class MyComponent : MonoBehaviour
       {
       }
     }
     ```
   - **Never** use C# 10+ file-scoped namespaces (`namespace ValheimVehicles.SharedScripts.Example;`).

2. **No C# 10 / 11 / 12 Syntax**
   - Do **not** use any language feature newer than C# 9.0, including:
     - File-scoped namespaces (`namespace Foo;`)
     - `global using` directives
     - `record struct` / `readonly record struct`
     - Parameterless struct constructors or struct field initializers
     - Constant interpolated strings (`const string X = $"{A}...";`)
     - Extended property patterns (`x is { A.B: 1 }`)
     - `required` members or `file`-scoped types (`file class`)
     - Raw string literals (`"""..."""`) or UTF-8 string literals (`"..."u8`)
     - List patterns (`arr is [1, 2]`)
     - Primary constructors on non-record `class`/`struct` declarations
     - Collection expressions (`= []`, `=> [1, 2]`)
     - Default lambda parameters or arbitrary `using` type aliases

3. **Automated Enforcement**
   - `scripts/test-mods.mjs` (`.\mod.ps1 test` / `.\mod.ps1 test -CI`) rejects any changed Unity `.cs` file using file-scoped namespaces or C# 10+ syntax.
   - `tests/ValheimVehicles.Tests/Shared/UnityCSharp9CompatibilityTests.cs` validates all `.cs` files under `src/ValheimRAFT.Unity/Assets/`, `src/ModUtils/`, and `src/Eldritch.Core/` against C# 9.0 (`-langversion:9.0`) and block-scoped namespace rules.
