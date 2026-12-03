[English](README.md) | [Español](README.es.md) | 日本語 | [Français](README.fr.md) | [한국어](README.ko.md) | [简体中文](README.zh.md)

# SyncSentry

**SyncSentry** (`dev.maudevvr.syncsentry`) は、Roslyn 構文解析を用いて UdonSharp 特有のネットワーキング・同期バグを検出し、解説し、安全に自動修正する MIT ライセンスのオープンソース VRChat UPM/VPM パッケージです。ワールド内リアルタイム診断モニターや、すぐに使える同期テンプレートも同梱しています。

**VRChat Worlds SDK (`com.vrchat.worlds >= 3.7.0`)** / **Unity 2022.3.22f1**（PC および Android / Meta Quest）向けに設計されています。

---

## 主な機能

- **Roslyn AST 解析（DLL 競合なし）:** `com.vrchat.worlds` に同梱されている Roslyn アセンブリ（`Editor` 専用）を再利用し、プロジェクト内のスクリプト継承、`[UdonSynced]`、`[UdonBehaviourSyncMode]`、`[FieldChangeCallback]`（`nameof(...)` 含む）を解決します。
- **7 つのネットワーク＆シーンルール（`SS001`–`SS007`）:** オーナー権限チェック/移譲漏れ、`RequestSerialization()` 呼び出し忘れ、`OnDeserialization()` の未処理、`Update`/`LateUpdate`/`FixedUpdate` 内の無制御なネットワーク送信、`Continuous` モードでの非対応型（配列・文字列）、無効な `SendCustomNetworkEvent` 呼び出し先、コードとシーン上の `SyncMethod` の不一致を検出します。
- **ロールバック対応の安全な AST 自動修正:**
  - ファイルを書き換える前に必ず統一差分（Unified Diff）プレビュー（`DiffConfirmDialog`）を表示します。
  - 変更前のバックアップを `Library/SyncSentry/Backups` に自動保存し、ワンクリックで復元できます。
  - 修正適用後に C# コンパイルと `UdonSharpCompilerV1.CompileSync` の両方を検証し、**コンパイルに失敗した場合は自動的にロールバック**します。
- **エディターウィンドウ（`Tools > SyncSentry`）:** 6 言語（`EN`/`ES`/`JA`/`FR`/`KO`/`ZH`）対応のレスポンシブ UI、ルール（`SS001`–`SS006`）・重要度・検索語での絞り込み、シーン Sync Budget（`Continuous` 約 200 B 上限）の確認、1 クリックでの `SS007` 修復、非ブロッキングのビルド前チェック（`SyncSentryPreBuildCheck`）、安全な修正の一括適用、JSON / Markdown レポート出力に対応。
- **ワールド内モニター（`SyncSentryMonitor`）:** 現在のオーナー、最終同期時刻・シーケンス番号、送信バイト数、シリアライズ失敗回数、`Networking.IsClogged` 輻輳検知、受信レイテンシ（`ms`）、直近 5 件のイベント履歴を表示するワールド空間パネル。
- **4 つの同期テンプレート（`GameObject > SyncSentry`）:** `SyncedButton`、`SyncedDoor`、`SyncedScoreboard`、`SyncedTurnSystem` — すべて `Manual` 同期で SyncSentry 警告ゼロ、ビルド済みプレハブ付き。

---

## 動作要件

- Unity `2022.3.22f1`（VRChat 推奨バージョン）
- VRChat Worlds SDK (`com.vrchat.worlds >= 3.7.0`、UdonSharp 同梱)

---

## インストール

### 方法 A — VRChat Creator Companion (VPM)
1. **VRChat Creator Companion > Settings > Packages > Add Repository** を開きます。
2. 以下のリポジトリ URL を追加します:
   ```text
   https://maudevvr.github.io/SyncSentry/index.json
   ```
3. World プロジェクトの **Manage Project** を開き、**SyncSentry**（`dev.maudevvr.syncsentry`）を追加します。

### 方法 B — Unity Package Manager (Git URL)
1. Unity で **Window > Package Manager > `+` > Add package from git URL...** を開きます。
2. 以下の URL を入力します:
   ```text
   https://github.com/MauDevVR/SyncSentry.git
   ```

---

## クイックスタート

1. Unity 上部メニューから **`Tools > SyncSentry`** を開きます。
2. **解析（Analyze / Analizar）** ボタンをクリックして、`Assets/` 内のすべての UdonSharp スクリプトをスキャンします。
3. ルール（`SS001`–`SS006`）、重要度（`Info`、`Warning`、`Error`）、または検索テキストでフィルタリングします。
4. 各検出項目に対して:
   - 統一差分プレビューを確認してから **修正（Fix）** をクリックして個別に適用します。
   - または **安全な修正をすべて適用**（一括適用）で、`Safe` 判定の項目のみをまとめて修正します（各ファイルごとにバックアップ＋コンパイル検証を実施）。
5. **JSON エクスポート** / **Markdown エクスポート** で監査レポートを保存でき、バックアップタブから以前の状態をワンクリックで復元できます。

---

## ルール一覧（`SS001`–`SS007`）

| ルール | 重要度 | 自動修正の安全性 | 検出内容 | AST 自動修正の変換内容 |
| :--- | :--- | :--- | :--- | :--- |
| **`SS001`** | Warning | `RequiresApproval` *（フレームループや曖昧なフローでは `Manual`）* | `Networking.IsOwner` チェックや `Networking.SetOwner` なしで `[UdonSynced]` 変数を書き換える処理。非オーナーの変更はリモートクライアント上で黙って上書きされます。 | 書き込み前に `if (!Networking.IsOwner(gameObject)) { Networking.SetOwner(Networking.LocalPlayer, gameObject); }` を挿入（Master や Pickup 所持者のみがオーナーであるべき場合は適用しないでください）。 |
| **`SS002`** | Warning *（Manual）* / Info *（Any）* | `Safe` *（Manual モード）* / `RequiresApproval` *（Any）* / `Manual` *（ループ・曖昧なフロー）* | `BehaviourSyncMode.Manual`（または属性未指定 `Any`）で `[UdonSynced]` 変数を変更しているにもかかわらず `RequestSerialization()` を呼んでいない処理。 | 同期変数の書き込み後、および dirty 状態のまま抜ける早期 `return` 経路の前に `RequestSerialization();` を挿入。 |
| **`SS003`** | Warning | `RequiresApproval` *（式形式 `=>` の `OnDeserialization` は `Manual`）* | `[UdonSynced]` 変数を宣言しているのに `OnDeserialization()`（または `[FieldChangeCallback]`）で読み取り・反映していない状態。Late Joiner やリモートクライアントの表示が古いままになります。 | 既存の見た目更新ヘルパーを呼び出すか `ApplySyncedState()` を生成して `OnDeserialization()` を作成・更新。 |
| **`SS004`** | Warning | `RequiresApproval` *（曖昧なフローでは `Manual`）* | `Update`、`LateUpdate`、`FixedUpdate` 内でタイマーや値変化ガードなしに `RequestSerialization()` や `SendCustomNetworkEvent(...)` を呼んでいる処理。 | 最小間隔 `0.2s` のスロットリング（`Time.time >= _syncSentryNextSendTime`）を挿入して送信頻度を抑制。 |
| **`SS005`** | Error *（配列）* / Warning *（文字列）* | `RequiresApproval` *（継承時は `Manual`）* | `BehaviourSyncMode.Continuous`（約 200 B 上限、配列非対応）で `[UdonSynced]` 配列や重い `string` / `VRCUrl` を使用している状態。 | `[UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]` を `BehaviourSyncMode.Manual` に変更。 |
| **`SS006`** | Error | `Safe` *（自クラスの非 public）* / `Manual` *（存在しない / `_` 始まり）* | `SendCustomNetworkEvent(...)` が `private`、存在しない、または `_` で始まるメソッドを指定している状態（VRChat が黙って無視します）。 | 自クラス内の非公開ターゲットメソッドを `public` に昇格。 |
| **`SS007`** | Warning | シーンタブで 1 クリック修正 | C# 側の `[UdonBehaviourSyncMode]` とシーン/プレハブ上の `UdonBehaviour` の `SyncMethod` 設定の不一致。 | Undo 対応でシーン/プレハブ側の `SyncMethod` を C# に合わせて更新。 |

さらに **シーン（Scene）** タブではオブジェクトごとの `[UdonSynced]` バイト予算（`Continuous` 約 `200 B` 上限）を見積もり、エディター UI は **6 言語**（`EN`、`ES`、`JA`、`FR`、`KO`、`ZH`）に対応、`SyncSentryMonitor` は直近 **5 件**のオーナー/送受信イベント履歴を記録し、`SyncSentryPreBuildCheck` はビルド前に非ブロッキングの概要ログを出力します。

> **ヒント:** `[UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]` が付いたスクリプトでは、VRChat が自動で継続変数をシリアライズするため `SS002` は発生しません。

---

## 特定の警告を抑制する

意図的な設計（例: オーナーを移譲しない Master 専用オブジェクト）の場合は、1 行 C# コメントでルールを抑制できます:

```csharp
// syncsentry-disable-next-line SS001 -- Master のみがこの変数を更新する
_masterScore++;

_counter++; // syncsentry-disable-line SS002 -- バッチ呼び出し元がまとめて送信する

// syncsentry-disable SS003
// ... 別コンポーネント側で同期反映を処理 ...
// syncsentry-restore SS003
```

対象ルールはスペースまたはカンマ区切りで複数指定でき（`ALL` も可）、`--` の後に任意の理由を記載できます。

---

## ワールド内モニター＆同期テンプレート

Unity メニュー **`GameObject > SyncSentry`** からシーンに配置できます:

- **`SyncSentry Monitor`**（`Runtime/Monitor/SyncSentryMonitor.prefab`）: 対象 GameObject のオーナー（`[Local]`、`[Master]`）、最終同期時刻・シーケンス番号、直近および累計送信バイト数、シリアライズ失敗数、`Networking.IsClogged` 輻輳回数、受信レイテンシ（`ms`）、直近 5 件のイベント履歴を表示します。`monitoredTarget` で監視対象を指定可能です。
- **`SyncedButton`**（`Runtime/Templates/SyncedButton.prefab`）: ON/OFF 状態・押下回数・ワールド内テキスト表示を備えた同期ボタン。
- **`SyncedDoor`**（`Runtime/Templates/SyncedDoor.prefab`）: 開閉状態・コライダー切り替え・`OnDeserialization` / `Start` での Late Joiner 向け即時反映を備えた滑らかな同期ドア。
- **`SyncedScoreboard`**（`Runtime/Templates/SyncedScoreboard.prefab`）: 最後の得点者も表示する Team A / Team B 同期スコアボード。
- **`SyncedTurnSystem`**（`Runtime/Templates/SyncedTurnSystem.prefab`）: ターンオーナーが退室した際に `OnPlayerLeft` で自動復帰し、進行停止を防ぐターン管理システム。

すべてのランタイムテンプレートは **PC** と **Android / Meta Quest** の両方で同一に動作します。

---

## Example World サンプル

**Window > Package Manager > SyncSentry > Samples** から **Example World**（`Samples~/ExampleWorld`）の **Import** をクリックしてください。
同梱内容:
- `ExampleWorld.unity`: `SyncSentryMonitor` と 4 つの同期テンプレートが接続済みのサンプルシーン。
- `BrokenDemoScripts/`（`DemoSS001`–`DemoSS004`）: `Tools > SyncSentry` で検出・差分プレビュー・自動修正を試せるデモ用不具合スクリプト。

---

## 静的解析の限界と実機マルチプレイヤーテスト

Roslyn 構文解析は構造的な同期バグを早期に検出しますが、**複数クライアントによる実機ランタイムテストの代わりにはなりません**。

### SyncSentry の静的解析で検証できないこと
- **`MSBuildWorkspace` 相当のクロスアセンブリ意味解析:** 解析対象は `Assets/` 内の C# 構文木と継承関係であり、外部 Unity MSBuild プロジェクト全体の完全コンパイルは行いません。`SetProgramVariable("name", val)` のような動的呼び出しや、型のない `UdonBehaviour` 参照を介した文字列ベースの `SendCustomEvent` 連鎖は追跡されません。
- **Inspector のみでの同期モード上書き:** `[UdonBehaviourSyncMode(...)]` がないクラスは `Any` として扱われます。プレハブやシーンの Inspector 上でのみ `None` または `Continuous` に変更している場合、スクリプトの属性に基づいて保守的に解析します（シーンタブの `SS007` チェックで確認可能です）。
- **ゲームデザインの権限ルール:** `SS001` は `SetOwner` の欠如を検出できますが、*誰でも*オーナー権を取ってよいか、あるいは Master / 所持者 / 審判のみが変更すべきかは開発者自身の設計判断に依存します。

### 実マルチプレイヤー環境（`Build & Test`）で必ずテストすべき項目
- **Late Joiner 同期:** Client 1 がボタン・ドア・スコアボードを操作した後に Client 2 で合流し、状態が一致するか確認する。
- **同時オーナー奪い合い（レースコンディション）:** 2 人以上のクライアントで同じオブジェクトを同時に操作する。
- **ネットワーク輻輳・パケットロス:** `SyncSentryMonitor` で `Networking.IsClogged`、シリアライズ失敗回数、受信レイテンシ（`ms`）を観察する。
- **オーナー退室 / Master 引き継ぎ:** オーナー権や現在のターンを保持したまま Client 1 がインスタンスから抜ける。
- **Android / Quest ビルド:** PC でのネットワーク動作検証後、必ず Quest ビルドと実機テストを実施する。

2〜3 クライアントを使った **Build & Test** の手順チェックリストは [Docs/TestingGuide.md](Docs/TestingGuide.md)（英語）を参照してください（同じチェックリストはエディター UI 内で日本語表示できます）。

---

## サポート・貢献

不具合の報告、質問、機能リクエストがある場合は、お気軽にご連絡ください:
- Discord でメッセージを送る: **`.mauwii.`**
- または GitHub で直接 [Issue](https://github.com/MauDevVR/SyncSentry/issues) / [Pull Request](https://github.com/MauDevVR/SyncSentry/pulls) を作成してください。

---

## ライセンス

MIT License — Copyright (c) 2026 [MauDevVR](https://github.com/MauDevVR). 詳細は [LICENSE](LICENSE) を参照してください。
