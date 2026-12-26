# RemoteJsonLib

<img src="https://raw.githubusercontent.com/zolantris/ValheimMods/main/src/RemoteJsonLib/Thunderstore/icon.png" width="128" alt="RemoteJsonLib"/>

**RemoteJsonLib** (`RemoteJsonLib.dll`) is a small, standalone, read-only HTTP JSON download library with strict response validation guards.

## Why This Library Exists

Valheim mod distribution platforms (such as **Thunderstore** and **Hexium.gg**) closely scrutinize mods that make outbound network requests to protect players from telemetry, arbitrary remote code execution, and unexpected binary downloads.

Isolating the HTTP JSON fetching logic into its own standalone library:

1. **Keeps mod packages auditable and compliant** — Reviewers and users can inspect a single tiny assembly with zero Valheim, Unity, or BepInEx dependencies.
2. **Enforces read-only JSON-only access** — Only HTTP `GET` / `HEAD` requests to caller-provided `http`/`https` endpoints are supported. No hardcoded URLs, no telemetry, no file writes, and no binary/executable downloads.
3. **Eliminates duplicated HTTP adapters** across `VehicleCore` and `VehicleTools` so every remote JSON fetch goes through the same size, content-type, and JSON validation guards.

## Security & Validation Guards

Every call to `RemoteJsonClient.FetchJsonAsync` enforces:

- **URL scheme validation** — Rejects null/empty/relative URLs and any scheme other than `http` or `https` (blocks `file://`, `ftp://`, `data:`, etc.).
- **HTTP status check** — Non-2xx responses return a structured `RemoteJsonErrorCode.HttpError`.
- **Content-Type check** — Accepts `application/json`, `text/json`, and `*+json` (e.g. `application/vnd.github+json`). `text/plain` is **rejected by default** and only accepted when a caller explicitly sets `AllowTextPlainContentType = true` (for example, `raw.githubusercontent.com` serves `.json` files as `text/plain`).
- **Response size limit (header + streaming)** — Rejects responses exceeding `MaxByteLength` (default 5 MiB) both before downloading (`Content-Length`) and while streaming (protects against chunked or missing `Content-Length` responses).
- **Empty / whitespace rejection** — Rejects empty or whitespace-only bodies.
- **JSON structural validation** — Strips optional UTF-8 BOM, requires a JSON object (`{...}`) or array (`[...]`) root, enforces `MaxJsonDepth` (default 64), and rejects malformed JSON or trailing non-JSON content.
- **Per-request timeout & cancellation** — Uses linked `CancellationTokenSource` timeouts (default 15s) without mutating shared `HttpClient.Timeout`.

## Usage

```csharp
using var client = new RemoteJsonClient();
var options = new RemoteJsonRequestOptions
{
    MaxByteLength = 2 * 1024 * 1024,
    UserAgent = "MyMod/1.0",
    AllowTextPlainContentType = false
};

var result = await client.FetchJsonAsync("https://example.com/data.json", options);
if (!result.Success)
{
    // Handle result.ErrorCode and result.ErrorMessage
}
```

## Versioning & ABI Stability

`RemoteJsonLib` uses **Tier-1 independent SemVer (`1.x.y`)** with `<AssemblyVersion>` pinned to **`1.0.0.0`** so patch and minor updates remain binary-compatible with dependent mods.

## Dependencies

- `denikson-BepInExPack_Valheim` (for Thunderstore package install compatibility; the DLL itself has zero BepInEx, Valheim, or Unity references)
