English | [Español](README.es.md) | [日本語](README.ja.md) | [Français](README.fr.md) | [한국어](README.ko.md) | [简体中文](README.zh.md)

# SyncSentry

**SyncSentry** (`dev.maudevvr.syncsentry`) is an open-source MIT-licensed VRChat UPM/VPM package that detects, explains, and safely auto-fixes common UdonSharp networking & synchronization bugs using Roslyn syntax analysis — plus an in-world diagnostics monitor and ready-to-use synced templates.

Built for **VRChat Worlds SDK (`com.vrchat.worlds >= 3.7.0`)** on **Unity 2022.3.22f1** (PC & Android/Quest).

---

## Features

- **Roslyn AST Analyzer (Zero DLL Conflicts):** Reuses the Roslyn compiler assemblies bundled with `com.vrchat.worlds` (`Editor`-only), resolving script inheritance, `[UdonSynced]`, `[UdonBehaviourSyncMode]`, and `[FieldChangeCallback]` (including `nameof(...)`).
- **7 Networking & Scene Rules (`SS001`–`SS007`):** Catches missing ownership checks/transfers, forgotten `RequestSerialization()` calls, unhandled `OnDeserialization()` updates, unthrottled network sends in `Update`/`LateUpdate`/`FixedUpdate`, invalid `Continuous` types (arrays/strings), broken `SendCustomNetworkEvent` targets, and code-vs-scene `SyncMethod` mismatches.
- **Safe AST Auto-Fixers with Rollback:**
  - Always displays a unified diff preview (`DiffConfirmDialog`) before modifying files.
  - Creates pre-fix backups in `Library/SyncSentry/Backups` with one-click Undo.
  - Verifies both C# compilation and `UdonSharpCompilerV1.CompileSync` after every fix — and **automatically rolls back** if anything fails to compile.
- **Editor Window (`Tools > SyncSentry`):** Live responsive UI in 6 languages (`EN`/`ES`/`JA`/`FR`/`KO`/`ZH`); filter by rule (`SS001`–`SS006`), severity, or search text; inspect Scene Sync Budget (`~200 B` Continuous check) and fix `SS007` mismatches in 1 click; run **Arreglar todos los seguros**; non-blocking pre-build check (`SyncSentryPreBuildCheck`); and export JSON and Markdown reports.
- **Runtime Monitor (`SyncSentryMonitor`):** World-space panel showing current owner, last sync timestamp/sequence, bytes sent, serialization failures, `Networking.IsClogged` congestion indicator, receive latency, and last-5 event history.
- **4 Synced Templates (`GameObject > SyncSentry`):** `SyncedButton`, `SyncedDoor`, `SyncedScoreboard`, and `SyncedTurnSystem` — all Manual-sync UdonSharp scripts with zero SyncSentry warnings and prebuilt prefabs.

---

## Requirements

- Unity `2022.3.22f1` (recommended VRChat version)
- VRChat Worlds SDK (`com.vrchat.worlds >= 3.7.0`, includes UdonSharp)

---

## Installation

### Option A — VRChat Creator Companion (VPM)
1. Open **VRChat Creator Companion > Settings > Packages > Add Repository**.
2. Add the repository URL:
   ```text
   https://maudevvr.github.io/SyncSentry/index.json
   ```
3. In your World project, click **Manage Project** and add **SyncSentry** (`dev.maudevvr.syncsentry`).

### Option B — Unity Package Manager (Git URL)
1. In Unity, open **Window > Package Manager > `+` > Add package from git URL...**.
2. Enter:
   ```text
   https://github.com/MauDevVR/SyncSentry.git
   ```

---

## Quick Start

1. Open **`Tools > SyncSentry`** in Unity.
2. Click **`Analizar`** to scan all UdonSharp scripts in `Assets/`.
3. Filter by rule (`SS001`–`SS006`), severity (`Info`, `Warning`, `Error`), or search query.
4. For any finding:
   - Preview the unified diff and click **`Arreglar`** to apply that specific fix after confirmation.
   - Or click **`Arreglar todos los seguros`** to batch-apply only `Safe` fixes (each file backed up and compile-checked).
5. Use **`Exportar JSON`** or **`Exportar Markdown`** to save an audit report, or expand the Backups section to restore a previous file state.

---

## Rules Reference (`SS001`–`SS007`)

| Rule | Severity | Auto-Fix Safety | What It Detects | Auto-Fix Transformation |
| :--- | :--- | :--- | :--- | :--- |
| **`SS001`** | Warning | `RequiresApproval` *(or `Manual` in frame loops / ambiguous flows)* | Mutating `[UdonSynced]` variables without checking `Networking.IsOwner` or calling `Networking.SetOwner`. Non-owner writes are silently overwritten on remote clients. | Inserts `if (!Networking.IsOwner(gameObject)) { Networking.SetOwner(Networking.LocalPlayer, gameObject); }` before the write (do not apply if only Master or Pickup holder should own). |
| **`SS002`** | Warning *(Manual)* / Info *(Any)* | `Safe` *(Manual mode)* / `RequiresApproval` *(Any)* / `Manual` *(frame loops / ambiguous)* | Modifying `[UdonSynced]` fields in `BehaviourSyncMode.Manual` (or implicit `Any`) without calling `RequestSerialization()`. | Inserts `RequestSerialization();` after synced writes and before dirty early-return paths. |
| **`SS003`** | Warning | `RequiresApproval` *(or `Manual` on expression-bodied `OnDeserialization`)* | Declaring `[UdonSynced]` fields without `OnDeserialization()` (or `[FieldChangeCallback]`) reading/applying them, leaving late joiners and remote clients with stale visuals. | Generates or updates `OnDeserialization()` calling an existing visual helper or creating `ApplySyncedState()`. |
| **`SS004`** | Warning | `RequiresApproval` *(or `Manual` on ambiguous flows)* | Calling `RequestSerialization()` or `SendCustomNetworkEvent(...)` inside `Update`, `LateUpdate`, or `FixedUpdate` without a timer/interval or value-change guard. | Throttles network sends with a `0.2s` minimum interval (`Time.time >= _syncSentryNextSendTime`). |
| **`SS005`** | Error *(arrays)* / Warning *(strings)* | `RequiresApproval` *(or `Manual` if inherited)* | Using `[UdonSynced]` arrays or heavy `string`/`VRCUrl` fields under `BehaviourSyncMode.Continuous` (~200 B limit, arrays unsupported). | Switches `[UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]` to `BehaviourSyncMode.Manual`. |
| **`SS006`** | Error | `Safe` *(own non-public)* / `Manual` *(missing / `_`)* | `SendCustomNetworkEvent(...)` targeting a non-public, missing, or `_`-prefixed method (silently ignored by VRChat). | Promotes non-public own target methods to `public`. |
| **`SS007`** | Warning | 1-click UI Fix (`Escena`) | Conflict between `[UdonBehaviourSyncMode]` in C# and `SyncMethod` configured on the scene/prefab `UdonBehaviour`. | Updates scene/prefab `SyncMethod` with Undo support to match C#. |

In addition, the **Escena / Scene** tab estimates `[UdonSynced]` byte budgets per object (`~200 B` limit in `Continuous`), the **SyncSentry** Editor UI supports **6 languages** (`EN`, `ES`, `JA`, `FR`, `KO`, `ZH`), `SyncSentryMonitor` tracks the last **5** ownership/tx/rx events, and `SyncSentryPreBuildCheck` logs a non-blocking summary before builds.

> **Tip:** Scripts with `[UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]` do not trigger `SS002` because VRChat serializes continuous variables automatically.

---

## Suppressing Specific Warnings

Add standard C# single-line comments when a pattern is intentional (for example, a Master-only object where ownership must not transfer):

```csharp
// syncsentry-disable-next-line SS001 -- Only instance Master may modify this field
_masterScore++;

_counter++; // syncsentry-disable-line SS002 -- Flushed by batch caller

// syncsentry-disable SS003
// ... custom handling across multiple lines ...
// syncsentry-restore SS003
```

Targets can list multiple rule IDs separated by spaces or commas (or `ALL`), with an optional `-- reason`.

---

## Runtime Monitor & Synced Templates

Create any prefab in your scene via **`GameObject > SyncSentry`**:

- **`SyncSentry Monitor`** (`Runtime/Monitor/SyncSentryMonitor.prefab`): Displays target GameObject owner (`[Local]`, `[Master]`), time & sequence of last sync, last & total bytes sent, serialization failures, `Networking.IsClogged` congestion events, receive latency (`ms`), and a last-5 event history log. Supports optional target monitoring via `monitoredTarget`.
- **`SyncedButton`** (`Runtime/Templates/SyncedButton.prefab`): Synced toggle button + press counter + visual state & text.
- **`SyncedDoor`** (`Runtime/Templates/SyncedDoor.prefab`): Smoothly animated hinged door with synced open/closed state, collider toggle, and instant snap for late joiners in `OnDeserialization` / `Start`.
- **`SyncedScoreboard`** (`Runtime/Templates/SyncedScoreboard.prefab`): Team A / Team B synced score tracker displaying last scorer.
- **`SyncedTurnSystem`** (`Runtime/Templates/SyncedTurnSystem.prefab`): Turn counter & active player tracker that automatically handles `OnPlayerLeft` to prevent stalled turns when the current turn owner leaves.

All runtime templates run identically on **PC** and **Android / Meta Quest**.

---

## Example World Sample

In **Window > Package Manager > SyncSentry > Samples**, click **Import** on **Example World** (`Samples~/ExampleWorld`).
It includes:
- `ExampleWorld.unity` with `SyncSentryMonitor` and all 4 synced templates pre-wired.
- `BrokenDemoScripts/` (`DemoSS001`–`DemoSS004`) so you can inspect and test SyncSentry's diff preview and auto-fix pipeline in `Tools > SyncSentry`.

---

## Static Analysis Limitations & Real Multiplayer Testing

Roslyn syntax analysis catches structural sync bugs early, but **static analysis cannot replace multi-client runtime testing**.

### What SyncSentry Static Analysis Does *Not* Verify
- **Cross-assembly semantic binding (`MSBuildWorkspace`):** Analysis operates on project C# syntax trees (`Assets/`) and resolved script inheritance rather than compiling a full external Unity MSBuild project; dynamic calls like `SetProgramVariable("name", val)` or string-based `SendCustomEvent` chains across untyped `UdonBehaviour` references are not traced.
- **Inspector-only sync overrides:** Classes without `[UdonBehaviourSyncMode(...)]` report `Any` mode; if an object's prefab/scene Inspector overrides sync mode to `None` or `Continuous`, SyncSentry treats the script conservatively based on code attributes.
- **Game-design authorization:** SyncSentry can detect missing `SetOwner` (`SS001`), but only you know whether *any* player should take ownership (`SetOwner`) or only the Master / holder / game referee.

### What Must Be Tested in Real Multiplayer (`Build & Test`)
- **Late Joiner synchronization:** Join with Client 2 after Client 1 has interacted with buttons, doors, and scoreboards.
- **Concurrent ownership races:** Have 2+ clients interact with the same object simultaneously.
- **Network congestion & packet loss:** Watch `SyncSentryMonitor` for `Networking.IsClogged`, serialization failures, and receive latency (`ms`).
- **Owner disconnect / Master handoff:** Leave the instance with Client 1 while holding ownership or an active turn.
- **Android / Quest builds:** Always run a Quest build & device test after validating PC networking.

See [Docs/TestingGuide.md](Docs/TestingGuide.md) for a step-by-step **Build & Test** checklist using 2–3 clients.

---

## Support & Contributions

If you run into any issue, have a question, or want to suggest a feature:
- Message me on Discord: **`.mauwii.`**
- Or open an [Issue](https://github.com/MauDevVR/SyncSentry/issues) / [Pull Request](https://github.com/MauDevVR/SyncSentry/pulls) directly on GitHub.

---

## License

MIT License — Copyright (c) 2026 [MauDevVR](https://github.com/MauDevVR). See [LICENSE](LICENSE).
