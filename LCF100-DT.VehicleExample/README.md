# LCF100-DT 车辆侧示例插件

独立车辆侧示例（`LCF100-DT.VehicleExample.dll`），只保留三项逻辑：钥匙激活、门控、门控旁路；
不依赖 CASCO 插件。门使能读取 `LCF100-DT.Map` 的 `LcfDoorInterface.DoorEnable`（零速即有效）；
钥匙状态写入 `LcfCabInterface.KeySwitchOn`，供 ATP 判断驾驶室激活与是否允许自检。

## 按键

所有键均为普通 WinForms `System.Windows.Forms.Keys`，不占用 BVE AtsKey。

| 按键 | 功能 |
| --- | --- |
| K | 驾驶室钥匙激活/关闭（仅零速；车门未全关时不能关钥匙） |
| B | 门控旁路开/关 |
| E / R | 左门开 / 关 |
| O / I | 右门开 / 关 |

默认钥匙 OFF、旁路 OFF。开/关车门都要求钥匙激活；开门还需（`DoorEnable` 有效 或 旁路打开），
且速度不超过 `maxopenspeed`（默认 0.5 km/h）。旁路**不旁路**钥匙和速度检查。
不监督开门方向，不自动开关门。

## 手柄/钥匙联锁（迁移自 CASCO 车辆示例）

- **钥匙未激活**时，手柄持续联锁为：牵引 N、换向 N、制动 `off_brake`（默认 `EB`）。
- **钥匙开关操作条件**（打开/关闭一致）：列车停稳；关钥匙时车门已关闭；
  牵引手柄 N、换向手柄 N、制动手柄位于 `off_brake`（默认 EB）。否则拒绝并写日志。
- **换向器切换条件**：制动手柄位于 `reverser_brake`（默认 EB）；否则恢复原换向位并写日志。
- `off_brake` / `reverser_brake` 取 `EB`（紧急制动位）或 `N`（制动零位）；`reverser_brake` 留空沿用 `off_brake`。
- 进入场景时若 `Started` 初始制动位置为 EB（N+EB），钥匙恢复为未激活。
- **跳站（位置突变 >100 m）**：按 CASCO 示例处理——`Started` 的 `DefaultBrakePosition` 为 N+EB 时钥匙恢复未激活，
  否则驾驶室视为已激活；换向器联锁重新初始化。模式开关回零由 LCF100-DT 车载插件按 `Started` 跳站检测执行。

## 面板输出

只恢复 CASCO 示例插件的“开门允许”灯：

- `ats313`：`openAllowed = LcfDoorInterface.DoorEnable || bypassOn`；不要求钥匙激活；
  车载输出屏蔽期间强制写 0。
- 配置 `[panel] dooropenallowed = 313`，`-1` 关闭。其余状态不写入 BVE 面板。

## 文本

- `LeverText`：在原有手柄文本后追加“驾驶室已激活/未激活”。
- `AssistantText`：`钥匙/旁路/门控/车门` 调试文本（`[general] showdebug=true`）。

车载输出屏蔽期间，`LeverText` 不再追加激活状态（恢复 BVE 原杠杆文本），`AssistantText` 清空；
解除后自动恢复。

## 声音

- `[sounds]`：`buttonpress` / `buttonrelease` / `keyon` / `keyoff` / `bypass`（默认 ATS 16–20）。
- 车门按钮 E/R/O/I 按下与松开时固定播放按压/释放音，**即使按钮被拒绝**（如钥匙未激活、非零速、
  门控未开放、车掌接口不可用）或车载输出屏蔽期间也照常播放，只是不执行开关门。
- **钥匙 K 只在通过联锁并实际切换 ON/OFF 时播放开/关音**（`key switch sound[18/19]: Play`）。
  无法旋转时（列车运行中、关钥匙时车门未关、手柄不在 N+EB）只写拒绝日志，不播放开/关音，
  并取消尚未播放或正在播放的开关键音（`key sound suppressed: key switch cannot rotate`）。
- 旁路 B 每次切换播放旁路音。
- 车辆侧示例的控制逻辑、按钮与提示音**不随 ATP 车载屏蔽停止**；屏蔽只停止上文的 `ats313` 与文本输出。

## 车载输出屏蔽期间

- 控制逻辑不受屏蔽：钥匙、旁路、门按钮仍可正常操作，提示音照常播放。
- 面板/文本输出停止：`ats313` 写 0、`AssistantText` 清空、`LeverText` 去掉激活状态后缀。
- 解除屏蔽后恢复 `ats313`、文本与激活状态后缀。

## 配置（`LCF100VehicleExample.ini`）

- `[keys]`：`keyswitch` / `doorbypass` / `leftopen` / `leftclose` / `rightopen` / `rightclose`；
- `[key_switch]` `initial_on` / `off_brake`（默认 EB）/ `reverser_brake`（默认 EB）；
  `[doors]` `initialbypass` / `maxopenspeed`；
- `[panel]` `dooropenallowed`；`[sounds]` 按钮/钥匙/旁路声音索引（16–20）；
- `[general]` `logfile` / `showdebug`。
