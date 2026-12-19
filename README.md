<div align="center">
  <img src="assets/icons/controller.png" alt="D2X" width="88" />
  <h1>D2X</h1>
  <p><strong>两个圆看清映射，点一下切换输出。</strong></p>
  <p>D2X 是 Windows 11 上的 DualSense / DualSense Edge 映射工具。<br />用双圆查看输入与输出，为每款游戏记住手柄模式和键位。</p>

  <p>
    <a href="https://github.com/ExusiaiSkraCovenant/D2X/releases/latest">
      <img src="https://img.shields.io/github/v/release/ExusiaiSkraCovenant/D2X?label=Release&color=0078D4&style=flat-square" alt="Latest Release" />
    </a>
    <a href="https://github.com/ExusiaiSkraCovenant/D2X/releases">
      <img src="https://img.shields.io/github/downloads/ExusiaiSkraCovenant/D2X/total?label=Downloads&color=2EA44F&style=flat-square" alt="Downloads" />
    </a>
    <img src="https://img.shields.io/badge/Windows%2011-x64-0078D4?style=flat-square" alt="Windows 11 x64" />
    <img src="https://img.shields.io/badge/.NET%2010%20%7C%20WinUI%203-512BD4?style=flat-square" alt=".NET 10 WinUI 3" />
    <a href="https://github.com/ExusiaiSkraCovenant/D2X/actions/workflows/ci.yml">
      <img src="https://github.com/ExusiaiSkraCovenant/D2X/actions/workflows/ci.yml/badge.svg" alt="CI" />
    </a>
  </p>

  <p>
    <a href="#安装与升级"><strong>下载正式版</strong></a> ·
    <a href="https://github.com/ExusiaiSkraCovenant/D2X/releases?q=prerelease%3Atrue">预览版</a> ·
    <a href="#面板操作速查表">面板操作速查</a> ·
    <a href="docs/GUIDE.zh-CN.md">使用指南</a> ·
    <a href="CHANGELOG.md">更新日志</a> ·
    <a href="README.en.md">English</a>
  </p>

  <picture>
    <source media="(prefers-reduced-motion: reduce)" srcset="docs/images/d2x-home-dark.png" />
    <img src="docs/images/01-orb-demo.gif" width="880" alt="默认映射把 × 转成 Xbox 的 A；滚轮切换 DS4，点击右圆切回直连，两个圆合为一个空心圆" />
  </picture>

  <sub>动图录自 D2X 界面，使用模拟输入（画面顶部为演示提示） · <a href="docs/images/d2x-home-dark.png">深色静图</a> · <a href="docs/images/d2x-home.png">浅色静图</a></sub>
</div>

<br />

<table>
  <tr>
    <td width="25%" valign="top">
      <strong>双圆看清映射</strong><br />
      左上圆看实体输入，右下圆看实际输出；滚轮切模式、左键切直连，状态一目了然。
    </td>
    <td width="25%" valign="top">
      <strong>图形化方案画布</strong><br />
      点击浮动应用名即刻生成方案线，支持自由拖动、文字避让、一键整理与自动切换。
    </td>
    <td width="25%" valign="top">
      <strong>输出轮盘与快捷面板</strong><br />
      用键盘快捷键或手柄 <code>PS + Options</code> 打开轮盘；麦克风在快捷面板调节。
    </td>
    <td width="25%" valign="top">
      <strong>防冲突与恢复保护</strong><br />
      修改 Steam 设置前先备份。异常退出时，独立进程会尝试撤销手柄隐藏规则。
    </td>
  </tr>
</table>

## 两个圆看懂映射

左上圆显示实体手柄的输入，右下圆显示 D2X 的输出。动图开头的 **× → A**，就是 DualSense 输入映射到 Xbox 的例子。

- 把鼠标移到 **右下圆**，滚动滚轮切换输出；也可以直接在 **托盘图标** 上滚动切换，不必打开面板。
- 左键点一下 **右下圆**，两个圆合成一个空心圆，进入直连；再点一次，恢复之前的映射。
- 想核对每次按键？打开「实时按键」对比映射预览和实际提交（游戏是否识别仍需在游戏内确认）。

## 点一下游戏名，记住它需要的手柄

正在运行、尚未绑定的应用会以浮动小字出现在画布旁。用鼠标左键点一下游戏名，双圆旁就会长出一条线，线尾的名字就是一份可单独改键的游戏方案。

<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/images/03-quick-bind.gif" alt="选中浮动的极光远征，生成方案线；悬停时显示改名和删除按钮" /><br />
      <sub><strong>一键绑定</strong>：左键点击浮动应用名生成方案线，悬停可改名或删除</sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/images/02-profiles-physics.gif" alt="极光远征靠近疾速拉力时文字避让，移到圆面后松手回弹，最后整理方案线" /><br />
      <sub><strong>拖动的是位置，不是键位</strong>：自由拖动、文字避让、中键一键整理，拖出窗口松手删除</sub>
    </td>
  </tr>
</table>

**让它下次自动切换（以“平时直连，仅该游戏用 Xbox”为例）**：
1. 把「全局默认」设成 **直连**，把该游戏方案设成 **XInput**。
2. 在「方案管理」里把生效时机设为 **启动即生效，直到退出**。只在玩游戏时需要映射，也可以选「仅在前台时生效」。
3. 打开 **自动切换**（或在主面板中键点右下圆看到 **Auto**）。下次启动游戏自动切到 Xbox 360，退出且无其他匹配方案时恢复直连；手动选方案会关闭自动选择并短暂显示 **Off**。

> 悬停方案名可点铅笔原位改名（`Enter` 保存 / `Esc` 取消），点两次垃圾桶删除，或直接**拖出窗口松手删除**（可在「方案管理」中撤销）。

## 六种输出，怎么选？

| 游戏需要什么 | 选择哪种输出 |
| --- | --- |
| Xbox 手柄 | **XInput** 模拟 Xbox 360。 |
| 原生 DualSense 触觉或扳机 | **直连**。效果取决于游戏和连接方式。 |
| PlayStation 布局 | **DS4**，或搭配 HIDMaestro 使用虚拟 **DS5 / DSE**（虚拟手柄不能替代原生支持）。 |
| 键盘按键 | **键盘** 模式可给按键、扳机和触板按压区指定键位。 |

## 输出轮盘：切换模式，调节震动

- **用键鼠操作**：在「软件设置 → 通用 → 全局快捷键」为「输出轮盘」绑定组合键（如 `Ctrl + Shift + O`，默认未绑定）。呼出后滚动鼠标滚轮调节震动，每格 5 个百分点，左键点选模式即可同时应用输出和震动设置，点中心仅保存震动，点「取消」放弃。
- **用手柄操作**：默认按住 **`PS + Options`**，轮盘出现后松开；左摇杆推向目标模式并保持，右摇杆上下调震动，`R1` 试震，左摇杆回中确认，想取消就先按 `○` 再松开摇杆。

部分游戏只在启动时识别手柄，建议先选好输出再启动。日常也可以单击托盘图标打开快捷面板，切方案、调震动或控制麦克风。

<table>
  <tr>
    <td align="center" width="68%">
      <img src="docs/images/05-output-wheel.gif" alt="用自定义快捷键呼出轮盘，滚动调震动，左键点 DS4 切换" /><br />
      <sub><strong>输出轮盘</strong>：键鼠或手柄 <code>PS + Options</code> 随时切模式与震动</sub>
    </td>
    <td align="center" width="32%">
      <img src="docs/images/d2x-compact.png" alt="托盘快捷面板" /><br />
      <sub><strong>托盘快捷面板</strong>：切方案、调震动与麦克风</sub>
    </td>
  </tr>
</table>

### 只给一款游戏改键

点底部箭头展开「详细设置」，打开「按键映射」。核对标题中的方案名，点右侧目标键，再从浮卡中选择新键位（只想改单款游戏时，请先选中它的方案，不要改在「全局默认」上）。

<p align="center">
  <img src="docs/images/06-visual-polish.gif" width="840" alt="从盾牌绿色扩散到打开按键映射与选键浮卡" />
</p>

[静态截图：浅色主页](docs/images/d2x-home.png) · [深色主页](docs/images/d2x-home-dark.png) · [输出轮盘](docs/images/d2x-wheel.png) · [按键映射](docs/images/d2x-mapping.png)

## 面板操作速查表

<details>
<summary><strong>展开 27 项操作对照：鼠标、键盘与手柄</strong></summary>

<br />

目前以键鼠操作为主，手柄导航仍在完善。下表列出默认操作，**可设置**表示支持自定义、默认未绑定，**—** 表示没有对应的专用快捷键。

大部分快捷键都支持自定义。

| 操作 | 鼠标 | 键盘 | 手柄 |
| --- | --- | --- | --- |
| 打开快捷面板 | 单击托盘图标 | 可设置 | 可设置；Edge 可用 Fn |
| 打开完整面板 | 右键托盘 → 完整面板 | 可设置 | 可设置 |
| 切换大小面板 | 点「快捷面板」或「完整面板」 | — | Options |
| 暂停 / 恢复 | 中键点左上圆或直连单圆 | Ctrl + Alt + F12 | 可设置 |
| 主页试震 | 左键点左上圆 | — | — |
| 主页切换输出 | 在右下圆或托盘图标上滚动 | — | L1 / R1 |
| 直连 / 恢复映射 | 左键点右下圆或直连单圆 | — | — |
| 开关自动选方案 | 中键点右下圆 | — | — |
| 刷新 / 显隐应用名 | 刷新：右键点左上圆；显隐：右键点右下圆 | — | — |
| 定位控件 | 移动指针 | Tab / Shift + Tab | 方向键或左摇杆 |
| 自由移动光标 | 移动鼠标 | — | 按住 □ + 左摇杆 |
| 滚动列表 | 滚动滚轮 | — | 右摇杆上下 |
| 收起完整面板并返回游戏 | — | — | ○ + △ |
| 激活按钮 | 左键单击 | 聚焦后按空格 | × |
| 返回上层 | 点返回或关闭 | Esc；子页可用 Alt + ← | ○ |
| 绑定后台应用 | 点浮动应用名 | — | 选中后按 × |
| 拖动方案名 | 按住左键拖动，松开落位 | 拖动时按 Esc 取消 | 聚焦后长按 R2 + 左摇杆 |
| 整理方案线 | 中键点方案区空白处 | — | 完整面板主页按 L2 |
| 显示改名和删除 | 悬停方案名 | — | 聚焦方案名后按 △ |
| 确认 / 取消改名 | 点空白处保存 | Enter / Esc | × / ○ |
| 方案管理：立即应用 | 双击方案行 | 聚焦该行后按 Enter | 聚焦该行后短按 □ |
| 方案管理：打开选项 | 右键点方案行 | — | 聚焦该行后按 △ |
| 改键：监听输入 | 点「监听按键」 | — | 正向映射行短按 □ |
| 打开输出轮盘 | — | 可设置 | PS + Options |
| 轮盘：选模式 | 左键点模式，立即应用 | ← / ↑ 上一个，→ / ↓ 下一个 | 方向键或左摇杆指向 |
| 轮盘：调震动 | 上下滚动 | — | 右摇杆上下；R1 试震 |
| 轮盘：确认 / 取消 | 点中心 / 点「取消」 | Enter / Esc | × 或左摇杆回中 / ○ |

在「软件设置 → 通用 → 全局快捷键」里，可以分别为键盘和手柄设置暂停、快捷面板、完整面板和输出轮盘。单键触发的手柄全局快捷键需长按约半秒。DSE 的 Fn 需开启「用 Fn 呼出快捷面板」，且未被当前方案改键。轮盘的键盘操作需轮盘窗口获得焦点。

</details>

## 安装与升级

1. 在 **Windows 11 x64** 上前往 [Latest Release](https://github.com/ExusiaiSkraCovenant/D2X/releases/latest) 下载最新的 `D2X-版本号-Setup.exe`（约 56 MB，不需要单独安装 .NET）。
2. 运行安装包，按需确认 **ViGEmBus**、**HidHide** 的安装（已安装会自动跳过；直连和键盘模式无需虚拟手柄驱动；虚拟 DS5 / DSE 另需 HIDMaestro 并授予管理员权限）。一次使用一只手柄，首次连接建议用 USB。
3. 打开托盘快捷面板，确认实际输出后再启动游戏。如遇「未知发布者」提示，请先核对下载来源和 GitHub 发布页列出的 SHA-256；无法确认来源时不要运行。

## 常见问题

<details>
<summary><strong>游戏中按一下跳两格（重复输入）怎么办？开启全局接管会把手柄藏丢吗？</strong></summary>

1. 先排查是否同时运行了 Steam 输入、DS4Windows 或 DSX，不要让多个软件同时映射同一只手柄。
2. 如果确认冲突来自 Steam Input，彻底退出 Steam 后再切换「软件设置 → 通用 → Steam Input 兼容」。D2X 会先备份配置，关闭兼容选项时只移除它新增的条目。此设置也会影响同型号手柄和依赖 Steam Input 的游戏。
3. 仍有重复输入时再开启 HidHide 全局接管（仅作用于当前一只 DualSense / Edge 的游戏控制器接口）；D2X 会启动独立守护进程，主程序异常退出后会尝试恢复。若断电或两个进程同时退出，下次启动时会再次尝试。仍未恢复时，请按[使用指南](docs/GUIDE.zh-CN.md)排查。

</details>

<details>
<summary><strong>呼出 Win11 Game Bar 后手柄暂时无响应？</strong></summary>

使用 XInput 输出时，部分 Windows 11 版本打开 Game Bar 会暂停普通 HID 输入。D2X 会尝试用 Raw Input 读取同一只实体手柄，关闭叠加层后恢复原来的输入方式。

</details>

<details>
<summary><strong>从 ControllerHelper 0.x 升级？</strong></summary>

先关闭旧版登录启动并从托盘退出，再手动安装一次 D2X。安装版会复制缺少的用户设置，原文件保留；便携版 Data、管理员权限与全局接管不自动迁移。[详细步骤](docs/GUIDE.zh-CN.md)

</details>

## 反馈与开发

<details>
<summary>项目结构 · 修改功能时先看哪里？</summary>

```text
D2X/
├── D2X.slnx                用 Visual Studio 打开整个解决方案
├── Directory.Build.props   公共编译选项与目标平台
├── src/D2X.Core/           手柄输入、按键映射、震动和虚拟输出
├── winui/                  桌面程序、窗口和应用清单
│   ├── Controls/           双圆、轮盘等界面控件
│   ├── Views/              面板和设置页
│   ├── Navigation/         焦点移动与手柄导航
│   └── Services/           桌面集成和后台服务
├── assets/                 应用图标、按键提示和托盘图标
├── tests/                  核心测试、界面回归和发布说明测试
├── installer/              构建安装包、隔离解包和验收
├── scripts/                生成图标、校验驱动和整理发布说明
├── docs/                   使用指南、维护手册、演示图和历史版本说明
├── vendor/                 随程序分发的第三方组件及其许可
├── .github/                自动构建与发布、依赖更新和反馈模板
├── CHANGELOG.md            历史更新记录与手动补充说明
└── THIRD-PARTY.txt         第三方授权与致谢
```

改键逻辑从 [Mapping.cs](src/D2X.Core/Mapping.cs) 看起，主面板从 [Dashboard.xaml](winui/Dashboard.xaml) 看起。提交前按[构建与测试指南](docs/RELEASING.md)验证；合并 PR 和预览版转正见[维护操作手册](docs/D2X-维护操作手册.md)。

</details>

- [提交问题](https://github.com/ExusiaiSkraCovenant/D2X/issues/new/choose)：附上版本、手柄型号、USB / 蓝牙、输出模式和复现步骤。公开前请检查调试包中的个人信息。
- [使用指南](docs/GUIDE.zh-CN.md) · [构建、测试和发布](docs/RELEASING.md) · [第三方组件及致谢](THIRD-PARTY.txt) · [所有版本](https://github.com/ExusiaiSkraCovenant/D2X/releases)
