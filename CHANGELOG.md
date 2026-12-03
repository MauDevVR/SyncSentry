# Changelog

All notable changes to SyncSentry are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.1.0] - 2026-12-02

### Added
- **Roslyn AST Analyzer & Type Index** (`SyncSentryAnalyzer`, `ProjectTypeIndex`, `CommentSuppressor`):
  - Reuses the Roslyn assemblies bundled with `com.vrchat.worlds` (`Editor`-only) to avoid DLL conflicts.
  - Supports inheritance across user scripts, `[UdonSynced]`, `[UdonBehaviourSyncMode]`, `[FieldChangeCallback]` (including `nameof(...)`), and inline comment suppressions (`// syncsentry-disable-next-line`, `disable-line`, `disable`, `restore`).
- **Networking Rules & AST Auto-Fixers (`SS001`–`SS007`)**:
  - `SS001`: Detects modifications to `[UdonSynced]` variables without `Networking.IsOwner` / `Networking.SetOwner` checks, with ownership transfer auto-fix (`RequiresApproval`, frame loops remain `Manual`).
  - `SS002`: Detects `[UdonSynced]` writes under `Manual` (or implicit `Any`) sync mode without `RequestSerialization()`, with control-flow-aware auto-fix (`Safe` in explicit `Manual`, `RequiresApproval` in `Any`, frame loops/ambiguous flows `Manual`).
  - `SS003`: Detects missing `OnDeserialization()` or unhandled `[UdonSynced]` fields, generating or updating `OnDeserialization()` / `ApplySyncedState()` (`RequiresApproval`).
  - `SS004`: Detects unguarded network sends (`RequestSerialization`, `SendCustomNetworkEvent`) inside `Update`/`LateUpdate`/`FixedUpdate`, offering a `0.2s` minimum-interval throttle auto-fix (`RequiresApproval`).
  - `SS005`: Detects arrays (`Error`) and `string`/`VRCUrl` (`Warning`) in `BehaviourSyncMode.Continuous`, with AST switch to `Manual` (`RequiresApproval`).
  - `SS006`: Detects `SendCustomNetworkEvent` pointing to private, missing, or `_`-prefixed methods, safely promoting own non-public targets to `public` (`Safe`).
  - `SS007`: Detects mismatches between `[UdonBehaviourSyncMode]` in code and `SyncMethod` in scene/prefabs (`SceneSyncValidator`), with 1-click Undo fix in the Scene tab.
- **Editor Cockpit (`Tools > SyncSentry`) & Pre-Build Check**:
  - Live 6-language responsive UI (`EN`, `ES`, `JA`, `FR`, `KO`, `ZH`), Sync Budget byte estimator per scene object (`SyncBudgetEstimator`), and non-blocking `SyncSentryPreBuildCheck` (`IProcessSceneWithReport`).
  - Filter by rule (`SS001`–`SS006`), severity, and text search.
  - Interactive unified diff confirmation modal (`DiffConfirmDialog`), single fix, and batch `"Arreglar todos los seguros"` action.
  - Pre-fix backups under `Library/SyncSentry/Backups` with one-click Undo, post-fix C# and `UdonSharpCompilerV1.CompileSync` verification with automatic rollback on failure, and JSON / Markdown report export.
- **Runtime Monitor & Synced Templates**:
  - `SyncSentryMonitor` (`SyncSentryMonitor.prefab`) showing owner, last sync timestamp/sequence, bytes sent, serialization failures, `Networking.IsClogged` congestion state, receive latency, and a 5-event history log.
  - Four production-ready templates with prefabs and `GameObject > SyncSentry` creation menus: `SyncedButton`, `SyncedDoor`, `SyncedScoreboard`, and `SyncedTurnSystem`.
- **Documentation & Sample**:
  - 6-language documentation (`README.md`, `README.es.md`, `README.ja.md`, `README.fr.md`, `README.ko.md`, `README.zh.md`) and multiplayer testing guide (`Docs/TestingGuide.md`).
  - Importable `Example World` sample (`Samples~/ExampleWorld`) containing `ExampleWorld.unity`, all prefabs wired together, and broken demo scripts (`SS001`–`SS004`).
