<div align="center">

<img src="src/controller.png" width="76" alt="ControllerHelper">

# ControllerHelper

我手上只有 PS5 手柄，偏偏有些 PC 游戏只认 Xbox 手柄。写这个工具，就是为了让这些游戏也能用 DualSense 和 DualSense Edge。

Windows 11 x64　·　USB / 蓝牙　·　WinUI 3

**简体中文** · [English](README.en.md) · [0.0.6 更新日志](CHANGELOG.md)

[**下载最新正式版**](https://github.com/ExusiaiSkraCovenant/ControllerHelper/releases/latest)　·　[正式版历史](https://github.com/ExusiaiSkraCovenant/ControllerHelper/releases?q=prerelease%3Afalse)　·　[预览版](https://github.com/ExusiaiSkraCovenant/ControllerHelper/releases?q=prerelease%3Atrue)　·　[使用指南](docs/GUIDE.zh-CN.md)　·　[反馈问题](https://github.com/ExusiaiSkraCovenant/ControllerHelper/issues/new)

<img src="docs/images/mapping.png" alt="按键映射页，左侧选择功能，右侧对照 Xbox 和 PS 按键" width="940">

</div>

## 第一次用

<img src="docs/images/compact.png" align="right" width="34%" alt="快捷面板，Xbox 已连接">

装好后，点系统托盘里的手柄图标，打开快捷面板。用 USB 或蓝牙连上手柄，等面板显示 **Xbox 已连接**，就可以进游戏了。默认模拟 Xbox 360 手柄（XInput），不用先建方案。

游戏里如果显示 Xbox 键位，可以按位置对照。

| 游戏提示 | A | B | X | Y |
| --- | --- | --- | --- | --- |
| PS 手柄 | × | ○ | □ | △ |

如果游戏本身就支持 PS 手柄，点 **直连**。按一次跳两格时，先看看 Steam 输入或别的改键软件是不是也在处理这只手柄。

<br clear="right">

## 让启动器和游戏共用一套改键

假设大部分游戏都用 Xbox，只有一款游戏要用原生自适应扳机。保留全局默认，在 **方案管理** 里新建游戏方案，选中游戏的 `.exe`，把输出改为 **直连**。点 **添加应用**，再把启动器加到这个方案。开启自动切换后，两个程序都退出且没有其他匹配时，输出会回到全局默认。单独解绑任意一个程序，改键都会保留。

<img src="docs/images/profiles.png" width="940" alt="两个程序共用一套直连方案，每个程序可单独解除绑定">

仪表板里，**编辑方案** 决定你接下来改的是哪一套设置。想马上试用，点 **当前生效** 选择它。右下角显示此刻的实际输出。点 **自定义卡片**，还可以把日志、死区预览或常用入口放在首页。

## 拿着手柄就能改键

按 **Options** 切换面板，**创建键** 收起或展开侧栏，**L1 / R1** 切页。Edge 还可以用未改键的 Fn 呼出快捷面板。方向键移动，× 确认，○ 返回。

在 **按键映射** 里找到游戏提示的 A，按 □ 开始监听，再按想用的实体键。如果这个键已经有用途，可以交换或共用。按键表也能设置长按和组合键。触控板鼠标和陀螺仪在 **体感与触控** 里调整。

<table>
<tr><td width="50%"><img src="docs/images/details.png" alt="快捷面板可监听实体键或手动选键"></td><td width="50%"><img src="docs/images/log.png" alt="原始输入和实际输出逐行对照"></td></tr>
<tr><td><b>在快捷面板直接改键</b><br>点「开始监听」，松开确认键再按新键。</td><td><b>核对改键结果</b><br>日志显示软件提交的输出和时间。游戏是否收到，还需要进游戏确认。</td></tr>
</table>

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
