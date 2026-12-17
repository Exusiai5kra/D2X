<div align="center">

<img src="src/controller.png" width="76" alt="ControllerHelper">

# ControllerHelper

**可以直接用手柄操作 ControllerHelper。** 左摇杆移动光标，右摇杆滚动页面，拿着手柄就能切换方案、改键和调震动。

让 DualSense 和 DualSense Edge 也能玩只认 Xbox 手柄的 PC 游戏。游戏支持原生 PS 手柄时，可以一键切回直连。

Windows 11 x64　·　USB / 蓝牙　·　WinUI 3

**简体中文** · [English](README.en.md) · [0.1.0 更新日志](CHANGELOG.md)

[**下载最新正式版**](https://github.com/ExusiaiSkraCovenant/ControllerHelper/releases/latest)　·　[正式版历史](https://github.com/ExusiaiSkraCovenant/ControllerHelper/releases?q=prerelease%3Afalse)　·　[预览版](https://github.com/ExusiaiSkraCovenant/ControllerHelper/releases?q=prerelease%3Atrue)　·　[使用指南](docs/GUIDE.zh-CN.md)　·　[反馈问题](https://github.com/ExusiaiSkraCovenant/ControllerHelper/issues/new)

<img src="docs/images/dashboard-010.gif" alt="手柄按键逐个出现，双圆和实际输出随模式切换" width="940">

</div>

## 用手柄打开快捷面板

在 **软件设置 → 通用 → 手柄操作** 里设置「快捷面板 · 按住」和「快捷面板 · 再按」。例如先选触控板，再选创建键。按住触控板并按下创建键，保持片刻即可呼出，再按一次组合键收起。组合键默认关闭，Edge 仍可使用未改键的 Fn。

用 **Options** 切换大小面板。遇到游戏反复把鼠标拉回屏幕中央，可以继续用手柄操作。独占全屏可能遮挡面板，建议改用无边框窗口。

## 0.1.0 · 用手柄切输出、调震动

<img src="docs/images/wheel-010.gif" align="right" width="40%" alt="在六种输出之间选择，中心色块随震动强度升降">

按住 **PS + Options**，轮盘出现后松开按键。

| 操作 | 效果 |
| --- | --- |
| 左摇杆指向目标再回中 | 切换输出 |
| 右摇杆上下推动 | 调整震动强度 |
| R1 | 按当前强度试震 |
| 圆圈键 | 取消并恢复原设置 |

也可以点击面板上的 **输出轮盘**。默认组合键可在「软件设置 → 通用」修改。直连时游戏能读取按键，原生震动由游戏控制。

<br clear="right">

## 一把手柄，两种游戏

<img src="docs/images/compact-010.png" align="right" width="35%" alt="快捷面板的双圆、按键预览和六种输出">

**游戏只认 Xbox**　通过 USB 或蓝牙连接手柄，在托盘打开快捷面板。默认模拟 Xbox 360，等「实际输出」显示已连接再进游戏。

**游戏支持原生 DualSense**　选择直连。想让它下次自动切换，回到仪表板核对最近前台程序，点 **一键绑定**，将这套方案设为直连并开启自动切换。也可以用 **绑定新游戏** 手动选择程序。

左上圆代表实体手柄，点击试震。右下圆显示实际输出，点击可在直连和上次映射之间切换。滚动鼠标滚轮可依次选择 Xbox、DS4、DS5、直连、DSE 或键盘。切换可能使设备重连。

<br clear="right">

仪表板上的 **生效方案** 选中即应用。想单独编辑其他方案，或把启动器和游戏加入同一方案，请打开 **方案管理**。

## 改键后，看看实际发出了什么

按 **Options** 切换大小面板。左摇杆移动光标，按住方块键可暂时取消吸附。右摇杆滚动页面，方向键逐项移动。主面板同时按三角键和圆圈键可收起并返回游戏。

<table>
<tr><td width="44%"><img src="docs/images/details.png" alt="快捷面板中监听实体键"></td><td><img src="docs/images/log-010.png" alt="对照 PS 和 Xbox 按键图标、按住时长和提交时间"></td></tr>
<tr><td><b>按键映射</b><br>找到游戏提示的按键，点「开始监听」，松开后按下想用的实体键。</td><td><b>仪表板 → 操作日志</b><br>每行对应一次提交。日志能确认程序发出了什么，游戏是否接收还需进游戏确认。</td></tr>
</table>

首次启动时请阅读用户协议。图示引导可以跳过，也可以在「软件设置 → 通用」重新查看。动图使用模拟输入录制。双圆与轮盘设计参考 [AkiR1n 的分支](https://github.com/AkiR1n/ControllerHelper/tree/405ac38485d2557ddf773af7a29d73097366221f)。

## 调整摇杆和扳机

在 **摇杆与扳机 → 测试死区** 里，推摇杆不会移动界面焦点，按 ○ 或 Esc 结束。直连时也能查看原始读数，灰色设置可以提前调好。直连时游戏仍可能收到按键，需要停止读取时请暂停转换。

<img src="docs/images/axes.png" alt="死区测试中的左右摇杆点位、响应曲线和 L2、R2 行程" width="940">

## 安装与驱动

运行库已包含在安装包中。若能看到手柄型号，但提示「转换未就绪」，请查看输出模式下方的提示和「软件设置 → 设备诊断」。

> [!IMPORTANT]
> 安装器会检查并补装缺失的 **ViGEmBus** 和 **HidHide**，Windows 可能请求管理员确认。ViGEmBus 已[停止维护](https://docs.nefarius.at/projects/ViGEm/End-of-Life/)。DS5 / DSE 需另外确认安装 HIDMaestro 驱动及其受信任证书，并以管理员权限运行。卸载应用会保留设置和独立驱动。请遵守游戏的外设和第三方软件规则。

## 更新与反馈

<img align="right" width="40%" src="docs/images/updates.png" alt="通用设置中的启动选项和全局快捷键">

点左下角的齿轮，在 **通用** 里改快捷键、设置开机自启和静默启动。默认按 `Ctrl + Alt + F12` 暂停或恢复转换。

在 **外观** 里可以统一两个面板的字体，给背景图选择填充、适应、拉伸、平铺、居中或跨区。

在 **关于** 里检查更新或切换到预览渠道。默认启动时检查，有新版会提示，自动安装需要自己开启。

[提 Issue](https://github.com/ExusiaiSkraCovenant/ControllerHelper/issues/new) 时，可以点「复制环境信息」贴到正文里，再写一下在哪个游戏里遇到了什么问题、怎样能重现。调试包可能包含按键记录和日志，公开前请先检查。

截图用的是模拟输入。安装包里没有个人方案或操作记录。

<br clear="right">

## 从源码构建

Windows 11 x64、.NET 10 SDK。使用 PowerShell：

```powershell
dotnet restore winui --locked-mode
dotnet publish winui -c Release -o release --no-restore
.\release\ControllerHelper.exe
```

[打包与测试](docs/GUIDE.zh-CN.md#源码与测试) · [发布渠道约定](docs/RELEASING.md) · [第三方声明](THIRD-PARTY.txt)
