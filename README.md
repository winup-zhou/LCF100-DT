# LCF100-DT ATP

适用于 BVE Trainsim 6 / BveEX 的 LCF100-DT 车载 ATP 与站台门（PSD）联动插件。

**不兼容 OpenBVE。**

> 本仓库仅包含源代码。测试场景（`TestScenario/`）、贴图/参考图/音频等 `Assets/`、
> 运行时 `Config/*.ini` 与 `docs/` 资料未包含在内。

- 车载 ATP 插件说明：[LCF100-DT/README.md](LCF100-DT/README.md)
- MAP 插件与站台门接口说明：[LCF100-DT.Map/README.md](LCF100-DT.Map/README.md)
- 车辆侧示例插件说明：[LCF100-DT.VehicleExample/README.md](LCF100-DT.VehicleExample/README.md)
- 单元测试：[Tests/LCF100-DT.Tests/Program.cs](Tests/LCF100-DT.Tests/Program.cs)

---

## 组件

| 目录 | 说明 |
| --- | --- |
| `LCF100-DT/` | 车辆插件：车载 ATP 面板、声音、模式开关、最大安全速度防护与牵引切除 |
| `LCF100-DT.Map/` | 共享模型与 MAP 插件：速度码、信号补丁、站台门模拟、只读与控制接口、输出屏蔽接口 |
| `LCF100-DT.VehicleExample/` | 车辆侧示例：钥匙激活、门控、门控旁路、开门允许灯 |
| `Tests/LCF100-DT.Tests/` | 无 BVE 依赖的单元测试（24 项） |
| `scripts/` | 贴图/声音生成、测试线路与部署辅助脚本（依赖未包含的 Assets / TestScenario / Config） |

## 运行要求

- Windows 10 1803 及以上；
- BVE Trainsim 6；
- BveEX 2.1；
- .NET Framework 4.8。

## 构建

```powershell
dotnet build LCF100-DT.slnx -c Release
dotnet run --project Tests/LCF100-DT.Tests/LCF100-DT.Tests.csproj -c Release
```

`LCF100-DT.VehicleExample` 默认从 `C:\Program Files\mackoy\BveTs6` 引用 BVE 程序集；
其他安装位置请修改 csproj 中的 `HintPath`。

## 联系方式

- GitHub: [@winup-zhou](https://github.com/winup-zhou)
- Email: 3166832341@qq.com

## 许可

[MIT License](LICENSE)
