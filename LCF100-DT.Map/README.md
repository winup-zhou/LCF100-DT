# LCF100-DT MAP 与站台门接口

`LCF100-DT.Map.dll` 包含三部分：

1. 共享模型与接口：速度码表、车载显示与防护模型、驾驶室/钥匙接口与联锁规则（`LcfCabInterface`、
   `LcfCabInterlock`）、车载输入屏蔽规则（`LcfOnboardInputPolicy`）、PSD 模拟、只读/控制接口、
   输出屏蔽接口（`LcfOutputMaskInterface`）；
2. MAP 轨旁插件（`LcfMapPlugin`）：读取 BVE 速度码与车门、维护 PSD 状态、打信号补丁；
3. `LCF100-DT` 与 `LCF100-DT.VehicleExample` 引用的公共类型。

## 速度码

`Section.Begin` 索引唯一对应一种速度码，`A/B` 中 `A` 为当前闭塞最高安全速度、`B` 为下一闭塞目标速度：

| 索引 | 码 | 索引 | 码 |
| --- | --- | --- | --- |
| 9 | 0/0 | 14 | 38/37 |
| 10 | 20/0 | 15 | 59/37 |
| 11 | 28/19 | 16 | 59/58 |
| 12 | 28/27 | 17 | 74/58 |
| 13 | 38/27 | 18 | 74/73 |

0..8 与 19 以上无效。信号机外观由线路 `Signal.csv` 对索引的映射决定，MAP 不改写普通信号。

PSD 打开（`PsdInterface.IsOpen`）时，信号补丁把**站台所在闭塞与下一闭塞**的当前索引置为 9（0/0），
下一闭塞信号机按 0/0 映射显示红灯；PSD 完全关闭后恢复。

## 站台门模拟（对齐 CASCO 轨旁最新模型）

参考 CASCO 轨旁提交 `995cbc7`（车门开始关闭即启动关门延时）与 `e577861`
（开始动作延迟 + 动作时长、`IsMoving`、`TargetOpen`、`IsOpen` 未完全关闭语义）。

**停准前提（强制）**：只有车辆**停准**——位于当前车站停车点 ±`stopwindow`（默认 1.0 m）内、
速度 ≤ `stoppedspeed`（默认 0.5 km/h），且本站设有站台门、无故障——才响应车门开/关边沿并驱动
站台门。未停准（未到站、越过停车点、未停稳、区间运行）时立即把站台门状态复位为关闭，
不响应车门开/关门边沿；BVE 车门与 `PsdControlInterface` 外部输入均受此前提约束。
停准后若车门已处于打开状态，从停准时刻起按 `opendelay` 重新建立开门联动。

车载输出屏蔽期间（`LcfOutputMaskInterface.IsOutputMasked`）：与轨旁通信无效化，PSD 控制单元不动作——
模拟器复位为空闲并忽略车门/`PsdControlInterface` 输入，`PsdInterface` 与 `LcfDoorInterface` 发布默认值
（无站台门、未开放、停准/通信/门使能均无效），PSD 不开/关、信号补丁不输出 0/0 占用；
解除后按当前停准与车门状态重新联动。

输入为两个独立信号：

- `OpenTarget`：车门目标为打开（由 `CarDoor.State/IsOpen` 与 `TimeLeftToCompleteClosing` 推导）；
- `Closing`：任意车门 `TimeLeftToCompleteClosing > 0`。

关门延时从车门**开始关闭**（关门指令发出）起算，不等待 `AreAllClosed`；关门过程中重新开门会重新调度开门。
BVE 车门对象不可用时按原反馈逻辑兜底。

每次动作时序：

```
车门动作边沿 → [开始动作延迟 delay（可叠加随机波动）] → [动作时长 duration，IsMoving=true] → 到位
```

- 等待延迟期间：`IsOperating=true`、`IsMoving=false`，`IsOpen` 保持原值；
- 动作期间：`IsMoving=true`、`IsOpen=true`（按未完全关闭处理）；
- 到位：`IsOpen=TargetOpen`、`IsMoving=false`、`IsOperating=false`。

### 只读接口 `PsdInterface`

| 属性 | 含义 |
| --- | --- |
| `HasPlatformDoors` | 当前车站是否设置站台门 |
| `IsOpen` | 开始动作后直到完全关闭前为 true（含开门动作、到位、关门等待/动作） |
| `IsMoving` | 正在执行打开或关闭动作；等待开始动作延迟期间为 false |
| `TargetOpen` | 最近一次调度的目标状态 |
| `IsOperating` | 动作已调度或正在动作（等待延迟 \|\| `IsMoving`） |
| `IsOpening` / `IsClosing` | 操作进行中且目标为开/关 |
| `IsClosed` | `HasPlatformDoors && !IsOpen && !StatusUnknown` |
| `IsFault` / `StatusUnknown` | 故障/状态未知（当前模拟不产生未知态） |
| `StopAligned` | 停准窗条件（显示灯需再结合 `HasPlatformDoors`） |
| `DoorOpen` / `DoorClosing` | 本次联动采用的车门目标/关门进行中状态 |
| `CommunicationActive` | 通信灯原始条件（未闪烁） |
| `StationId` / `StopPosition` | 当前车站与停车点 |

无站台门车站：`HasPlatformDoors=false`，停准/通信灯不显示（`CommunicationActive=false`）。

**通信灯原始条件：**

```
HasPlatformDoors && StopAligned && !IsFault
    && ( (TargetOpen && IsOperating)   // 站台门开门过程（含开始动作延迟与动作时长）
         || DoorClosing                 // 实际车门关闭全过程
         || IsMoving )                  // 站台门实际动作（含关门动作）
```

车载插件再按 500 ms 周期闪烁。默认时序下开门从车门打开请求闪到站台门完全打开；
关门从开始关闭起贯穿整个车门关闭过程，车门完全关好后立即停止（即使 PSD 仍在动作，动作期间也继续闪）。

### 只读接口配置（`LCF100MapConfig.ini`）

| 键 | 默认 | 含义 |
| --- | --- | --- |
| `opendelay` / `closedelay` | 2000 / 2000 | 开始动作前延迟 [ms] |
| `openduration` / `closeduration` | 1500 / 1500 | 开始动作到完全打开/关闭 [ms]；0 为瞬间到位 |
| `randomrange` | 500 | 延迟随机波动 ±[ms]（指定延时覆盖时不叠加） |
| `platformlength` | 140 | 站台区域长度 [m] |
| `stoppedspeed` | 0.5 | 零速/停稳速度上限 [km/h]；PSD 停准与联动需速度不超过此值 |
| `stopwindow` | 1.0 | 停准窗 [m]；与 `stoppedspeed` 共同决定是否允许站台门联动（0 时用 BVE 车站停车窗） |
| `faultstation` / `globalfault` | 0 / false | 调试用 PSD 故障 |

## 对外控制接口 `PsdControlInterface`

其他插件调用任一控制方法后接管车门输入，站台门仍按本站延迟/时长模拟；
`Release()` 后下一次 MAP Tick 恢复读取 BVE 车门。接口线程安全，状态在下一个 MAP Tick 生效。

| 方法 / 属性 | 说明 |
| --- | --- |
| `Open(double? delayMs = null)` | 请求开门；指定 `delayMs` 时精确使用、不叠加随机波动 |
| `Close(double? delayMs = null)` | 请求关门；从调用时开始计关门延迟 |
| `SetDoorOpen(bool open, double? delayMs = null)` | 设置车门目标；边沿触发延迟，重复同状态不重新计时 |
| `SetDoorClosing(bool closing)` | 设置外部车门关闭进行中；true 同时把目标置为关闭 |
| `SetDoorState(bool openTarget, bool closing, double? delayMs = null)` | 一次性设置目标与关闭标志 |
| `Release()` / `Reset()` | 放弃外部控制、清除待处理延时覆盖 |
| `IsExternallyControlled` / `DoorOpen` / `DoorClosing` | 当前外部控制状态 |

```csharp
using Lcf100Dt.Map;

// 跟随外部车门：开门/关门过程中每 Tick 调用
PsdControlInterface.SetDoorState(opening, closing);

// 或只发命令并指定延时（ms）
PsdControlInterface.Open();
PsdControlInterface.Close(1500);
PsdControlInterface.SetDoorClosing(true);   // 关闭过程全程闪通信灯
// ... 外部车门完全关闭后
PsdControlInterface.SetDoorClosing(false);

// 退出接管
PsdControlInterface.Release();
```

- `Open()/Close()` 仅改变目标；若要通信灯覆盖外部车门关闭全程，需配合 `SetDoorClosing(true/false)`
  或 `SetDoorState`。
- 接口只接管车门输入与延时，不改写只读状态，也不能直接设置 `IsOpen`。
- 外部输入同样受停准条件约束：车辆未停准（不在停准窗内或未停稳）时只记录目标，不会驱动站台门动作。
- 场景切换时 MAP 自动 `Reset()`。

## 车载输出屏蔽接口 `LcfOutputMaskInterface`

为“新旧信号系统转换”预留的静态、线程安全开关。默认不屏蔽；启用后 LCF100-DT 的输入按
“驾驶室未激活、手柄 N+EB”处理，同时停止写入 ATS 手柄（`AtsHandles`），由新系统自行控制手柄。

```csharp
using Lcf100Dt.Map;

LcfOutputMaskInterface.Enable();                 // 启用屏蔽
bool masked = LcfOutputMaskInterface.IsOutputMasked;
LcfOutputMaskInterface.SetOutputMasked(false);   // 等价 Disable()
LcfOutputMaskInterface.Reset();                  // 清除（场景关闭时自动）
```

| 成员 | 说明 |
| --- | --- |
| `IsOutputMasked` | 当前是否启用屏蔽（输入按未激活/N+EB，且不写 `AtsHandles`） |
| `Enable()` / `Disable()` / `SetOutputMasked(bool)` | 启用、解除、设置屏蔽；幂等 |
| `Reset()` | 清除屏蔽（LCF100-DT 在场景关闭时自动调用） |

- **输入屏蔽（驾驶室未激活、手柄 N+EB）**：`LcfOnboardInputPolicy` 把 LCF100-DT 看到的驾驶室激活
  按 `false`、牵引 N、换向 N、制动 EB 处理，定速不由旧 ATP 干预；实际 BVE 钥匙/手柄不被改写，
  车辆侧示例（钥匙/门控/联锁）照常工作。ATP 因此未就绪：自检复位/等待、
  目标 0、实际速度针 0，运行/零目标/超速/蜂鸣/码有效灯关闭，不产生超速/常用/紧急制动；
  模式开关位置仍显示，模式切换音照常播放。
- **不写 `AtsHandles`**：屏蔽期间跳过 LCF100-DT 的 `ApplyAtsProtection`，不再施加牵引切除、
  常用/紧急制动、定速等手柄干预，也不把手柄恢复为司机输入；由新系统自行控制 ATS 手柄。
- **轨旁通信无效化、PSD 不动作**：MAP 将 `PsdSimulator` 复位为空闲，忽略 BVE 车门与外部控制输入；
  `PsdInterface` / `LcfDoorInterface` 发布默认值，PSD 不开/关，信号补丁不输出 0/0 占用；
  解除后按停准与车门状态恢复联动。
- **车辆侧示例文本/面板输出停止**：`ats313` 写 0、`LeverText` 去掉激活状态、`AssistantText` 清空；
  示例的按钮/控制逻辑与提示音照常工作（示例不被屏蔽）。`ats313` 由示例写入，不占用 300–312。
- **进入屏蔽不主动重置面板**：不清零面板、不停蜂鸣、不改写手柄；面板 300–312 与蜂鸣声音仍按
  屏蔽后的内部状态（未就绪）继续输出（PSD 灯因轨旁通信无效而熄灭）。
- 解除后恢复真实驾驶室/手柄输入并重新写入 `AtsHandles`；若实际驾驶室已激活且换向在前位，
  自检需重新进行（默认 20 s），通过后才重新具备防护能力。
- 接口只提供开关；“新旧信号系统转换”的判定与转换逻辑由后续控制插件实现。
- 场景关闭时由 LCF100-DT 自动 `Reset()`，避免屏蔽状态带入下一场景。

## 日志

MAP 日志输出速度码、PSD 状态（`psdOpen/psdOperating/moving/targetOpen/opening/closing/comm`）、
车门状态与原始 `State/IsOpen`；默认文件名 `LCF100-Map.log`，由 `[general] logfile` 控制。
