<div align="center">
  <img src="assets/icons/controller.png" alt="D2X" width="88" />
  <h1>D2X</h1>
  <p><strong>两个圆看清映射，点一下切换输出，后台常驻仅 ~10–17 MB。</strong></p>
  <p>专为 Windows 11 打造的 DualSense / DualSense Edge 视觉化手柄映射工具。<br />无头守护进程后台轻量常驻，WinUI 3 界面按需拉起、关窗即释放，兼顾原生质感与极致低占用。</p>

  <p>
    <a href="https://github.com/ExusiaiSkraCovenant/D2X/releases/latest">
      <img src="https://img.shields.io/github/v/release/ExusiaiSkraCovenant/D2X?label=Release&color=0078D4&style=flat-square" alt="Latest Release" />
    </a>
    <a href="https://github.com/ExusiaiSkraCovenant/D2X/releases">
      <img src="https://img.shields.io/github/downloads/ExusiaiSkraCovenant/D2X/total?label=Downloads&color=2EA44F&style=flat-square" alt="Downloads" />
    </a>
    <img src="https://img.shields.io/badge/Windows%2011-x64-0078D4?style=flat-square" alt="Windows 11 x64" />
    <img src="https://img.shields.io/badge/.NET%2010%20%7C%20WinUI%203-512BD4?style=flat-square" alt=".NET 10 WinUI 3" />
    <img src="https://img.shields.io/badge/Idle%20RAM-~10--17%20MB-107C10?style=flat-square" alt="Idle RAM ~10-17 MB" />
    <a href="https://github.com/ExusiaiSkraCovenant/D2X/actions/workflows/ci.yml">
      <img src="https://github.com/ExusiaiSkraCovenant/D2X/actions/workflows/ci.yml/badge.svg" alt="CI" />
    </a>
  </p>

  <p>
    <a href="#安装与升级"><strong>下载正式版</strong></a> ·
    <a href="https://github.com/ExusiaiSkraCovenant/D2X/releases?q=prerelease%3Atrue">预览版</a> ·
    <a href="#面板操作速查表">操作速查</a> ·
    <a href="docs/GUIDE.zh-CN.md">使用指南</a> ·
    <a href="docs/RAM-OPTIMIZATION-REPORT.md">内存实测报告</a> ·
    <a href="CHANGELOG.md">更新日志</a> ·
    <a href="README.en.md">English</a>
  </p>

  <picture>
    <source media="(prefers-reduced-motion: reduce)" srcset="docs/images/d2x-home-dark.png" />
    <img src="docs/images/01-orb-demo.gif" width="880" alt="双圆实时演示：默认把 × 转成 Xbox A，滚轮切换 DS4，点击右圆切回直连，两圆合为一个空心圆" />
  </picture>

  <sub>实录动图（使用模拟输入，顶部为演示提示） · <a href="docs/images/d2x-home-dark.png">深色静图</a> · <a href="docs/images/d2x-home.png">浅色静图</a></sub>
</div>

<br />

## 为什么选择 D2X？

<table>
  <tr>
    <td width="25%" valign="top">
      <strong>双进程极致低占用</strong><br />
      无头守护进程 <code>D2X.exe</code> 零 WinUI 依赖常驻后台（~10–17 MB 私有内存）；<code>D2X.UI.exe</code> 关闭回托盘 <strong>3 秒自动退出</strong>，100% 归还图形与 XAML 内存。
    </td>
    <td width="25%" valign="top">
      <strong>双圆直觉映射</strong><br />
      左上圆看实体输入，右下圆看实际输出。滚轮秒切 6 种输出，左键一键直连/恢复；在托盘图标上滚轮切模式更无需拉起 UI。
    </td>
    <td width="25%" valign="top">
      <strong>物理方案画布</strong><br />
      正在运行的游戏以浮动小字出现在画布旁，点一下即生成专属方案线；支持自由拖动、文字避让、中键一键整理与按游戏自动切换。
    </td>
    <td width="25%" valign="top">
      <strong>防冲突与崩溃自愈</strong><br />
      Steam Input 兼容改前自动备份；HidHide 全局接管配独立 <code>--filter-guard</code> 守护，异常退出时自动尝试撤销隐藏规则。
    </td>
  </tr>
</table>

---

## 核心亮点与实录演示

### 1. 两个圆看懂输入与输出

左上圆实时显示实体手柄的原始输入，右下圆显示 D2X 实际输出。开篇动图中的 **× → A**，正是 DualSense 默认映射到 Xbox 360 的直观反馈。

- **滚轮切模式**：鼠标移到 **右下圆** 或直接悬停 **系统托盘图标** 滚动滚轮即可切换输出（托盘切换由原生轻量胶囊提示，完全不唤醒 WinUI 进程）。
- **左键切直连**：单击右下圆，双圆合二为一进入 **直连**（保留游戏原生触觉与自适应扳机）；再点一次立即恢复之前的映射。
- **实时按键核对**：随时打开「实时按键」对照映射前后的输入与提交状态。

### 2. 点一下游戏名，记住它专属的手柄方案

正在运行且尚未绑定的游戏会作为浮动标签出现在画布旁。**左键单击游戏名**，双圆旁即长出一条连线，形成该游戏独立的键位与输出方案。

<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/images/03-quick-bind.gif" alt="点击浮动游戏名一键生成方案线，悬停显示改名与删除" /><br />
      <sub><strong>一键绑定</strong>：左键点击浮动应用名生成方案线，悬停可原位改名或删除</sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/images/02-profiles-physics.gif" alt="方案标签自由拖动、靠近自动避让、中键一键整理" /><br />
      <sub><strong>拖动位置不改键位</strong>：自由排布、自动文字避让、中键一键整理，拖出窗口松手删除</sub>
    </td>
  </tr>
</table>

**典型用法（平时直连，仅指定游戏自动切 Xbox）**：
1. 「全局默认」保持 **直连**，给目标游戏方案选择 **XInput**。
2. 在「方案管理」中将生效时机设为 **启动即生效，直到退出**（或仅在前台生效）。
3. 开启 **自动切换**（或中键点右下圆看到 **Auto**）。此后启动游戏自动切 Xbox 360，退出后自动恢复直连。

### 3. 输出轮盘、快捷面板与手柄直控

无需切出游戏找窗口：用键鼠快捷键或手柄组合键随时呼出 **输出轮盘** 切换模式与震动强度，或通过托盘 **快捷面板** 快速切方案、调节震动与麦克风。

<table>
  <tr>
    <td align="center" width="66%">
      <img src="docs/images/05-output-wheel.gif" alt="呼出输出轮盘，滚动调震动，点选 DS4 切换" /><br />
      <sub><strong>输出轮盘</strong>：自定义快捷键或手柄 <code>PS + Options</code> 呼出，滚轮 / 右摇杆调震动</sub>
    </td>
    <td align="center" width="34%">
      <img src="docs/images/d2x-compact.png" alt="托盘快捷面板" /><br />
      <sub><strong>托盘快捷面板</strong>：切方案、调震动与麦克风</sub>
    </td>
  </tr>
</table>

<details>
<summary><strong>展开查看：手柄直接导航面板实录演示</strong></summary>
<p align="center">
  <img src="docs/images/04-pad-nav.gif" width="820" alt="使用手柄摇杆与按键直接在 D2X 面板中移动焦点、切换输出与面板" />
</p>
</details>

### 4. 单游戏精细改键与统一 Fluent 视觉

展开底部「详细设置 → 按键映射」，确认标题中的方案名后即可为单款游戏独立改键。点击目标键弹出选键浮卡，支持按键、扳机、触板与背键映射。

<p align="center">
  <img src="docs/images/06-visual-polish.gif" width="840" alt="从状态光波扩散到打开按键映射与选键浮卡" />
</p>

<sub>静态截图：<a href="docs/images/d2x-home.png">浅色主页</a> · <a href="docs/images/d2x-home-dark.png">深色主页</a> · <a href="docs/images/d2x-wheel.png">输出轮盘</a> · <a href="docs/images/d2x-mapping.png">按键映射</a></sub>

---

## 双进程轻量架构与内存实测

传统 WinUI 3 单进程工具即使隐藏到托盘，仍会长期占住 100–200+ MB 私有内存。D2X 将**手柄核心引擎**与 **WinUI 3 界面**彻底解耦：

| 运行状态 | 活跃进程 | Private 私有内存 | 说明 |
| --- | --- | ---: | --- |
| **优化前单进程基线（托盘挂机）** | `D2X` + `--gamebar-monitor` | ~118.7–122.0 MiB | WinUI 3 / XAML / D3D11 无法卸载 |
| **优化后后台托盘常驻（待机）** | 仅 `D2X.exe`（无头守护进程） | **9.9–16.9 MiB** | 零 WinUI 依赖；非 Xbox 路由时 `--gamebar-monitor` 自动为 0 |
| **关闭面板回托盘（3 秒后）** | `D2X.UI.exe` 自动退出 | **降幅 88%–92%** | 100% 释放 WinUI 3 / XAML / DComp / D3D11 内存 |

> 完整复现脚本与拆解数据见 [scripts/Measure-Ram.ps1](scripts/Measure-Ram.ps1) 与 [docs/RAM-OPTIMIZATION-REPORT.md](docs/RAM-OPTIMIZATION-REPORT.md)。

---

## 六种输出模式速览

| 游戏需求 | 推荐输出 | 说明 |
| --- | --- | --- |
| Xbox 手柄兼容 | **XInput** | 模拟标准 Xbox 360 手柄，兼容绝大多数 PC 游戏 |
| 原生 DualSense 触觉与自适应扳机 | **直连** | 零干预透传物理手柄（效果取决于游戏与连接方式） |
| PlayStation 键位提示 | **DS4** / 虚拟 **DS5 · DSE** | 虚拟 DS5 / DSE 搭配 HIDMaestro 使用（需管理员权限） |
| 键鼠专属游戏或自定义快捷键 | **键盘** | 可将按键、扳机与触板按压区映射为任意键盘键位 |

## 面板操作速查表

<details>
<summary><strong>展开 6 项常用操作：鼠标、键盘与手柄</strong></summary>

| 操作 | 鼠标 | 键盘 | 手柄 |
| --- | --- | --- | --- |
| 切换大小面板 | 点「快捷面板」或「完整面板」 | — | `Options` |
| 切换输出 | 在右下圆或托盘图标上滚动滚轮 | — | 主页按 `L1` / `R1` |
| 直连 / 恢复映射 | 左键点右下圆或直连单圆 | — | — |
| 开关自动选方案 | 中键点右下圆 | — | — |
| 打开输出轮盘 | — | 可自定义 | `PS + Options` |
| 打开快捷面板 | 单击托盘图标 | 可自定义 | 可自定义；DSE 可用 `Fn` |

在「软件设置 → 通用 → 全局快捷键」中绑定全局快捷键。DSE 使用 `Fn` 时需开启「用 Fn 呼出快捷面板」且当前方案未改键 `Fn`。

</details>

---

## 安装与升级

1. 在 **Windows 11 x64** 前往 [Latest Release](https://github.com/ExusiaiSkraCovenant/D2X/releases/latest) 下载 `D2X-版本号-Setup.exe`（自包含 .NET 10 与 Windows App SDK，开箱即用）。
2. 首次启动时在新手引导中按需安装 **ViGEmBus** / **HidHide**（也可跳过，在「软件设置 → 设备诊断」重新打开；直连与键盘模式无需虚拟手柄驱动；虚拟 DS5 / DSE 另需 HIDMaestro 与管理员权限）。
3. 如遇 Windows SmartScreen 提示，请核对下载来源与 GitHub Release 页面公布的 **SHA-256** 校验值后再运行。

## 常见问题

<details>
<summary><strong>游戏中按一下跳两格（重复输入）？开启全局接管会把真实手柄藏丢吗？</strong></summary>

1. 先确认没有同时开启 Steam Input、DS4Windows 或 DSX 映射同一只手柄。
2. 如冲突来自 Steam Input，先彻底退出 Steam，再开启「软件设置 → 通用 → Steam Input 兼容」（修改前自动备份配置，关闭时仅撤销 D2X 写入的条目）。
3. 仍有重复输入时再开启 **HidHide 全局接管**。D2X 会启动独立 `--filter-guard` 进程，主进程异常退出时自动尝试恢复隐藏规则；断电等极端情况也会在下次启动时尝试恢复，或按 [使用指南](docs/GUIDE.zh-CN.md) 排查。

</details>

<details>
<summary><strong>呼出 Win11 Game Bar 后手柄短暂无响应？</strong></summary>

在 XInput 模式下，部分 Windows 11 版本打开 Game Bar 会暂停普通 HID 输入。D2X 会在检测到激活 Xbox 输出时自动启用 `--gamebar-monitor`，通过 Raw Input 接管同一只实体手柄并在关闭叠加层后恢复。

</details>

<details>
<summary><strong>从旧版 ControllerHelper 0.x 升级？</strong></summary>

先关闭旧版开机自启并从托盘退出，再手动安装一次 D2X。安装版会自动迁移缺失的方案与偏好设置并保留原文件；便携版 Data、管理员权限与全局接管需手动确认。详见 [使用指南](docs/GUIDE.zh-CN.md)。

</details>

---

## 架构、规范与开发

<details>
<summary><strong>项目结构 · 贡献与工程规范</strong></summary>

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

- **工程红线与协作规范**：[docs/ENGINEERING-STANDARDS.md](docs/ENGINEERING-STANDARDS.md)（架构边界、UI 令牌、Gallery 门禁、内存预算与合并前必检命令）
- **UI/UX 审计报告**：[docs/UI-UX-AUDIT-REPORT.md](docs/UI-UX-AUDIT-REPORT.md)
- **内存优化与实测报告**：[docs/RAM-OPTIMIZATION-REPORT.md](docs/RAM-OPTIMIZATION-REPORT.md)
- **构建、发布与维护手册**：[docs/RELEASING.md](docs/RELEASING.md) · [docs/D2X-维护操作手册.md](docs/D2X-维护操作手册.md)

</details>

<p align="center">
  <a href="docs/RELEASING.md">构建与发布</a> ·
  <a href="docs/ENGINEERING-STANDARDS.md">工程规范</a> ·
  <a href="https://github.com/ExusiaiSkraCovenant/D2X/issues/new/choose">反馈问题</a> ·
  <a href="THIRD-PARTY.txt">第三方声明</a>
</p>
