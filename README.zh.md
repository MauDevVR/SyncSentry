[English](README.md) | [Español](README.es.md) | [日本語](README.ja.md) | [Français](README.fr.md) | [한국어](README.ko.md) | 简体中文

# SyncSentry

**SyncSentry** (`dev.maudevvr.syncsentry`) 是一款基于 MIT 协议的开源 VRChat UPM/VPM 工具包，利用 Roslyn 语法树分析自动检测、解释并安全修复常见的 UdonSharp 网络与同步错误，同时内置场景内实时诊断监视器与开箱即用的同步模板。

专为 **Unity 2022.3.22f1**（PC 及 Android / Meta Quest）上的 **VRChat Worlds SDK (`com.vrchat.worlds >= 3.7.0`)** 打造。

---

## 核心特性

- **Roslyn AST 分析器（零 DLL 冲突）：** 复用 `com.vrchat.worlds` 自带的 Roslyn 编译器程序集（仅限 `Editor`），支持解析脚本继承关系、`[UdonSynced]`、`[UdonBehaviourSyncMode]` 以及 `[FieldChangeCallback]`（含 `nameof(...)`）。
- **7 条网络与场景规则（`SS001`–`SS007`）：** 检测缺少所有权检查/转移、遗漏 `RequestSerialization()`、未处理 `OnDeserialization()`、在 `Update`/`LateUpdate`/`FixedUpdate` 中无节流发送网络请求、`Continuous` 模式下不支持的同步类型（数组/字符串）、无效的 `SendCustomNetworkEvent` 目标以及代码与场景 `SyncMethod` 不一致等问题。
- **支持回滚的安全 AST 自动修复：**
  - 修改任何文件前始终弹出统一 Diff 预览确认框（`DiffConfirmDialog`）。
  - 自动在 `Library/SyncSentry/Backups` 创建备份，支持一键还原。
  - 每次修复后均校验 C# 编译与 `UdonSharpCompilerV1.CompileSync`——**一旦编译失败立即自动回滚**。
- **编辑器窗口（`Tools > SyncSentry`）：** 支持 6 种语言（`EN`/`ES`/`JA`/`FR`/`KO`/`ZH`）的响应式界面；按规则（`SS001`–`SS006`）、严重程度和关键词过滤；场景 Sync Budget 字节预算估算（`Continuous` ~200 B 限制）及 `SS007` 一键修复；非阻塞构建前检查（`SyncSentryPreBuildCheck`）；安全项一键批量修复及 JSON / Markdown 报告导出。
- **世界内监视器（`SyncSentryMonitor`）：** 在世界中实时显示目标对象当前所有者、上次同步时间与序号、发送字节数、序列化失败次数、`Networking.IsClogged` 拥塞状态、接收延迟（`ms`）以及最近 5 条事件历史记录。
- **4 个同步预制体模板（`GameObject > SyncSentry`）：** `SyncedButton`、`SyncedDoor`、`SyncedScoreboard` 和 `SyncedTurnSystem` —— 全部采用 `Manual` 手动同步，零 SyncSentry 警告，附带已编译预制体。

---

## 环境要求

- Unity `2022.3.22f1`（VRChat 推荐版本）
- VRChat Worlds SDK (`com.vrchat.worlds >= 3.7.0`，含 UdonSharp)

---

## 安装方式

### 方式 A — VRChat Creator Companion (VPM)
1. 打开 **VRChat Creator Companion > Settings > Packages > Add Repository**。
2. 添加仓库地址：
   ```text
   https://maudevvr.github.io/SyncSentry/index.json
   ```
3. 在你的 World 项目中点击 **Manage Project**，添加 **SyncSentry**（`dev.maudevvr.syncsentry`）。

### 方式 B — Unity Package Manager (Git URL)
1. 在 Unity 中打开 **Window > Package Manager > `+` > Add package from git URL...**。
2. 输入：
   ```text
   https://github.com/MauDevVR/SyncSentry.git
   ```

---

## 快速上手

1. 在 Unity 中打开 **`Tools > SyncSentry`**。
2. 点击 **分析（Analyze）** 扫描 `Assets/` 下的所有 UdonSharp 脚本。
3. 按规则（`SS001`–`SS006`）、严重程度（`Info`、`Warning`、`Error`）或关键字筛选结果。
4. 处理检测到的问题：
   - 预览统一 Diff 后点击 **修复（Fix）** 单独确认并应用。
   - 或点击 **批量修复所有安全项**，仅自动应用标记为 `Safe` 的修复（逐文件备份并验证编译）。
5. 点击 **导出 JSON** / **导出 Markdown** 保存审计报告，或在备份标签页中一键恢复之前的文件状态。

---

## 规则参考（`SS001`–`SS007`）

| 规则 | 严重程度 | 自动修复安全性 | 检测内容 | AST 自动修复转换 |
| :--- | :--- | :--- | :--- | :--- |
| **`SS001`** | Warning | `RequiresApproval` *（帧循环/歧义流程为 `Manual`）* | 未检查 `Networking.IsOwner` 或调用 `Networking.SetOwner` 就直接修改 `[UdonSynced]` 变量。非所有者玩家的修改会在远端被静默覆盖。 | 在写入前插入 `if (!Networking.IsOwner(gameObject)) { Networking.SetOwner(Networking.LocalPlayer, gameObject); }`（若仅允许房主 Master 或手持者拥有，请勿应用）。 |
| **`SS002`** | Warning *（Manual）* / Info *（Any）* | `Safe` *（Manual 模式）* / `RequiresApproval` *（Any）* / `Manual` *（帧循环/歧义流程）* | 在 `BehaviourSyncMode.Manual`（或未标注属性的 `Any`）模式下修改了 `[UdonSynced]` 字段，却未调用 `RequestSerialization()`。 | 在同步变量写入之后及带有脏数据的提前 `return` 路径之前插入 `RequestSerialization();`。 |
| **`SS003`** | Warning | `RequiresApproval` *（表达式体 `=>` 的 `OnDeserialization` 为 `Manual`）* | 声明了 `[UdonSynced]` 字段，但未在 `OnDeserialization()`（或 `[FieldChangeCallback]`）中读取并更新视觉状态，导致后进玩家和远端画面不同步。 | 生成或更新 `OnDeserialization()`，调用已有视觉刷新辅助方法或生成 `ApplySyncedState()`。 |
| **`SS004`** | Warning | `RequiresApproval` *（歧义流程为 `Manual`）* | 在 `Update`、`LateUpdate` 或 `FixedUpdate` 中未加计时器/间隔或数值变化守卫就调用 `RequestSerialization()` 或 `SendCustomNetworkEvent(...)`。 | 添加最小 `0.2s` 间隔限流（`Time.time >= _syncSentryNextSendTime`）。 |
| **`SS005`** | Error *（数组）* / Warning *（字符串）* | `RequiresApproval` *（继承时为 `Manual`）* | 在 `BehaviourSyncMode.Continuous`（约 200 B 限制，不支持数组）下使用 `[UdonSynced]` 数组或较重的 `string`/`VRCUrl` 字段。 | 将 `[UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]` 切换为 `BehaviourSyncMode.Manual`。 |
| **`SS006`** | Error | `Safe` *（自身非 public）* / `Manual` *（不存在 / `_` 开头）* | `SendCustomNetworkEvent(...)` 指向 `private`、不存在或以 `_` 开头的方法（VRChat 会静默忽略）。 | 将自身非公开目标方法提升为 `public`。 |
| **`SS007`** | Warning | `场景` 标签页一键修复 | C# 代码中的 `[UdonBehaviourSyncMode]` 与场景/预制体 `UdonBehaviour` 上配置的 `SyncMethod` 冲突。 | 在支持 Undo 的前提下更新场景/预制体的 `SyncMethod` 以匹配 C# 代码。 |

此外，**场景（Scene）** 标签页会估算每个对象的 `[UdonSynced]` 字节预算（`Continuous` 约 `200 B` 限制）；编辑器界面支持 **6 种语言**（`EN`、`ES`、`JA`、`FR`、`KO`、`ZH`）；`SyncSentryMonitor` 记录最近 **5 条**所有权/收发事件；`SyncSentryPreBuildCheck` 在构建前输出非阻塞汇总提示。

> **提示：** 使用 `[UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]` 的脚本不会触发 `SS002`，因为 VRChat 会自动持续序列化其同步变量。

---

## 抑制特定警告

当某种写法属于刻意设计（例如仅限房主 Master 修改、不应转移所有权的对象）时，可通过标准单行 C# 注释屏蔽警告：

```csharp
// syncsentry-disable-next-line SS001 -- 仅允许实例 Master 修改此字段
_masterScore++;

_counter++; // syncsentry-disable-line SS002 -- 由批量调用方统一触发序列化

// syncsentry-disable SS003
// ... 跨多行的自定义同步刷新逻辑 ...
// syncsentry-restore SS003
```

支持用空格或逗号分隔多个规则 ID（或使用 `ALL`），并在 `--` 后附带可选说明。

---

## 世界监视器与同步模板

通过 **`GameObject > SyncSentry`** 菜单即可在场景中创建预制体：

- **`SyncSentry Monitor`** (`Runtime/Monitor/SyncSentryMonitor.prefab`)：显示目标对象的所有者（`[Local]`、`[Master]`）、上次同步时间与序号、单次及累计发送字节数、序列化失败次数、`Networking.IsClogged` 拥塞事件、接收延迟（`ms`）及最近 5 条事件历史。可通过 `monitoredTarget` 指定监视对象。
- **`SyncedButton`** (`Runtime/Templates/SyncedButton.prefab`)：带按压计数与世界内文本显示的同步开关按钮。
- **`SyncedDoor`** (`Runtime/Templates/SyncedDoor.prefab`)：平滑旋转门，支持同步开关状态、碰撞体切换以及在 `OnDeserialization` / `Start` 中为 Late Joiner 即时对齐状态。
- **`SyncedScoreboard`** (`Runtime/Templates/SyncedScoreboard.prefab`)：显示 Team A / Team B 比分与最后得分者的同步记分板。
- **`SyncedTurnSystem`** (`Runtime/Templates/SyncedTurnSystem.prefab`)：自动处理 `OnPlayerLeft` 的回合制系统，防止当前回合玩家离开导致流程卡死。

所有运行时模板在 **PC** 和 **Android / Meta Quest** 上表现完全一致。

---

## Example World 示例场景

在 **Window > Package Manager > SyncSentry > Samples** 中点击 **Example World** (`Samples~/ExampleWorld`) 的 **Import**。
其中包含：
- `ExampleWorld.unity`：已预先连接好 `SyncSentryMonitor` 和全部 4 个同步模板的示例场景。
- `BrokenDemoScripts/` (`DemoSS001`–`DemoSS004`)：用于测试 `Tools > SyncSentry` 检测、Diff 预览与自动修复流水线的故障示例脚本。

---

## 静态分析的局限性与真实联机测试

Roslyn 语法分析能够尽早发现结构性同步隐患，但**静态分析无法替代多客户端真实联机测试**。

### SyncSentry 静态分析*不会*验证的内容
- **跨程序集语义绑定（`MSBuildWorkspace`）：** 分析基于 `Assets/` 下的 C# 语法树和已解析的脚本继承链，而非编译完整外部 Unity MSBuild 工程；诸如 `SetProgramVariable("name", val)` 的动态调用或通过无类型 `UdonBehaviour` 引用的字符串 `SendCustomEvent` 调用链不会被追踪。
- **仅在 Inspector 中覆盖的同步模式：** 未标注 `[UdonBehaviourSyncMode(...)]` 的类按 `Any` 处理；若仅在预制体或场景 Inspector 中将其覆写为 `None` 或 `Continuous`，分析器仍会依据代码属性采取保守策略（可在场景标签页通过 `SS007` 检查）。
- **玩法权限逻辑：** SyncSentry 能发现缺少 `SetOwner`（`SS001`），但只有你自己知道究竟应该允许*任意玩家*获取所有权，还是仅限 Master / 持有者 / 裁判修改。

### 必须在真实联机（`Build & Test`）中测试的项目
- **Late Joiner 同步：** Client 1 操作过按钮、门和记分板后，再用 Client 2 加入实例验证状态。
- **并发所有权竞争：** 让 2 个及以上客户端同时交互同一个物体。
- **网络拥塞与丢包：** 在 `SyncSentryMonitor` 中观察 `Networking.IsClogged`、序列化失败次数和接收延迟（`ms`）。
- **所有者掉线 / Master 移交：** 让 Client 1 在持有所有权或处于当前回合时退出实例。
- **Android / Quest 构建：** 在 PC 网络验证通过后，务必进行 Quest 打包与真机测试。

使用 2–3 个客户端进行 **Build & Test** 的分步检查清单请参阅 [Docs/TestingGuide.md](Docs/TestingGuide.md)（英文）；编辑器 UI 内已内置完整的简体中文交互式检查清单。

---

## 支持与贡献

如果你遇到任何问题、有疑问或想提出功能建议：
- 在 Discord 上私信联系：**`.mauwii.`**
- 或直接在 GitHub 上提交 [Issue](https://github.com/MauDevVR/SyncSentry/issues) / [Pull Request](https://github.com/MauDevVR/SyncSentry/pulls)。

---

## 许可证

MIT License — Copyright (c) 2026 [MauDevVR](https://github.com/MauDevVR)。详见 [LICENSE](LICENSE)。
