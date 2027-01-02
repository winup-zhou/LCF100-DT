# LCF100-DT 车载 ATP 插件

车辆插件（`LCF100-DT.dll`）：面板输出、声音、模式开关、超速报警与最大安全速度防护。
速度码与 PSD 状态由 `LCF100-DT.Map` 提供。

## 模式开关

键盘 `[`（逆时针）/ `]`（顺时针），序列 `EUM(0) ↔ 0(1) ↔ RM(2) ↔ CM(3)`，
默认 0 位，两端止挡。`ats308` **只输出四个整数** 0/1/2/3，不输出中间值。

| 模式 | 目标速度 | 牵引 | 说明 |
| --- | --- | --- | --- |
| 0 位 | 0 | 切除 | 速度表不工作（实际速度输出 0）；运行/零目标/超速/蜂鸣关闭 |
| RM | 向前 25 / 向后 20 km/h（操规第 10 页） | 超速/制动时切除 | 同时以 25/20 km/h 作为防护限速；**不点亮运行灯** |
| CM | 速度码目标速度（0/0 或无码为 0） | 超速/制动时切除 | 运行灯=目标>0；零目标灯=目标 0 |
| EUM | 0 | 不干预 | 非限制人工驾驶；有效码时码有效灯 500 ms 闪 |

### ATP 自检

默认 20 s（`selftestseconds`，设 0 关闭）。自检必须在**驾驶室钥匙激活**
（`LcfCabInterface.KeySwitchOn`，由车辆侧示例写入）且**换向手柄在前位**（`ReverserPosition.F`）时进行：

- 条件不满足：ATP 未就绪，整机不工作、牵引切除、故障灯不闪；
- 条件满足后开始 20 s 自检：自检期间无论模式开关在哪一档，整机不工作，牵引切除、目标 0、
  运行/零目标/超速/蜂鸣全关、实际速度表输出 0、ATP 码有效灯不闪，仅 ATP 故障灯按 500 ms 闪烁；
- 自检中途失去钥匙或换向条件则重新计时；自检通过后按当前模式立即恢复；
- 钥匙关闭后 ATP 回到未就绪状态，再次激活需重新自检。

**跳站处理**：参考 CASCO 主插件的检测方式——首次启动的 `Started` 先于 `ScenarioCreated`；
`ScenarioCreated` 之后再次收到 `Started` 即视为 BVE 跳站（或重新初始化）。跳站时模式开关复位到 **0 位**，
清除超速/常用制动/EB/牵引锁存状态；自检按 `Started` 的 `DefaultBrakePosition` 处理：
初始 N+EB 需重新自检，非 N+EB 直接视为已完成。车辆侧示例按 CASCO 示例用位置突变（>100 m）检测跳站并处理钥匙。

## 车载输出屏蔽（`LcfOutputMaskInterface`）

为“新旧信号系统转换”预留：其他插件调用 `LCF100-DT.Map` 中的 `LcfOutputMaskInterface.Enable()` 后，
本插件同时屏蔽输入与 ATS 手柄写入，并让轨旁通信无效化：

- **输入按“驾驶室未激活、手柄 N+EB”处理**：不采纳真实驾驶室激活和司机手柄（牵引 N、换向 N、
  制动 EB、定速不由旧 ATP 干预）；ATP 未就绪（自检复位/等待），目标 0、实际针 0，运行/零目标/
  超速/蜂鸣/码有效灯关闭，不产生超速/常用/紧急制动。实际 BVE 钥匙/手柄不被改写，车辆侧示例的
  按钮/控制逻辑照常工作；模式位置仍显示，模式切换音照常播放。
- **不写 `AtsHandles`**：不再施加牵引切除、常用/紧急制动、定速等干预；`Disable()` 后恢复真实输入
  与手柄写入；若实际驾驶室已激活且换向在前位，需重新自检（默认 20 s）。
- **轨旁通信无效化、PSD 不动作**：MAP 在屏蔽期间复位 PSD 模拟与 `PsdInterface`/`LcfDoorInterface`
  为默认值，PSD 不开/关、信号补丁不输出 0/0；解除后恢复联动。
- **车辆侧示例文本/面板输出停止，控制与声音照常**：`ats313` 写 0、`LeverText` 去掉激活状态、
  `AssistantText` 清空；示例按键、门控与提示音（含被拒绝的按压/释放音）不受屏蔽。
- 进入屏蔽时**不清零面板、不停蜂鸣、不改写手柄**；面板 300–312 与声音仍按屏蔽后的内部状态
  （未就绪）继续输出（PSD 灯因轨旁通信无效而熄灭）。
- 场景关闭时自动 `Reset()`。接口定义与示例见 [LCF100-DT.Map/README.md](../LCF100-DT.Map/README.md)。

## 最大安全速度防护

速度码 `A/B`：`A` 为当前闭塞最高安全速度（MSS），`B` 为下一闭塞目标速度。
以下阈值按 13 号线 ATP 课件固定写死在代码中，**不从 INI 配置**：

| 保护 | 阈值 | 动作 |
| --- | --- | --- |
| 超速报警 + 蜂鸣 | 速度 > 目标速度 − 3 km/h | `ats304` 亮；2 s 周期蜂鸣 |
| 报警解除 | 速度 ≤ 目标速度 − 6 km/h | 报警灯灭 |
| 超速切除牵引 | 超速报警有效期间 | `AtsHandles.PowerNotch = 0`、定速禁用 |
| 最大常用制动 | 速度 > MSS − 2 km/h | `BrakeNotch = BrakeNotchCount`；速度 ≤ MSS − 3 km/h 缓解 |
| 紧急制动 | 速度 ≥ MSS（74/73 码即 74 km/h） | `BrakeNotch = EmergencyBrakeNotch`，并切除牵引；停车（≤0.05 km/h）即缓解 |

- CM 的目标速度取 `B`，最高安全速度取 `A`。例如 `74/58` 码在 70 km/h 仅超速报警/切牵引，
  不会触发常用或紧急制动；`74/73` 码在 70.5 报警、>72 常用制动、≥74 紧急制动。
- RM 以 25/20 km/h 同时作为目标与最高安全速度；EUM 不防护。
- 目标为 0 的码：任何移动都会报警；`20/0` 在 >18 常用制动、≥20 紧急制动；
  `0/0`（或 CM 无有效码）任何移动（>0.01 km/h）即触发紧急制动。
- ATP 制动取 `max(司机手柄, ATP 请求)`，不削弱司机已施加的更大制动；不修改换向手柄。
- **牵引切除恢复锁存**：0 位、自检、超速报警、常用/紧急制动触发过牵引切除后，即使原因消失，
  也必须等司机牵引手柄回到 0 位（离开牵引位）才恢复；手柄仍在牵引位时保持 `PowerNotch = 0`。
- 紧急制动在停车后即可缓解；若再次超限会重新触发。

## 超速蜂鸣与制动

依据八通线操规：接近目标速度时报警灯亮、蜂鸣；司机施加制动后切除音响、仅保留报警灯；
速度降至解除值后灯灭。

- 蜂鸣为 **2 秒周期**（1 s 响 + 1 s 静音），`ats305` 与声音同步。
- 司机手柄 `BrakeNotch > 0` 时停止声音并熄灭 `ats305`；`ats304` 保持。
- 缓解制动后若仍在报警区间，声音从 2 s 周期起点恢复。
- 声音走 BVE 原生 ATS 声音通道：插件写 `AtsSoundArray[30]` 的 `PlayLooping/Stop`；
  车辆 `Sound.cfg` 需映射 `[Ats] 30 = LCF100Buzzer.wav`，WAV 为 2 s 循环（1 s 音 + 1 s 静音）。
  面板/音频资源不在本仓库内。
- **模式选择开关切换音**：每次实际换档写一次 `AtsSoundArray[21] = Play`（顺/逆时针共用同一声音，
  `[sounds] modeswitch` 默认 21，`-1` 关闭）；E217 映射 `[Ats] 21 = Sound\UrbalisSwitchOff.wav`。
  屏蔽期间也照常播放；在 EUM/CM 两端止挡无法继续旋转时不播放（只有实际换档才触发）。

## 面板输出

| 索引 | 键 | 类型 | 含义 |
| --- | --- | --- | --- |
| 300 | `targetspeed` | Needle | 目标速度 × 10 |
| 301 | `actualspeed` | Needle | 实际速度 × 10（0 位/自检为 0） |
| 302 | `running` | PilotLamp | 运行（仅 CM 且目标>0；RM/0 位/EUM 均灭） |
| 303 | `zerotarget` | PilotLamp | 零目标速度 |
| 304 | `overspeedalarm` | PilotLamp | 超速报警（滞回；制动后保持） |
| 305 | `overspeedbuzzer` | PilotLamp | 超速蜂鸣（2 s 周期，制动/自检熄灭） |
| 306 | `atpfault` | PilotLamp | ATP 故障（自检进行中 500 ms 闪，需驾驶室激活+换向向前；或强制故障） |
| 307 | `codevalid` | PilotLamp | ATP 码有效（500 ms 闪；仅有效码、非 CM、非自检） |
| 308 | `modeswitch` | 整数 | 模式位置 0=EUM,1=0,2=RM,3=CM（仅此四值） |
| 309 | `psdrunning` | PilotLamp | 站台门运行（恒 1） |
| 310 | `psdaligned` | PilotLamp | 站台门停准（设站台门且停准） |
| 311 | `psdcommunication` | PilotLamp | 站台门通信（`CommunicationActive` 时 500 ms 闪） |
| 312 | `psdfault` | PilotLamp | 站台门故障 |
| 313 | （示例配置 `dooropenallowed`） | PilotLamp | 开门允许，由 `LCF100-DT.VehicleExample` 写入 |

面板贴图（POT 尺寸、位置、指针动力学）与 `overlay_panel.txt` 由 `scripts/make_device_overlay.py` 生成，
本仓库不含生成的贴图资源。速度表指针与模式旋钮的 `NaturalFreq`/`DampingRatio` 在生成脚本中设置。

## 配置（`LCF100-DT.ini`）

- `[keys]`：`modeccw` / `modecw`（`System.Windows.Forms.Keys` 名称，默认 `OemOpenBrackets` / `OemCloseBrackets`）。
- `[safety]`：`selftestseconds`（默认 20）。其余速度防护阈值固定，不在 INI 中。
- `[simulation]`：`atpfault`（调试用强制故障）。
- `[panel]`：300–312 索引；`-1` 不输出。
- `[sounds]`：`overspeedbuzzer`（默认 30）、`modeswitch`（模式开关切换音，默认 21，`-1` 关闭）。

## 依赖与构建

引用 `BveEx.PluginHost` 2.1.0、`BveEx.CoreExtensions` 2.0.8；构建方法见仓库根 README。
