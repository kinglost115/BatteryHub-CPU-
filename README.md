# BatteryHub-CPU-

CPU封装功率显示、离电切换内屏刷新率

适用于 [BatteryHub Taskbar 3.0](https://github.com/ferloom/Wireless-Device-Battery-Monitor) 的非官方插件，中文名称为「CPU 封装功耗与内屏」，英文名称为 Laptop Power。运行环境为 Windows 11 x64 和 .NET Framework 4.8。

- **看功耗**　插电、离电时，任务栏都显示 CPU 封装功耗（W）。点击数字可查看最近 5 分钟的曲线、平均功耗、电源状态和内屏刷新率。
- **切换刷新率**　开启自动切换后，拔电时内屏切到 60 Hz，接电时恢复到 120 Hz。全新安装默认关闭，适合同时支持这两档刷新率的笔记本。

![CPU 封装功耗曲线和内屏状态，使用测试数据生成](docs/preview.png)

*预览图使用模拟数据。*

## 安装

1. 打开 BatteryHub 3.0 的「插件 → 非官方」。
2. 粘贴仓库链接 `https://github.com/kinglost115/BatteryHub-CPU-`，点击「添加链接」。
3. 找到「CPU 封装功耗与内屏」或 Laptop Power，点击「安装」。仓库中的可执行文件为本地编译的未签名版本，请阅读提示并确认来源可信后再安装。

也可以在 GitHub 选择 **Code → Download ZIP**，完整解压后，在同一页面选择「从文件」并打开 [addon.json](addon.json)。请保留同目录的 `LaptopPower.exe` 和 `lang` 文件夹。

## 使用

在 BatteryHub 的「插件 → CPU 封装功耗与内屏」中可以调整采样间隔（2、5 或 10 秒），以及开启或关闭内屏自动切换。

**首次使用自动切换**时，建议先点击任务栏功耗数字，在详情窗口选择「检测 60 / 120 Hz」。这一步只检查两档模式，屏幕会保持当前刷新率。两档均通过后，再到插件设置中开启自动切换。

插件会等待供电状态稳定约 3 秒，并在切换前重新确认内屏和显示模式。如果无法确认内屏、当前处于复制显示模式或缺少所需的档位，插件会跳过切换。可在详情窗口查看原因。

### 如何读懂功耗

任务栏数字只覆盖 CPU 封装。屏幕等其他部件的功耗不计入，电池百分比仅用于状态提示。点击详情窗口的「功率来源」可以查看当前数据通道。

1. 优先读取 Windows RAPL 的 `RAPL_Package0_PKG` 通道，用两个有效样本的累计能量差和时间差计算平均功率。刚启动或从睡眠唤醒时，读数可能需要几秒钟才会出现。
2. 如果该通道没有有效读数，插件会尝试读取 HWiNFO 已共享的 `CPU Package Power`。插件不会启动 HWiNFO 或更改其设置。
3. 如果两个来源都不可用，插件显示「暂无读数」。请先检查设备是否提供对应的 CPU 封装数据。

### 本地数据和权限

曲线只保存在内存中，休眠恢复或传感器来源改变时重新记录。每次启动会向 BatteryHub 本地日志写入一条采样自检摘要。插件本身不联网，不申请管理员权限，不安装驱动，也不修改 BIOS 或 EC。

插件模式使用同目录的 `settings.ini`。直接运行 `LaptopPower.exe` 时使用独立托盘模式，设置保存在 `portable.ini`。从旧版 Laptop Power 更新时，插件沿用原有设置，并清理已移除的快捷键和任务栏刷新率选项。

## 校验和构建

仓库根目录中 [LaptopPower.exe](LaptopPower.exe) 的 SHA-256 为

```text
F2DBF91E4B015BBB372A043910231586BD47A982847114D06586D530884E6CAD
```

在仓库根目录打开 PowerShell，运行以下命令即可编译并运行 66 项测试。构建产物写入 `build` 目录。测试覆盖 CPU 数据源筛选、异常样本、曲线时间窗口、旧设置迁移和模拟内屏切换。

```powershell
$cs = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
New-Item -ItemType Directory -Path '.\build' -Force | Out-Null
& $cs /nologo /codepage:65001 /optimize+ /platform:x64 /target:winexe /r:System.Windows.Forms.dll /r:System.Drawing.dll /out:build\LaptopPower.exe 'Source\*.cs'
if ($LASTEXITCODE -ne 0) { throw '插件编译失败' }
& $cs /nologo /codepage:65001 /optimize+ /platform:x64 /target:exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /out:build\Tests.exe /main:LaptopPower.Tests 'Source\*.cs' 'Tests\Tests.cs' 'Tests\MeterTests.cs'
if ($LASTEXITCODE -ne 0) { throw '测试编译失败' }
& .\build\Tests.exe
if ($LASTEXITCODE -ne 0) { throw '测试未通过' }
```

如需排查本机传感器和内屏识别问题，可在同一个 PowerShell 窗口编译并运行只读诊断工具。输出包含本机显示器和电池信息，公开分享前请检查内容。

```powershell
& $cs /nologo /codepage:65001 /optimize+ /platform:x64 /target:exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /out:build\Probe.exe /main:LaptopPower.Probe 'Source\*.cs' 'Tests\Probe.cs'
if ($LASTEXITCODE -ne 0) { throw '诊断工具编译失败' }
& .\build\Probe.exe
```

## 接口资料

- [BatteryHub 插件说明](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.0/docs/ADDONS.md)
- [Windows 能量计量接口](https://learn.microsoft.com/windows-hardware/drivers/powermeter/energy-meter-interface)
