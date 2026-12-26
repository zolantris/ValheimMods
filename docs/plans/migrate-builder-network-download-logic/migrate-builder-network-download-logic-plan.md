# Migrate Vehicle Builder Network JSON Download Logic to a Separate Library

## Why This Library Exists

Valheim mod registries (Thunderstore, Hexium.gg) scrutinize mods that perform arbitrary outbound HTTP requests. Isolating all remote JSON fetching into a small, standalone, auditable library:

1. **Reduces moderation / ban risk** by keeping network access strictly scoped to read-only JSON `GET`/`HEAD` requests against caller-provided `http`/`https` endpoints—no hardcoded URLs, no telemetry, no executable/binary downloads, and no arbitrary file writes.
2. **Makes auditing trivial** for platform reviewers and users: the library has zero dependency on Valheim, BepInEx, or Unity runtime types, and lives in its own assembly with a clear `README.md`.
3. **Eliminates duplication** between `VehicleUIPanel.cs` and `VehicleStationBuilderTabView.cs`, both of which currently define identical private `SystemNetRemoteHttpClient` adapters.

## Current State (Codebase Audit)

- [RemoteVehiclePackService.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/VehicleCore/ValheimVehicles.Services/RemoteVehiclePackService.cs)
  - Defines `IRemoteHttpClient` (`GetStringAsync`, `GetContentLengthAsync`) alongside Valheim snapshot domain types (`RemoteVehiclePackSource`, `RemoteVehicleDescriptor`, `RemoteVehicleDownloadResult`, `RemotePackSourceRegistry`).
  - Uses `VehicleSnapshotOriginType`, `VehicleSnapshotSchema`, `VehicleSnapshotValidator`, and `VehicleSnapshotDocument` (domain logic that belongs in `VehicleCore`).
- Duplicate `SystemNetRemoteHttpClient` implementations:
  - [VehicleUIPanel.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/VehicleCore/ValheimVehicles.UI/VehicleUIPanel.cs#L1203-L1226)
  - [VehicleStationBuilderTabView.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/VehicleTools/VehicleTools.UI/VehicleStationBuilderTabView.cs#L764-L789)
- Existing tests:
  - [VehicleGuiServicesTests.cs](file:///c:/Users/fre/dev/repos/ValheimMods/tests/ValheimVehicles.Tests/VehicleGuiServicesTests.cs#L15-L95) (mocks `IRemoteHttpClient` with NSubstitute; does **not** test real `HttpClient` behavior or non-JSON/content-type/size guards).
- Out of scope (unless requested): [MarkdownImageLoader.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/ValheimRAFT.Unity/Assets/ValheimVehicles/SharedScripts/VehicleGui/MarkdownImageLoader.cs) fetches remote images (not JSON).

## Proposed Architecture

Follow the same standalone library pattern as [ConvexHullLib.csproj](file:///c:/Users/fre/dev/repos/ValheimMods/src/ConvexHullLib/ConvexHullLib.csproj):

### 1. New Standalone Library: `src/RemoteJsonLib/` *(name TBD)*
- Pure C# `.csproj` (`AssemblyVersion` pinned to `1.0.0.0` per modular-lib policy; `FileVersion`/`InformationalVersion` `1.0.0`).
- **No** Valheim, Unity, or BepInEx references. Only `Newtonsoft.Json` (matching repo `Dependencies\Newtonsoft.Json.dll`).
- **No** hardcoded endpoints—calling libraries pass every URL.
- Public API:
  - `IRemoteJsonClient` (e.g., `FetchJsonAsync(string url, RemoteJsonRequestOptions? options = null, CancellationToken ct = default)` and optional `GetContentLengthAsync(string url, CancellationToken ct = default)`).
  - `RemoteJsonClient` (real `HttpClient` implementation accepting an injectable `HttpMessageHandler` constructor overload for deterministic offline unit testing—no `[ExcludeFromCodeCoverage]` needed!).
  - `RemoteJsonRequestOptions` (`MaxByteLength`, `Timeout`, `UserAgent`, `AllowAnyTextContentType`).
  - `RemoteJsonResult` (`Success`, `Json`, `ContentType`, `StatusCode`, `ByteLength`, `ErrorCode`, `ErrorMessage`).
  - `RemoteJsonGuard` (pure helpers for URL validation, Content-Type validation, byte-size enforcement, and JSON token parsing/verification).
- `src/RemoteJsonLib/README.md` documenting:
  - Why the library exists (Thunderstore/Hexium moderation & auditability).
  - Exact security guarantees and non-goals (read-only JSON only, no hardcoded URLs, no telemetry, no file I/O).
  - Usage example and configuration options.

### 2. Defensive Guards in the Library
- **URL validation**: Reject null/empty/whitespace, non-absolute URIs, and any scheme other than `https` or `http` (block `file://`, `ftp://`, `data:`, etc.).
- **HTTP status check**: Return structured failure for non-2xx responses without throwing raw `HttpRequestException`.
- **Content-Type guard**: Accept `application/json`, `text/json`, and `*+json` (e.g. `application/vnd.github+json`), and allow `text/plain` only when explicitly enabled (needed for GitHub `raw.githubusercontent.com` responses, which serve `.json` as `text/plain`). Reject `text/html`, `application/octet-stream`, `application/x-msdownload`, `image/*`, etc.
- **Size guard (header + streaming)**: Reject when `Content-Length > MaxByteLength` **before** reading the body, AND enforce the limit while streaming the response body (handles chunked / missing `Content-Length` responses).
- **Empty / whitespace guard**: Reject empty or whitespace-only bodies.
- **JSON validation guard**: Parse with `JToken.Parse` (or `JsonTextReader` with `MaxDepth` limit to prevent deeply nested JSON DoS) and reject non-JSON payloads, trailing garbage, or HTML error pages served with HTTP 200.
- **Timeout & cancellation**: Respect `CancellationToken` and configured timeout, returning structured errors cleanly.

### 3. Update Callers (`VehicleCore` & `VehicleTools`)
- Add `<ProjectReference Include="..\RemoteJsonLib\RemoteJsonLib.csproj"/>` to `VehicleCore.csproj`.
- Refactor `RemoteVehiclePackService` to keep **Valheim snapshot domain logic** in `VehicleCore` (`RemoteVehiclePackSource`, `RemoteVehicleDescriptor`, `RemotePackSourceRegistry`, `VehicleSnapshotValidator`) and delegate all HTTP JSON fetching to `IRemoteJsonClient` / `RemoteJsonClient`.
- Remove both duplicate private `SystemNetRemoteHttpClient` classes from [VehicleUIPanel.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/VehicleCore/ValheimVehicles.UI/VehicleUIPanel.cs#L1203-L1226) and [VehicleStationBuilderTabView.cs](file:///c:/Users/fre/dev/repos/ValheimMods/src/VehicleTools/VehicleTools.UI/VehicleStationBuilderTabView.cs#L764-L789), replacing them with the shared `RemoteJsonClient` from the new library.
- Wire the new library into `ValheimMods.sln` and `build/packages.json` (either `bundledIn: "zolantris-VehicleCore"` initially or standalone Thunderstore package with `Thunderstore/manifest.json` + `hexium.json`).

### 4. Tests & Coverage (`tests/RemoteJsonLib.Tests/`)
- New NUnit test project under `tests/RemoteJsonLib.Tests/` with a fake `HttpMessageHandler` (100% deterministic, zero live network calls).
- Cover:
  - Valid JSON (`application/json`, `application/vnd.github+json`, `text/plain` when allowed).
  - Rejected schemes (`file://`, `ftp://`, invalid URI, empty/null URL).
  - Non-2xx status codes (`404`, `500`, `429`).
  - Non-JSON content types (`text/html`, `application/octet-stream`, `image/png`, `text/plain` when disallowed).
  - Malformed JSON, empty body, whitespace body, trailing non-JSON content, HTML served with 200 + `application/json`, excessive nesting depth.
  - Oversized `Content-Length` header rejected before reading body.
  - Oversized chunked response without `Content-Length` aborted while streaming.
  - Timeout and `CancellationToken` cancellation.
  - Custom `User-Agent` header sent on requests.
  - Regression test for `RemoteVehiclePackService` in `tests/ValheimVehicles.Tests/VehicleGuiServicesTests.cs` verifying domain behavior and error propagation with the new seam.
- Target **95%+ line coverage** (90% minimum gate enforced by `.\mod.ps1 test -CI`).

## Open Decisions to Confirm
1. **Library name**: `RemoteJsonLib` (`zolantris-RemoteJsonLib`) or another preferred name?
2. **Initial packaging**: Bundle inside `VehicleCore` initially (like `ConvexHullLib`), or publish immediately as its own Thunderstore + Hexium package?
3. **Allow `text/plain` by default for GitHub raw URLs**: Enable `AllowTextPlainJson` via caller option (e.g., `VehicleCore` sets it `true` for GitHub raw downloads, default `false` in the lib)?

## Verification
- Run `.\mod.ps1 test -CI` (zero failures across `Debug` and `Release`, changed-file coverage >= 90%).
- Confirm `RemoteJsonLib` builds with zero references to Valheim, Unity, or BepInEx.
