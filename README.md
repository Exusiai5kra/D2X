<div align="center">

<img src="assets/icons/controller.png" alt="D2X" width="84" />

# D2X

**Windows 10 / 11 x64 上的 DualSense / DualSense Edge 手柄助手**，两个圆看清手里拿的和游戏认的。<br />滚轮切换输出 · 游戏加入当前方案 · 音频模拟震动与蓝牙 HD 触觉 · DS5 / DSE 有线超频

<p>
  <a href="https://github.com/Exusiai5kra/D2X/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/Exusiai5kra/D2X?style=flat-square&amp;label=Release&amp;color=6554CB" /></a>
  <a href="LICENSE"><img alt="MIT License" src="https://img.shields.io/badge/License-MIT-16845B?style=flat-square" /></a>
  <img alt="Windows 10 / 11 x64" src="https://img.shields.io/badge/Windows%2010%20%2F%2011-x64-0078D4?style=flat-square" />
  <img alt="WinUI 3 / .NET 10" src="https://img.shields.io/badge/WinUI%203-.NET%2010-512BD4?style=flat-square" />
  <a href="docs/RAM-OPTIMIZATION-REPORT.md"><img alt="Idle daemon private memory: about 15 MB" src="https://img.shields.io/badge/Idle%20RAM-~15%20MB-16845B?style=flat-square" /></a>
</p>

**简体中文** · [English](README.en.md)　｜　[**下载最新版**](https://github.com/Exusiai5kra/D2X/releases/latest) · [预览版](https://github.com/Exusiai5kra/D2X/releases) · [更新日志](CHANGELOG.md) · [反馈问题](https://github.com/Exusiai5kra/D2X/issues/new)

<table>
<tr>
  <td width="50%" align="center"><img src="docs/images/d2x-main-panel.webp" alt="主界面·UI集成操作" /><br /><strong>主界面·UI集成操作</strong></td>
  <td width="50%" align="center"><img src="docs/images/d2x-wheel-actions.webp" alt="输出轮盘 · 左侧试震，右侧快捷操作" /><br /><strong>输出轮盘 · 左侧试震，右侧快捷操作</strong></td>
</tr>
<tr>
  <td width="50%" align="center"><img src="docs/images/d2x-feedback.webp" alt="声音与反馈 · 音频模拟震动与蓝牙 HD 触觉" /><br /><strong>声音与反馈 · 音频模拟震动与蓝牙 HD 触觉</strong></td>
  <td width="50%" align="center"><img src="docs/images/d2x-tray-pair.webp" alt="快捷面板与托盘菜单 · 后台空闲约 15 MB" /><br /><strong>快捷面板与托盘菜单 · 后台空闲约 15 MB</strong></td>
</tr>
</table>

<sub>实录界面使用模拟输入，快捷面板与托盘菜单为并排展示。此页介绍 preview 分支，正式版功能以发布说明为准。</sub>

</div>

## 第一次连接

先用 USB 或蓝牙连上手柄。**游戏原生支持 DualSense？保留默认直连即可，驱动可以全部跳过。** 如果游戏只认 Xbox 手柄，在新手引导里安装 ViGEmBus，再选 Xbox 360。进入游戏前，先核对主页右侧的「实际输出」。

<p align="center"><img src="docs/images/d2x-first-run.webp" width="560" alt="首次启动的驱动选择页，显示四项驱动的用途和就绪状态" /></p>

向导可设置开机自启和静默启动，安装驱动后可重新检测。已有方案的用户不会被自动打扰，可从「软件设置 → 设备诊断」重新打开。静默启动时，单击系统托盘里的 D2X 图标即可打开快捷面板。

<a id="面板操作速查表"></a>

## 上手速查

| 想做什么 | 怎么操作 |
| --- | --- |
| 切换大小面板 | 点「完整面板」或「快捷面板」；启用手柄导航后按 `Options` |
| 切换输出 | 右下圆滚轮只在 **5 种映射** 中循环；托盘图标滚轮在 **6 种模式** 中循环，包含直连。托盘右键可打开面板、暂停或退出 |
| 直连 / 恢复映射 | 左键点右下圆切到直连；点空心单圆恢复上次映射 |
| 开关自动选方案 | 中键点右下圆。开启「浮动应用名称」后，点击未绑定的程序名即可加入当前生效方案；若当前是全局默认，则新建独立方案 |
| 打开输出轮盘 | 默认按 `PS + Options`，左摇杆指向输出，回中确认；按 ○ 取消本次调整 |
| 打开快捷面板 | 单击托盘图标或自定义快捷键；DualSense Edge（DSE）可按需启用 `Fn` |

**USB 超频手势**：在左上圆或直连单圆上连滚三次，变红后单击确认；下滚三次再单击关闭。反向滚动或等待 4 秒取消，未确认不会改变设备设置。

## 六种输出模式

| 模式 | 适用场景与特点 | 所需驱动 |
| --- | --- | --- |
| **原生直连（默认）** | 支持 PS 手柄的游戏，直接读取实体设备；原生反馈由游戏和连接方式决定 | 无 |
| **Xbox 360 · XInput** | 只识别 Xbox 的游戏，使用 ABXY 键位 | ViGEmBus |
| **DualShock 4** | 支持 DS4 输入或 PS 按键提示的游戏 | ViGEmBus |
| **DualSense** | 需要虚拟标准版 PS5 手柄身份的游戏 | HIDMaestro，需管理员权限 |
| **DualSense Edge** | 需要虚拟 DSE 身份的游戏 | HIDMaestro，需管理员权限 |
| **键盘** | 将按键映射成键盘输入，适合键鼠游戏和快捷键 | 无虚拟手柄驱动 |

出现双输入时，先检查 Steam Input 或其他工具是否也在映射同一只手柄。HidHide 可在映射时隐藏实体手柄；直连不会隐藏。ViGEmBus 已停止维护。HIDMaestro 安装还涉及本机信任证书，请在需要时阅读提示后再确认。

## 用一套方案玩一组游戏

### 1 · 两个圆，从输入看到输出

左上圆跟随实体手柄型号改变图标与颜色，右下圆显示实际输出。比如手里按的是 **×**，游戏收到的可以是 **A**。切换中再点一次，波纹从当前画面接着播放。通过方案管理可把游戏和启动器绑到同一方案，已绑定的程序不会被快捷添加抢走。

[双圆操作实录](docs/images/01-orb-demo.gif) · [一键绑定实录](docs/images/03-quick-bind.gif) · [整理方案线](docs/images/02-profiles-physics.gif)

### 2 · 不放下手柄，直接试震和换模式

轮盘两侧的按键按住发光，松开执行。十字键 **← / →** 分别测试左右马达，**↑ / ↓** 每次调整 10 个百分点。**□** 打开小面板，**△** 打开主面板，**×** 快捷添加，**○** 放弃本次输出和震动强度调整。[轮盘基础操作实录](docs/images/05-output-wheel.gif)

### 3 · USB 轮询率与回报率分开看

| USB 手柄 | 可选 Boost 档位 | 对应轮询间隔 |
| --- | --- | --- |
| DualSense（DS5，Full-Speed） | 500 / 1000 Hz | 2 / 1 ms |
| DualSense Edge（High-Speed） | 2000 / 4000 / 8000 Hz | 0.5 / 0.25 / 0.125 ms |

在「设备诊断」选择档位。首次使用需确认安装微软签名的 hidusbf，手柄会短暂重连。高频率可能增加 CPU 开销。**轮询更快不等于手柄每秒生成更多数据帧**：`USB · 1000 Hz · Boost 4000 Hz` 中，前者是实测回报率，后者是已生效的 USB 轮询目标。红幕会自动淡出，紫色雷达保留。

<p align="center"><img width="48%" src="docs/images/d2x-boost-confirm.webp" alt="红色待确认双圆保留 E 和 A 图标" /> <img width="48%" src="docs/images/d2x-boost-rate.webp" alt="超频生效后恢复原色，状态栏显示 Boost 4000 Hz" /></p>

### 4 · 让没有震动的游戏也有反馈

在「声音与反馈」里，按方案选择[绑定应用或系统声音](docs/images/d2x-audio-source.webp)，调节震动风格、灵敏度和阈值。只选游戏可避免聊天或音乐触发震动。

蓝牙映射支持 `0x31` 灯效、震动与自适应扳机反馈，以及由系统声音生成的 `0x32` 3 kHz HD 音圈触觉。它不是游戏原生 PS5 触觉轨道。不支持长报告时回退到 `0x31`；开启方案音频模拟后，优先使用该方案的音源。

### 5 · 关掉面板，保留映射

`D2X.exe` 管手柄和托盘，`D2X.UI.exe` 按需打开。正常托盘环境下，面板关闭且无待处理操作约 3 秒后，界面进程退出。**约 15 MB** 指[既有实测](docs/RAM-OPTIMIZATION-REPORT.md)中连接过界面后的空闲守护进程私有内存，不是打开面板时的总工作集。新配置默认静默启动、启用 Steam Input 兼容保护，HidHide 可用时默认接管；修改 Steam 忽略列表仍需确认。

## 安装版与便携版

| | 安装版 | 便携版 |
| --- | --- | --- |
| 使用 | 从 [Releases](https://github.com/Exusiai5kra/D2X/releases) 下载 `D2X-版本号-Setup.exe`，不要下载 Source code 代替安装包 | 下载 `D2X-版本号-Portable.zip`，完整解压到可写目录，运行 `D2X.exe`（已含 `portable.flag`） |
| 配置 | `%LOCALAPPDATA%\D2X` | 同目录的 `Data\`，各副本独立 |
| 自启与权限 | 支持登录自启；仅受保护安装支持一次授权 | 不注册登录自启，需要权限时单独确认 |

便携版的配置独立，驱动仍为系统组件。切换版本前先从托盘退出正在运行的 D2X。[安装、升级与排错指南](docs/GUIDE.zh-CN.md)

## 从源码构建

Windows x64、.NET 10 SDK 和 PowerShell。在仓库根目录执行，两个项目发布到同一目录：

```powershell
dotnet restore D2X.slnx --locked-mode
dotnet test D2X.slnx -c Release --no-restore
dotnet publish winui/D2X.csproj -c Release --no-restore -o work/local
dotnet publish src/D2X.Daemon/D2X.Daemon.csproj -c Release --no-restore -o work/local
```

启动 `work/local/D2X.exe`。打包、目录分工和验证要求见[构建与发布](docs/RELEASING.md)、[工程规范](docs/ENGINEERING-STANDARDS.md)与[维护手册](docs/D2X-维护操作手册.md)。

<details>
<summary>项目目录与分工</summary>

```text
D2X/
├── D2X.slnx                    Visual Studio 解决方案
├── Directory.Build.props       公共编译与目标平台配置
├── src/
│   ├── D2X.Core/               手柄输入、按键映射、震动、虚拟输出与 IPC 协议
│   └── D2X.Daemon/             无头后台守护进程 (D2X.exe，零 WinUI 依赖)
├── winui/                      WinUI 3 界面宿主 (D2X.UI.exe，按需拉起、关窗自毁)
│   ├── Controls/               双圆、轮盘、浮卡等复用控件
│   ├── Views/                  面板、设置页与 ComponentGallery
│   ├── Navigation/             焦点移动、手柄导航与窗口动效
│   └── Services/               IPC 客户端、托盘与系统集成
├── assets/                     应用图标、按键提示与托盘图标
├── tests/                      核心测试、热路径 0 分配测试、UI 回归与发布说明测试
├── installer/                  NSIS 安装包构建 (Build.ps1) 与隔离验收 (Verify.ps1)
├── scripts/                    内存实测 (Measure-Ram.ps1)、驱动校验与发布说明检查
├── docs/                       使用指南、工程规范、UI/RAM 审计报告与维护手册
└── .github/workflows/          CI、Nightly 预览自动构建与正式版发布流水线
```

</details>

## 致谢与许可

D2X 自有代码和文档采用 [MIT 许可证](LICENSE)。允许使用、修改、分发和商用，复制或分发软件的全部或实质性部分时须保留版权和许可声明。

双圆、主题与四声道触觉改编自 [AkiR1n/ControllerHelper](https://github.com/AkiR1n/ControllerHelper/tree/405ac38485d2557ddf773af7a29d73097366221f)，主页排版参考 [DualFusion](https://github.com/AkiR1n/DualFusion)。

本项目的 MIT 许可不替代第三方授权。改编代码中的上游部分、第三方贡献、图标、驱动和依赖的来源、适用条款及待确认事项见[第三方声明](THIRD-PARTY.txt)。
