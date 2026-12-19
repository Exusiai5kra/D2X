
<div align="center">
  <img src="src/controller.png" alt="D2X" width="88" />
  <h1>D2X</h1>
  <p><strong>Windows 10 / 11 原生 DualSense / DualSense Edge 手柄工具</strong></p>
  <p>按游戏自动切换输出模式 · 基于双圆的直觉交互 · 直连保留原生扳机与四声道触觉</p>

  <p>
    <a href="https://github.com/ExusiaiSkraCovenant/D2X/releases/latest">
      <img src="https://img.shields.io/github/v/release/ExusiaiSkraCovenant/D2X?label=Release&color=0078D4&style=flat-square" alt="Latest Release" />
    </a>
    <a href="https://github.com/ExusiaiSkraCovenant/D2X/releases">
      <img src="https://img.shields.io/github/downloads/ExusiaiSkraCovenant/D2X/total?label=Downloads&color=2EA44F&style=flat-square" alt="Downloads" />
    </a>
    <img src="https://img.shields.io/badge/Windows%2010%20%2F%2011-x64-0078D4?style=flat-square" alt="Windows 10 / 11 x64" />
    <img src="https://img.shields.io/badge/.NET%2010%20%7C%20WinUI%203-512BD4?style=flat-square" alt=".NET 10 WinUI 3" />
  </p>

  <p>
    <a href="https://github.com/ExusiaiSkraCovenant/D2X/releases/latest"><strong>下载正式版</strong></a> ·
    <a href="https://github.com/ExusiaiSkraCovenant/D2X/releases">预览版</a> ·
    <a href="docs/GUIDE.zh-CN.md">使用指南</a> ·
    <a href="CHANGELOG.md">更新日志</a> ·
    <a href="README.en.md">English</a>
  </p>
</div>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/d2x-home-dark.png" />
    <source media="(prefers-color-scheme: light)" srcset="docs/images/d2x-home.png" />
    <img src="docs/images/d2x-home.png" alt="D2X 完整面板：左侧显示实际手柄，右侧显示游戏收到的输出" width="880" />
  </picture>
</p>

## 为什么做 D2X？

在 Windows 上用 PS5 手柄玩游戏，经常要面对割裂的体验：老游戏和 XGP 游戏只认 Xbox 手柄，原生大作又希望关掉映射、完整保留自适应扳机与细腻震动，来回开关映射软件既打断沉浸感，还容易遇到按键冲突。

**D2X** 基于 **WinUI 3 / .NET 10** 打造，目标只有一件事：**让 DualSense 和 DualSense Edge 在 Windows 上像原生外设一样省心**。

- **按游戏自动切模式**：为每款游戏绑定专属方案，启动游戏自动生效，退出自动恢复默认模式。
- **基于双圆的直觉交互**：主界面以左右双圆核心呈现「实体手柄输入」与「游戏实际输出」，支持直接点击、滚轮滚动切换等符合直觉的轻量交互，高频调节无需层层翻菜单。
- **轻巧常驻的快捷体验**：自带托盘快捷面板与环形输出轮盘，切方案、调震动、控麦克风一气呵成。
- **开箱即用的单文件安装**：安装包约 56 MB，无需单独安装 .NET，自带所需驱动引导（已安装会自动跳过），卸载保留配置。

## 四种输出模式，覆盖所有 PC 游戏场景

| 你遇到的问题 | 推荐输出模式 | 效果说明 |
| --- | --- | --- |
| 游戏只识别 Xbox 手柄（老游戏 / XGP 等） | **XInput** | 模拟 Xbox 360 手柄，兼容性最广。 |
| 游戏原生支持 PS5 手柄，想要完整震动与扳机阻力 | **直连** | 停止虚拟映射，让游戏直接读取实体手柄。 |
| 游戏支持 PlayStation 键位提示 | **DS4 / DS5 / DSE** | 直接切 DS4；按需安装 HIDMaestro 可启用虚拟 DS5 / Edge。 |
| 远古游戏只认键鼠 | **键盘模式** | 支持将按键、扳机与触控板按压区域映射为键盘按键。 |

<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/images/d2x-wheel.png" alt="输出轮盘" height="320" /><br />
      <sub><strong>输出轮盘</strong>：轻量环形切模式，不打断游戏节奏</sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/images/d2x-compact.png" alt="快捷面板" height="320" /><br />
      <sub><strong>托盘快捷面板</strong>：双圆直观状态，快速切方案与调节震动/麦克风</sub>
    </td>
  </tr>
</table>

## 单游戏改键与实时核对

点击底部箭头展开详细设置，为单款游戏单独改键，不污染「全局默认」：

1. 选中目标游戏方案，进入 **「按键映射」**。
2. 在改键浮卡中直接选取目标按键，或点击 **「监听按键」** 按下实体键完成录入。
3. 在 **「实时按键」** 中核对「映射预览」与「实际提交」，确认无误即可进游戏。

<details>
<summary>展开查看按键映射界面</summary>
<br />
<p align="center">
  <img src="docs/images/d2x-mapping.png" alt="按键映射浮卡与候选键" width="820" />
</p>
</details>

## 怎么下载与安装

软件目前支持 **Windows 10 / 11（64 位）**，支持有线和蓝牙连接的 **PS5 普通版（DualSense）** 与 **精英版（DualSense Edge）** 手柄（1000Hz 超频和四声道触觉振动需要插线使用）。

- **下载方式**：前往 [Releases](https://github.com/ExusiaiSkraCovenant/D2X/releases/latest) 下载最新的 `D2X-1.0.0-Setup.exe`（约 56 MB，无需单独安装 .NET，安装包内已自带 ViGEmBus / HidHide 驱动引导，装过的会自动跳过；虚拟 DS5 / DSE 另需 HIDMaestro 与管理员权限）。
- **首次运行提示**：因为是个人开源项目、没有购买商业签名证书，第一次点开安装包时系统可能会弹「未知发布者」拦截，点击 **「更多信息 → 仍要运行」** 即可。
- **排查重复输入**：若游戏中出现「按一下跳两格」，先关闭 Steam 输入、DS4Windows、DSX 等其他映射工具，避免多软件同时接管同一只手柄；仍冲突时再开启 HidHide 盾牌隐藏实体设备。

<details>
<summary>从旧版 ControllerHelper 0.x 升级</summary>

1. 先在旧版中关闭「登录时启动」，并从系统托盘完全退出旧版进程。
2. 手动运行一次新版 `D2X-Setup.exe` 完成安装。
3. 安装版会自动复制缺少的用户配置并保留原文件；便携版 `Data`、管理员权限与全局接管需手动重新确认。详见 [使用指南](docs/GUIDE.zh-CN.md)。

</details>

## 反馈与参与开发

- **遇到问题或游戏适配需求**：欢迎提交 [Issue](https://github.com/ExusiaiSkraCovenant/D2X/issues)，请附上 **D2X 版本、手柄型号、USB / 蓝牙、输出模式及复现步骤**。公开上传调试包前，请自行检查并移除个人信息。
- **更多文档**：[完整使用指南](docs/GUIDE.zh-CN.md) · [构建、测试与发布流程](docs/RELEASING.md) · [第三方组件及致谢](THIRD-PARTY.txt) · [历史版本](https://github.com/ExusiaiSkraCovenant/D2X/releases)
