# ElasticBreath 状态机说明（当前实现）

> 本文档是**当前代码实际实现**（[`BreathEngine.cs`](../ElasticBreath.App/Services/BreathEngine.cs)）的单一事实源（SSOT）。产品愿景与演进状态见 [`DESIGN.md`](DESIGN.md)，分层架构见 [`ARCHITECTURE.md`](ARCHITECTURE.md)。

## 1. 状态定义

| 状态 | 含义 |
|---|---|
| `Idle` | 空闲待机态；未进入工作周期，监听持续输入准备进入工作。 |
| `Working` | 工作计时进行中；按时长划分 `Safe` / `Warning` / `Hard` 三档压力。 |
| `Resting` | 休息计时进行中；按时长划分 `Base` / `Elastic` / `Overtime` 三档压力。 |
| `Paused` | 受信手动暂停态；记录暂停前状态（`StateBeforePause`），冻结计时、隐藏悬浮层并阻断全部自动切换，仅响应手动操作或系统锁屏/休眠/会话断开。 |

## 2. 全局原则

- 所有阈值以秒计，来自 `ElasticBreathSettings` 并经 `Sanitize()` 校验；跨字段约束包括 `MaxWorkSeconds >= MinWorkSeconds`、`RestOvertimeSeconds >= DefaultRestSeconds`、`MinEffectiveRestSeconds <= RestOvertimeSeconds`、`AwayThresholdSeconds >= Max(MinEffectiveRestSeconds, AutoRestAfterIdleSeconds + 1)`。
- 计时基于单调时钟（`TimeProvider.GetTimestamp()`）推进，不受手动改系统时间或 NTP 校时干扰；若单次 Tick 实测步进超过 `30s`（如系统休眠/合盖唤醒未触发电源事件），视为离开并直接转入 `Idle`，防止休眠时长错误计入工作或休息。
- 自动检测由 `IInputMonitor` 每秒采样系统空闲时长，并经 `RemoteInputFilterService` 在远程桌面工具（ToDesk / RayLink / SunLogin / TeamViewer / AnyDesk / RustDesk）位于前台时抑制输入误判。
- 自动切换采用**软衰减活动探测**，不再设独立的自动切换倒计时（`PendingTransition` 已移除）：探测条件满足即刻完成切换，过程中短暂间断平滑回落，不会瞬时清零。
- 每次跨自然日（过午夜）时重置今日累计（`TotalWorkingToday`、`TotalRestingToday`），不影响当前周期状态。

## 3. 详细转换规则

### 3.1 `Idle`（空闲）

- **手动操作**：
  - 点击“开始工作” → `Working`（工作计时从 `0` 开始）。
  - 点击“开始休息” → `Resting`（休息计时从 `0` 开始）。
  - 点击“暂停监测” → `Paused`（`StateBeforePause = Idle`，适用于看视频/演示期间阻止自动开始工作）。
- **自动进入工作（软衰减探测）**：
  - 当远程控制过滤未生效且 `IdleDuration <= SmartDetectGapThreshold` 时，活动探测累积 `+delta`；超过空隙时按 `-delta` 平滑衰减至 `0`；远程控制前台时立即归 `0`。
  - 探测累计达到 `IdleToWorkDetectSeconds`（默认 `4s`）→ 立即进入 `Working`，工作计时起点回溯为已探测时长（计入周期与今日工作累计）。

### 3.2 `Working`（工作）

- **手动操作**：
  - 点击“开始休息”或左上角悬停触发 → `Resting`（记录休息前工作时长 `_workingCycleElapsedBeforeRest` 用于短休合并判定，休息计时从 `0` 开始）。
  - 点击“暂停” → `Paused`（`StateBeforePause = Working`，保留工作周期进度）。
  - 点击“停止” → `Idle`（清零周期计时）。
- **自动转入休息（时间守恒回溯）**：
  - 持续无操作达到 `AutoRestAfterIdleSeconds`（默认 `30s`）→ 立即进入 `Resting`。
  - 为保持工作与休息时间守恒不重复统计：将这段静置时长 `backdate = min(AutoRestAfterIdleThreshold, WorkingCycleElapsed)` 从 `_workingCycleElapsedBeforeRest` 与 `TotalWorkingToday` 中扣减，并将休息起点设为 `backdate` 同时计入 `TotalRestingToday`。
- **离开转空闲**：
  - 若在工作状态下直接观测到 `IdleDuration >= AwayThreshold`（例如调小离开阈值或长间隔恢复）→ 立即进入 `Idle` 并清零周期计时。

### 3.3 `Resting`（休息）

- **手动操作**：
  - 点击“开始工作”或左上角悬停触发 → `Working`（应用下述有效/无效休息判定）。
  - 点击“暂停” → `Paused`（`StateBeforePause = Resting`），**并将本次休息视作已有效结束**（清零 `_workingCycleElapsedBeforeRest`），以便后续切回工作从 `0` 重新计时。
  - 点击“停止” → `Idle`（清零周期计时）。
- **有效 / 无效休息判定（防短休刷零）**：
  - 若本次休息未被标记为有效且 `RestingCycleElapsed < MinEffectiveRestSeconds`（默认 `3` 分钟）：判定为**无效短休**，`WorkingCycleElapsed = 休息前工时 + 本次休息时长`。
  - 否则判定为**有效休息**：`WorkingCycleElapsed` 重置为 `0`。
- **自动返回工作（软衰减探测）**：
  - 采用与 `Idle → Working` 一致的软衰减探测：持续活跃累积 `+delta`，超过 `SmartDetectGapThreshold` 按 `-delta` 回落，远程控制前台归 `0`。
  - 探测累计达到 `RestToWorkDetectSeconds`（默认 `10s`）→ 立即进入 `Working`（若为有效休息，新工作起点设为 `RestToWorkDetectThreshold` 并补计今日工作时长；若为无效短休，沿用短休合并工时）。
- **离开转空闲**：
  - 持续无操作达到 `AwayThresholdSeconds`（默认 `10` 分钟）→ 立即进入 `Idle` 并清零周期计时（保留今日累计）。

### 3.4 `Paused`（受信手动暂停）

- 进入后冻结全部计时、清空探测进度并阻断所有自动状态转换，无任何悬浮提醒。
- 点击主操作“继续工作 / 继续休息 / 恢复监测” → 回到 `StateBeforePause` 对应状态并延续原周期计时。
- 点击其他状态按钮（“开始工作”/“开始休息”/“停止”）→ 直接切入对应目标状态。
- 系统锁屏、休眠或远程会话断开 → 强制进入 `Idle`（清零周期计时，保留今日累计）。

## 4. 系统会话与电源事件

`SessionMonitor` 同时订阅 `SystemEvents.SessionSwitch` 与 `SystemEvents.PowerModeChanged`：

- **`SessionLock` / `RemoteDisconnect` / `ConsoleDisconnect` / `PowerSuspend`**：立即进入 `Idle`，清零当前周期计时与探测进度，**保留今日累计**。
- **`SessionUnlock` / `RemoteConnect` / `ConsoleConnect` / `PowerResume`**：清除锁屏标志并保持 `Idle`，待用户实际操作后按自动检测自然流转。

## 5. 左上角悬停触发规则

- 仅主控屏**左上角**（`18px` 物理像素热区，严格校验上下界以防左侧/上方副屏负坐标误触）参与触发，仅在 `Working` / `Resting` 且未被全屏隐身抑制时生效。
- 250ms 轮询先调用 `CornerTriggerService.TryTrigger` 再读取 `GetHoverProgress`，消除进入/离开的 1 拍视觉滞后。
- 停留达 `CornerHoverSeconds`（默认 `1.5s`）即刻在 `Working` ↔ `Resting` 间切换，并弹出轻量滑入 Toast 反馈；切换后指示圆保持绿色，须移出热区才重新解锁下一次触发。

## 6. 视觉压力档位与显示控制

- `Working`：
  - `Safe`：无边缘光晕；仅在同时开启“工作时显示顶部进度条”与“工作安全期也显示”时绘制鼠尾草绿细进度条。
  - `Warning`：暖橙色 3s 呼吸光晕。
  - `Hard`：警示红 1s 快速呼吸光晕，边缘厚度随超时长在 120s 内线性增至配置上限。
- `Resting`：
  - **默认关闭休息期绿色边缘光晕**（`EnableRestEdgeGlow = false`），不打扰休息与归来。
  - 若用户在设置中手动开启 `EnableRestEdgeGlow = true`，则显示 `Base`（3s 绿呼吸）/ `Elastic`（1.8s 亮绿呼吸）/ `Overtime`（1s 亮绿闪烁且渐宽）；且一旦检测到归来活动探测（`DetectionProbe != null`），首秒立即隐藏休息绿晕。
  - 顶部进度条由 `EnableTopProgressBarInRest` 独立控制（默认关闭），开启后绘制柔和青绿色细条，不受光晕脉动影响。
- `Idle` / `Paused`：隐藏悬浮层并释放 DIB 内存与定时器。

> 历史注记：推迟（Postpone）、声音提醒、全屏任务栏闪烁回退与自动切换倒计时均已彻底移除，详见 [`CHANGELOG.md`](../CHANGELOG.md)。
