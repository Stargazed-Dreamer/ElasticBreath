# ElasticBreath 状态机说明（当前实现）

> 本文档是**当前代码实际实现**（[`BreathEngine.cs`](../ElasticBreath.App/Services/BreathEngine.cs)）的单一事实源（SSOT）。产品愿景与后续重构目标见 [`DESIGN.md`](DESIGN.md)，分层架构见 [`ARCHITECTURE.md`](ARCHITECTURE.md)。

> [!NOTE]
> **下一阶段重构说明**：根据 [`DESIGN.md`](DESIGN.md) 的最新产品决策，当前实现中残余的“待处理切换倒计时（`PendingTransition`）”与“离开判定（`AwayThresholdSeconds`）”将在下一阶段深度审查后收敛为：**移除自动切换倒计时、离开统一转空闲（`Idle`）**。下文如实记录**当前已编译代码**的实际行为。

## 1. 状态定义

| 状态 | 含义 |
|---|---|
| `Idle` | 空闲，未进入工作周期。 |
| `Working` | 工作计时进行中；按时长划分 `Safe` / `Warning` / `Hard` 三档压力。 |
| `Resting` | 休息计时进行中；按时长划分 `Base` / `Elastic` / `Overtime` 三档压力。 |
| `Paused` | 暂停态；记住暂停前的状态（`StateBeforePause`），恢复时回到对应状态。 |

## 2. 全局原则

- 所有自动检测阈值均以秒计，来自设置并经 `ElasticBreathSettings.Sanitize()` 校验。
- 自动检测基于 `GetLastInputInfo`（由 `InputMonitor` 采样，每秒 1 次 Tick），并带远程控制前台进程过滤（ToDesk / RayLink / SunLogin / TeamViewer / AnyDesk / RustDesk）。
- 当前版本自动状态切换先进入待处理倒计时（`AutoTransitionCountdownSeconds`），期间若条件不再满足则自动取消切换。（注：右上角倒计时取消卡片已于 v1.0.0 移除，目前无浮窗取消入口，仅在主窗口显示倒计时文本。）
- 当 `SessionLocked` 或 `RemindersPaused` 为 `true` 时，暂停所有自动状态切换与探测。
- 跨自然日时重置今日累计（`TotalWorkingToday`、`TotalRestingToday`），不影响当前周期状态。

## 3. 详细转换规则（当前代码）

### Idle
- 手动点击“开始工作” → `Working`，工作计时从 `0` 开始。
- 连续活动（`IdleDuration <= SmartDetectGapThreshold`）累积达到 `IdleToWorkDetectSeconds` → 调度 `IdleToWorking` 倒计时。
- `IdleToWorking` 倒计时结束 → `Working`，工作计时起点设为 `IdleToWorkDetectThreshold`（检测时间计入工时）。
- 倒计时期间若 `IdleDuration > SmartDetectGapThreshold` → 倒计时取消，保持 `Idle`。

### Working
- 手动点击“开始休息”或左上角悬停触发 → `Resting`，保存当前工作时长用于后续有效性判定，休息计时从 `0` 开始。
- 无操作达到 `AutoRestAfterIdleSeconds` → 调度 `WorkingToResting` 倒计时；期间若恢复操作则取消；倒计时结束 → `Resting`，且休息计时起点设为 `AutoRestAfterIdleThreshold`（检测时间计入休息时长）。
- 手动点击“暂停” → `Paused`（`StateBeforePause = Working`）。
- 手动点击“停止” → `Idle`，清零周期计时。
- *现状注记*：`PendingTransitionKind.WorkingToPaused` 枚举分支在代码中从未被调度（属待清理的历史残留）。

### Paused
- 手动点击“继续”（对应暂停前状态）→ 回到 `Working` 或 `Resting`（延续原周期计时）；点击另一个状态的开始按钮则直接切换并重置计时。
- 在未暂停提醒（`!RemindersPaused`）时检测到活动（`IdleDuration <= SmartDetectGapThreshold`）→ 调度 `PausedToWorking` 倒计时；期间若停止活动则取消；倒计时结束 → `Working`（延续原工作周期计时，不清零）。
- 手动点击“停止” → `Idle`，清零周期计时。

### Resting
- 手动点击“开始工作”或左上角悬停触发 → `Working`：
  - 若本次休息未被标记为有效且 `RestingCycleElapsed < MinEffectiveRestSeconds`，判定为**无效休息**：`WorkingCycleElapsed = 休息前工时 + 本次休息时长`；
  - 否则判定为**有效休息**：`WorkingCycleElapsed` 重置为 `0`。
- 连续密集输入达到 `RestToWorkDetectSeconds` → 调度 `RestingToWorking` 倒计时；期间若密集输入中断则取消；倒计时结束 → `Working`（同样应用上述有效/无效休息规则，有效时工作计时起点设为 `RestToWorkDetectThreshold`）。
- 手动点击“暂停” → `Paused`（`StateBeforePause = Resting`，当前实现同时置 `_restWasEffective = true`）。
- 手动点击“停止” → `Idle`，清零周期计时。
- *现状注记*：当前代码中 `AwayThresholdSeconds` 仅在 `Resting` 下用于 `IdleDuration >= AwayThreshold` 时置 `_restWasEffective = true`（因 `Sanitize()` 强制 `AwayThresholdSeconds > RestOvertimeSeconds >= MinEffectiveRestSeconds`，实际已被短路；将在下一阶段重构为离开即转 `Idle`）。

## 4. 暂停提醒与会话事件

- **暂停提醒（`SetRemindersPaused(true)`）**：无论当前处于何种状态，均进入 `Paused` 并记录暂停前状态（`Working` / `Resting` / `Idle`），同时置 `RemindersPaused = true` 屏蔽自动恢复；调用 `SetRemindersPaused(false)` 时恢复至暂停前状态。
- **`SessionLock`（锁屏）**：强制进入 `Idle`，清零 `WorkingCycleElapsed`、`RestingCycleElapsed` 与空闲活动探测时长，清除待处理切换；**保留今日累计**。
- **`SessionUnlock`（解锁）**：清除锁屏标志并保持当前状态（`Idle`），后续按输入检测自然流转。

## 5. 左上角悬停触发规则

- 仅屏幕**左上角**参与触发（避开右上角关闭按钮、右下角显示桌面、左下角开始菜单），仅在 `Working` / `Resting` 状态下生效。
- 鼠标进入左上角后浮现半透明指示圆，停留达到 `CornerHoverSeconds`（默认 1.5 秒）后静默在 `Working` ↔ `Resting` 间切换。
- 触发后指示圆保持绿色，必须先移出左上角区域才允许下一次触发。

## 6. 视觉压力档位映射

- `Working`：`Safe`（无边缘光晕）→ `Warning`（橙色慢脉冲）→ `Hard`（红色快脉冲，边缘厚度随超限时长渐增至配置上限）。
- `Resting`：`Base`（绿色）→ `Elastic`（亮绿）→ `Overtime`（亮绿闪烁，边缘厚度随超时时长渐增至配置上限；后续将新增开关默认关闭闪烁）。
- `Idle` / `Paused`：无边缘光晕。

> 历史注记：推迟（Postpone）机制已于 v1.0.0 移除，详见 [`CHANGELOG.md`](../CHANGELOG.md)。
