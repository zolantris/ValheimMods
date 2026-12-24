# MultiPeer

A BepInEx development mod for Valheim that lets you run multiple local Valheim clients against a local dedicated server or LAN host on a single machine—with distinct ZDO session IDs, debugger-safe network timeouts, and optional per-peer admin simulation.

## Overview

When testing multiplayer mods locally on one PC, multiple Valheim processes share the same ZDO session identity and quickly time out when paused in a debugger. **MultiPeer** solves this by:

- **Distinct ZDO Session Identity (`FakePeerId`)**: Assigns each local client process its own non-zero ZDO session ID so Valheim's networking layer treats them as separate peers.
- **Debugger-Safe Network Timeouts**: Extends `ZRpc`, `ZConnector`, and `ZConnector2` timeouts (default `90s`, configurable `5–600s`) so breakpoints do not immediately disconnect clients.
- **Per-Peer Admin Simulation**: Optionally simulates admin vs. non-admin permissions per `(PlatformId, Character)` on a local dedicated server (`zolantris.MultiPeer.Admins.cfg`).
- **Server World Verification Logging**: Logs `[MultiPeerVerify] serverWorld=... worldUid=... seed=...` when a server loads a world.

> **Important:** Fake peer mode only changes Valheim's internal ZDO session/routing ID. Steam, Epic, PlayFab, and platform identities are never spoofed. MultiPeer is strictly for local dedicated-server or LAN-host QA.

## Dependencies

- **Required**: BepInEx, HarmonyLib
- **Optional (`SoftDependency`)**: **DirectWorld** (`zolantris.DirectWorld`) — not required to run MultiPeer, but recommended if you want each client window to auto-select a character and auto-join your local server without clicking through menus.

---

## How to Run & Test (Standalone / Thunderstore / r2modman)

You do **not** need this repository's CLI to use MultiPeer. Any modder or tester can run multiple local clients using **r2modman / Thunderstore Mod Manager** or a simple launch script.

### Option 1: Using r2modman / Thunderstore Mod Manager (Easiest)

1. **Create two profiles** in r2modman (e.g., `Peer1` and `Peer2`) with the same mods installed, including **MultiPeer** (and optionally **DirectWorld**).
2. **Start your local server**:
   - Either run Valheim Dedicated Server on `127.0.0.1:2456`, **or**
   - Launch `Peer1` and host a local world with **Start Server** checked.
3. **Configure each client profile** by editing `BepInEx/config/zolantris.valheim.multipeer.cfg`:

   **Peer 1 (`BepInEx/config/zolantris.valheim.multipeer.cfg`)**:
   ```ini
   [General]
   Enabled = true
   TimeoutSeconds = 90
   DebuggerSafeTimeout = true

   [Client]
   FakePeer = true
   FakePeerId = 1001
   IsAdmin = true
   ```

   **Peer 2 (`BepInEx/config/zolantris.valheim.multipeer.cfg`)**:
   ```ini
   [General]
   Enabled = true
   TimeoutSeconds = 90
   DebuggerSafeTimeout = true

   [Client]
   FakePeer = true
   FakePeerId = 1002
   IsAdmin = false
   ```

4. **Launch both profiles** from r2modman (or launch `Peer1`, switch profile to `Peer2`, and click **Start modded** again).
5. **Join the server**:
   - Without `DirectWorld`: pick a different character in each window and join `127.0.0.1:2456` manually.
   - With `DirectWorld`: configure `zolantris.DirectWorld.cfg` in each profile with a different `DirectWorldPlayerName`, `DirectWorldRole = ClientJoin`, `JoinServerUrl = 127.0.0.1`, and `JoinServerPort = 2456` so both windows connect automatically.

### Option 2: Launching Two Windows via PowerShell (Environment Variables)

Every MultiPeer setting can be overridden via environment variables, which lets you launch multiple windows from a single modded installation without editing config files:

```powershell
$valheim = "C:\Program Files (x86)\Steam\steamapps\common\Valheim\valheim.exe"

# Launch Peer 1
$env:VALHEIM_MULTI_PEER_ENABLED = "1"
$env:VALHEIM_MULTI_PEER_FAKE_PEER = "1"
$env:VALHEIM_MULTI_PEER_FAKE_PEER_ID = "1001"
$env:VALHEIM_MULTI_PEER_DEBUGGER_TIMEOUT = "1"
$env:VALHEIM_MULTI_PEER_TIMEOUT_SECONDS = "90"
Start-Process $valheim -ArgumentList "-console", "-savedir", "C:\Temp\ValheimPeer1"

# Launch Peer 2
$env:VALHEIM_MULTI_PEER_FAKE_PEER_ID = "1002"
Start-Process $valheim -ArgumentList "-console", "-savedir", "C:\Temp\ValheimPeer2"
```

> Using `-savedir` gives each client its own isolated save directory so two local instances do not contend for the same files.

---

## Configuration Reference

### Client / General Config (`BepInEx/config/zolantris.valheim.multipeer.cfg`)

| Section | Key | Env Var Override | Default | Description |
|---------|-----|------------------|---------|-------------|
| `General` | `Enabled` | `VALHEIM_MULTI_PEER_ENABLED` | `false` | Master switch for MultiPeer. |
| `General` | `TimeoutSeconds` | `VALHEIM_MULTI_PEER_TIMEOUT_SECONDS` | `90` | Network timeout in seconds (`5–600`). |
| `General` | `DebuggerSafeTimeout` | `VALHEIM_MULTI_PEER_DEBUGGER_TIMEOUT` | `false` | Applies `TimeoutSeconds` to `ZRpc`, `ZConnector`, and `ZConnector2`. |
| `Client` | `FakePeer` | `VALHEIM_MULTI_PEER_FAKE_PEER` | `false` | Replace this client's Valheim ZDO session ID with `FakePeerId`. |
| `Client` | `FakePeerId` | `VALHEIM_MULTI_PEER_FAKE_PEER_ID` | `0` | Non-zero `long` peer ID (must be unique per local client). |
| `Client` | `IsAdmin` | `VALHEIM_MULTI_PEER_ADMIN` | `false` | Client-side admin UI display policy when `FakePeer` is enabled. |

### Dedicated Server Admin Policy (`BepInEx/config/zolantris.MultiPeer.Admins.cfg`)

Optional server-side config to simulate admin vs. non-admin remote commands when multiple local peers share the same Steam ID:

```ini
[Policy]
Enabled = true

[Peer1]
PlatformId = 76561198000000000
Character = PeerA
PeerId = 1001
IsAdmin = true

[Peer2]
PlatformId = 76561198000000000
Character = PeerB
PeerId = 1002
IsAdmin = false
```

---

## Monorepo Dev CLI (Contributors)

If you are developing inside the `ValheimMods` repository, `.\mod.ps1` automates profile cloning, `DirectWorld` + `MultiPeer` deployment, dedicated server startup, and log streaming:

```powershell
# Launch a dedicated server + 2 cloned peers
.\mod.ps1 launch multipeer `
  -HostMode dedicated `
  -Peers 2 `
  -Host 127.0.0.1 `
  -Port 2456 `
  -World MyTestWorld `
  -PeerCharacters MP-A,MP-B

# Build, deploy, and immediately launch
.\mod.ps1 build-deploy ValheimRAFT -Scope all -Launch multipeer -Peers 2 -World MyTestWorld -PeerCharacters MP-A,MP-B

# Inspect, verify, stream logs, or stop managed processes
.\mod.ps1 launch status
.\mod.ps1 launch verify
.\mod.ps1 launch logs
.\mod.ps1 launch stop
```

`launch status` prints copy/paste-ready BepInEx and Player log paths for the dedicated server and each peer (`peer-1`, `peer-2`, and so on). AI tools and assistants can use those paths directly for focused log inspection.

## License

GNU General Public License v3.0

## Changelog

<!-- CHANGELOG:START -->
### v1.0.0 ([Docs](https://github.com/zolantris/ValheimMods/blob/MultiPeer-v1.0.0/src/MultiPeer/README.md))

- **2026-12-20** - Release v1.0.0
<!-- CHANGELOG:END -->
