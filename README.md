<div align="center">

<img src="assets/icons/controller.png" alt="D2X" width="84">

# D2X

[![Release](https://img.shields.io/github/v/release/ExusiaiSkraCovenant/D2X?label=Release)](https://github.com/ExusiaiSkraCovenant/D2X/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/ExusiaiSkraCovenant/D2X/total?label=Downloads)](https://github.com/ExusiaiSkraCovenant/D2X/releases)
![Windows 11 x64](https://img.shields.io/static/v1?label=Windows&message=11%20x64&color=0078D4)
[![CI](https://github.com/ExusiaiSkraCovenant/D2X/actions/workflows/ci.yml/badge.svg)](https://github.com/ExusiaiSkraCovenant/D2X/actions/workflows/ci.yml)

**把 DualSense 和 DualSense Edge 用在 Windows 游戏里。**

[下载正式版](https://github.com/ExusiaiSkraCovenant/D2X/releases/latest) · [预览版](https://github.com/ExusiaiSkraCovenant/D2X/releases?q=prerelease%3Atrue) · [使用指南](docs/GUIDE.zh-CN.md) · [更新日志](CHANGELOG.md) · [English](README.en.md)

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/d2x-home-dark.png">
  <img alt="D2X 完整面板：左侧显示实际手柄，右侧显示游戏收到的输出" src="docs/images/d2x-home.png" width="840">
</picture>

</div>

把全局默认设成直连，只给不认 PS 手柄的游戏绑定 XInput。每个应用都能单独选择「切到前台时生效」或「运行期间生效」。后一种方式下，切出去回消息也不会改变输出。双圆分别显示实体手柄和实际输出，方便确认切换结果。

## 先选游戏需要的手柄

| 游戏场景 | 使用方式 |
| --- | --- |
| 只识别 Xbox 手柄 | 选 **XInput**，模拟 Xbox 360。 |
| 想保留游戏原生触觉和扳机效果 | 选 **直连**，让支持的游戏直接读取实体手柄。 |
| 需要 PlayStation 按键布局 | 选 **DS4**，或按需安装 HIDMaestro 使用 **DS5 / DSE**。 |
| 老游戏只认键盘 | 在 **键盘** 模式为按键、扳机和触板按压区指定键位。 |

按 **L1 / R1** 在主页轮换输出，或用 **PS + Options** 呼出轮盘。把游戏添加到方案中，下次启动就能自动切换。原生触觉与扳机效果取决于游戏和连接方式，虚拟输出不能替代原生支持。

<p align="center">
  <img src="docs/images/d2x-compact.png" height="316" alt="快捷面板">
  &nbsp;
  <img src="docs/images/d2x-wheel.png" height="316" alt="输出轮盘">
</p>

## 不放下手柄也能改键

点底部箭头打开详细设置。用摇杆或方向键移动，× 确认、○ 返回、△ 查看选项。在「按键映射」里直接选目标按键，或点「监听按键」后按下实体键。再到「实时按键」核对输入和实际提交。

<details>
<summary>查看改键界面</summary>

![按键映射浮卡与候选键](docs/images/d2x-mapping.png)

</details>

## 安装与升级

1. 在 **Windows 11 x64** 上下载 [Latest Release](https://github.com/ExusiaiSkraCovenant/D2X/releases/latest) 的 `D2X-版本号-Setup.exe`。不需要单独安装 .NET。
2. 运行安装包，按需确认 ViGEmBus、HidHide 的安装。DS5 / DSE 虚拟输出需另装驱动并授予管理员权限。一次使用一只手柄，首次连接建议用 USB。
3. 打开托盘面板，选择输出，再启动游戏。出现重复输入时先排查其他映射软件，再考虑启用盾牌。不要让多个软件同时映射同一只手柄。

<details>
<summary>从 ControllerHelper 0.x 升级？</summary>

先关闭旧版登录启动并从托盘退出，再手动安装一次 D2X。安装版会复制缺少的用户设置，原文件保留。便携版 Data、管理员权限与全局接管不自动迁移。[详细步骤](docs/GUIDE.zh-CN.md)

</details>

## 反馈与开发

- [提交问题](https://github.com/ExusiaiSkraCovenant/D2X/issues/new/choose)：附上版本、手柄型号、USB / 蓝牙、输出模式和复现步骤。公开前请检查调试包中的个人信息。
- [构建、测试和发布](docs/RELEASING.md) · [第三方组件及致谢](THIRD-PARTY.txt) · [所有版本](https://github.com/ExusiaiSkraCovenant/D2X/releases)
