# 更新日志 · Changelog

[更新日志规范与模板](docs/RELEASE_NOTES.md)

## 未发布

## D2X 1.2.0 · 音频模拟震动、有线超频、蓝牙原生 PS 与交互全面升级

现在可以让手柄跟随指定游戏的声音震动，也能为 DualSense 和 DualSense Edge 分别设置 USB 轮询率。第一次使用时，向导会帮你选择所需驱动；只用直连，跳过安装即可。

### 🛠️ 修复与优化

- 未以管理员身份运行时，DS5 / DSE 不再因权限不足自动切到 Xbox。面板保留灰色的索尼输出图标并提示「未就绪」，同时解除对实体手柄的隐藏。（[#58](https://github.com/Exusiai5kra/D2X/pull/58)）
- 在右下圆滚动只切换映射模式，不再误切到直连；点击仍可切换直连。（[#48](https://github.com/Exusiai5kra/D2X/pull/48)）
- 快速反复点击盾牌时，波纹从当前半径和透明度平滑反向，不再跳回起点。（[#48](https://github.com/Exusiai5kra/D2X/pull/48)）
- 大面板切换明暗主题时，先绘制当前页面，等虹膜动画结束后再同步隐藏页面和窗口边框，减少闪烁与卡顿。（[#57](https://github.com/Exusiai5kra/D2X/pull/57)）
- 点击「快捷添加」后，虚线在原位转为方案引线，不再先跳到面板底部。（[#57](https://github.com/Exusiai5kra/D2X/pull/57)）
- 大小面板和输出轮盘统一采用 Windows 11 原生 DWM 圆角与主题边框，减少黑边和亮边。无标题栏窗口的边框与背景规范已写入 `docs/ENGINEERING-STANDARDS.md`。（[#56](https://github.com/Exusiai5kra/D2X/pull/56)、[#57](https://github.com/Exusiai5kra/D2X/pull/57)）
- 全新安装和新建方案默认直连，默认静默启动。检测到 HidHide 时默认开启接管，记住手动关闭的选择，直连时不隐藏手柄。（[#44](https://github.com/Exusiai5kra/D2X/pull/44)）
- 项目链接统一指向 [Exusiai5kra/D2X](https://github.com/Exusiai5kra/D2X)。中英文主页重新排版，结合操作实录和驱动对照表，方便查找设置步骤。（[#55](https://github.com/Exusiai5kra/D2X/pull/55)）

### ✨ 新功能

- 在「声音与反馈」按方案开启音频模拟震动。使用 WASAPI 进程环回只捕获绑定应用的声音，或切换到系统环回，再按喜好调整震动风格、灵敏度和触发阈值。（[#42](https://github.com/Exusiai5kra/D2X/pull/42)）
- 蓝牙原生 PS 体验通过 `0x31` 增强灯效、震动和自适应扳机反馈，并通过 `0x32` 将系统声音转换为 3 kHz 双声道触觉流。适配器不支持长报告时自动回退；方案已开启音频模拟震动时优先使用方案设置。（[#46](https://github.com/Exusiai5kra/D2X/pull/46)）
- 在设备诊断中分别保存 USB 有线超频档位：DualSense 支持 500 / 1000 Hz，DualSense Edge 支持 2000 / 4000 / 8000 Hz。主页单独显示实测回报率与 Boost 目标轮询率，方便对照 DSE 的实际报告频率。（[#45](https://github.com/Exusiai5kra/D2X/pull/45)、[#49](https://github.com/Exusiai5kra/D2X/pull/49)、[#54](https://github.com/Exusiai5kra/D2X/pull/54)）
- 首次开启超频时可一键安装随包的微软签名 `hidusbf.sys`，缺少文件时从官方获取并校验。驱动绑定手柄的 `MI_03`（`HidUsb`）接口，不改动复合父设备或音频接口。（[#45](https://github.com/Exusiai5kra/D2X/pull/45)、[#51](https://github.com/Exusiai5kra/D2X/pull/51)、[#52](https://github.com/Exusiai5kra/D2X/pull/52)）
- 在左上圆或直连单圆上连续向上滚动三次，圆面变红后点击确认开启超频，向下滚动三次再点击可关闭。确认时保留手柄图标，生效后红色背景自动淡出，反向操作时波纹平滑衔接。（[#45](https://github.com/Exusiai5kra/D2X/pull/45)、[#48](https://github.com/Exusiai5kra/D2X/pull/48)、[#52](https://github.com/Exusiai5kra/D2X/pull/52)、[#54](https://github.com/Exusiai5kra/D2X/pull/54)）
- 按 `PS + Options` 打开输出轮盘，用左侧十字键分别试震或按 10% 调节强度；右侧按键可打开快捷面板、完整面板或快捷添加，按 ○ 取消本次调整。（[#47](https://github.com/Exusiai5kra/D2X/pull/47)）
- 安装后首次启动的三步向导采用原生圆角窗口，用图标演示常用操作，并检测 ViGEmBus、HidHide、HIDMaestro 和 hidusbf，按需引导安装。仅用直连可跳过，之后可从设备诊断重新打开。（[#53](https://github.com/Exusiai5kra/D2X/pull/53)、[#57](https://github.com/Exusiai5kra/D2X/pull/57)）
- 使用 `/PROTECTED` 受保护安装的本机管理员可在「软件设置 → 通用 → 运行权限」授权一次，通过当前账户的计划任务启动 D2X，后续启动无需重复确认 UAC。普通安装版及便携版仍按需申请权限。（[#50](https://github.com/Exusiai5kra/D2X/pull/50)）
- 右键托盘图标，在采用 Windows 11 原生圆角和阴影的 WinUI 3 菜单中查看当前方案和输出、打开大小面板、暂停或恢复转换。（[#48](https://github.com/Exusiai5kra/D2X/pull/48)、[#56](https://github.com/Exusiai5kra/D2X/pull/56)）
- 非全局方案生效时，点击程序名即可将应用加入当前方案；全局默认方案下仍会新建独立方案。（[#43](https://github.com/Exusiai5kra/D2X/pull/43)）
- 左上圆的图标与配色会跟随实体手柄型号变化，直连单圆也会采用对应的手柄颜色。（[#48](https://github.com/Exusiai5kra/D2X/pull/48)）

### 👷 构建者

- [@Exusiai5kra](https://github.com/Exusiai5kra) — 开发音频与蓝牙反馈、USB 超频、驱动向导、受保护安装和轮盘操作，修复窗口、方案与输出状态问题，并重写双语主页。（[#42](https://github.com/Exusiai5kra/D2X/pull/42)、[#43](https://github.com/Exusiai5kra/D2X/pull/43)、[#44](https://github.com/Exusiai5kra/D2X/pull/44)、[#45](https://github.com/Exusiai5kra/D2X/pull/45)、[#46](https://github.com/Exusiai5kra/D2X/pull/46)、[#47](https://github.com/Exusiai5kra/D2X/pull/47)、[#48](https://github.com/Exusiai5kra/D2X/pull/48)、[#49](https://github.com/Exusiai5kra/D2X/pull/49)、[#50](https://github.com/Exusiai5kra/D2X/pull/50)、[#51](https://github.com/Exusiai5kra/D2X/pull/51)、[#52](https://github.com/Exusiai5kra/D2X/pull/52)、[#53](https://github.com/Exusiai5kra/D2X/pull/53)、[#54](https://github.com/Exusiai5kra/D2X/pull/54)、[#55](https://github.com/Exusiai5kra/D2X/pull/55)、[#56](https://github.com/Exusiai5kra/D2X/pull/56)、[#57](https://github.com/Exusiai5kra/D2X/pull/57)、[#58](https://github.com/Exusiai5kra/D2X/pull/58)）

## D2X 1.1.0 · 双进程极低占用与全项目 UI 统一

本次正式版将后台核心引擎与 WinUI 3 界面彻底拆分，在保留完整视觉动效与交互体验的前提下，将托盘常驻私有内存从超过 100 MB 降至 ~10–17 MB，同时完成了全项目 UI/UX 统一打磨与一系列稳定性修复。

### 🛠️ 修复与优化
- 拆分为无头守护进程 `D2X.exe`（零 WinUI 依赖）与按需拉起 `D2X.UI.exe`（关窗回托盘 3 秒自动退出释放内存），配合 `--gamebar-monitor` 按需门控与懒加载，后台常驻私有内存降低 88%–92%（[#31](https://github.com/Exusiai5kra/D2X/pull/31)）
- 统一全项目 UI 令牌、圆角描边与明暗主题，完善 `ComponentGallery` 实时主题同步与交互预览，并新增可执行工程规范 `docs/ENGINEERING-STANDARDS.md` 与内存实测脚本 `scripts/Measure-Ram.ps1`（[#31](https://github.com/Exusiai5kra/D2X/pull/31)）
- 修复双进程/便携版模式下申请管理员权限重启报「重启参数无效」的问题（[#32](https://github.com/Exusiai5kra/D2X/pull/32)）
- 统一快捷面板操作按钮底色与悬停效果、修复底部栏悬停背景消失、快捷面板直连圆环泛光截断与工具浮卡明暗分界线（[#26](https://github.com/Exusiai5kra/D2X/pull/26)、[#27](https://github.com/Exusiai5kra/D2X/pull/27)、[#28](https://github.com/Exusiai5kra/D2X/pull/28)、[#30](https://github.com/Exusiai5kra/D2X/pull/30)）
- 修复 Xbox Game Bar 无响应时启动后无法打开面板的问题，并加固 HID 超时隔离与设备恢复逻辑（[#19](https://github.com/Exusiai5kra/D2X/pull/19)、[#25](https://github.com/Exusiai5kra/D2X/pull/25)）

### ✨ 新功能
- 方案管理支持单击应用直接绑定，无需再额外点击「添加」（[#29](https://github.com/Exusiai5kra/D2X/pull/29)）
- 托盘滚轮切换输出新增原生轻量 GDI+ 胶囊提示，切换模式无需唤醒 WinUI 进程（[#31](https://github.com/Exusiai5kra/D2X/pull/31)）

### 👷 构建者
- [@Exusiai5kra](https://github.com/Exusiai5kra) — 双进程架构内存优化、全项目 UI/UX 统一、管理员重启修复、多场景交互与构建发布流水线加固（[#19](https://github.com/Exusiai5kra/D2X/pull/19)、[#25](https://github.com/Exusiai5kra/D2X/pull/25)、[#26](https://github.com/Exusiai5kra/D2X/pull/26)、[#27](https://github.com/Exusiai5kra/D2X/pull/27)、[#28](https://github.com/Exusiai5kra/D2X/pull/28)、[#29](https://github.com/Exusiai5kra/D2X/pull/29)、[#30](https://github.com/Exusiai5kra/D2X/pull/30)、[#31](https://github.com/Exusiai5kra/D2X/pull/31)、[#32](https://github.com/Exusiai5kra/D2X/pull/32)）

## D2X 1.0.0 · 首个正式版

**从 1.0.0 开始，ControllerHelper 正式更名为 D2X。**

一款游戏只认 Xbox 手柄，另一款游戏要直连才能体验 DualSense 的自适应扳机。换个游戏，手柄还是那一只，输出却得跟着换。

D2X 的首个正式版把这件事放到了主面板上：**点一下游戏名，选好它需要的输出，开启自动切换。** 下次启动游戏时用哪种手柄、切到桌面时要不要保留映射，都可以按游戏分别设置。

**[下载 D2X 1.0.0 安装包](https://github.com/Exusiai5kra/D2X/releases/download/v1.0.0/D2X-1.0.0-Setup.exe)** · Windows 11 x64 · DualSense / DualSense Edge

> **从 ControllerHelper 0.x 升级？** 这次请手动安装。先保留旧版配置，等 D2X 读到你的方案后再卸载旧版。具体步骤见下文。

### 从 0.1.0 到 1.0，最大的变化在主面板

0.1.0 的双圆用来对照输入和输出。到了 1.0，**双圆周围就是你的游戏列表**。浮动的小字是还没绑定的应用，连上线的名字是已经建好的方案。

![点击浮动的「极光远征」，双圆旁生成一条以游戏名命名的方案线](https://raw.githubusercontent.com/Exusiai5kra/D2X/b8695aca06c88cc5eb91929b750a70b0250e3b14/docs/images/03-quick-bind.gif)

*演示录自 D2X 界面，使用模拟输入。*

- **点一下就能绑定。** 点击正在运行的游戏名，就能为它建立独立方案。检测到全屏游戏时可以快捷添加；游戏没开，也可以从「新建方案」浏览可执行文件。
- **在面板内拖动，不会改变键位。** 把常玩的游戏放在一起，附近的文字会让开。拖到圆面上松手，名字会滑回外围。想重新排整齐，用鼠标中键点方案区空白处。
- **改名不用离开主页。** 悬停方案名，点铅笔原位编辑。点垃圾桶后图标变红，再点一次确认。**拖出窗口松手会直接删除方案**，误删可在「方案管理」中撤销。

### 同一份方案，每个应用可以有自己的生效时机

启动器和游戏本体可以共用一套改键，也能分别决定什么时候启用它。例如，把启动器设为「仅在前台时生效」，把游戏本体设为「启动即生效，直到退出」。这样，启动器留在后台不再占用方案，游戏中途切出去回消息也能保持原来的输出。

**试试让一款游戏自动切到 Xbox：** 把「全局默认」设为直连，给游戏方案选择 XInput，再在「方案管理」中开启自动切换。游戏退出后，如果没有其他匹配的应用，D2X 就恢复直连。

在「方案管理」里，**单击选中编辑，双击立即应用**。手动选用方案会关闭自动选择。双圆状态下，中键点右下圆就能重新开启，圆内会短暂显示 **Auto**。

### 旧版常用操作，现在在哪里？

| 想做什么 | 1.0.0 的操作 |
| --- | --- |
| 切换输出 | 在右下圆或托盘图标上滚动。左键点右下圆切到直连，双圆合成一个空心圆；再点一次恢复映射。 |
| 暂停或恢复 | 中键点左上圆或直连单圆。直连暂停后，单圆变灰、背光熄灭。 |
| 只给当前游戏改键 | 在底部「详细设置 → 按键映射」核对方案名，点目标键选择新键位，或点「监听按键」录入。 |
| 调声音和震动 | 单击托盘图标，在快捷面板调震动和麦克风。「声音与反馈」还可单独调手柄扬声器；无法确认声道时该项不可用。 |
| 排查按键不符 | 在「实时按键」区分映射预览、实际提交和原生直连。实际提交表示 D2X 已发出输入，不代表游戏一定收到。 |

**临时换输出，用轮盘。** 默认按住 **PS + Options**，等轮盘出现后松开。左摇杆指向目标并保持，右摇杆上下调震动，按 **R1** 试震。左摇杆回中确认，或在回中前按 **○** 取消。键鼠用户可在「软件设置 → 通用 → 全局快捷键」为轮盘绑定组合键，再用滚轮调震动、左键选输出。

### 性能与稳定性

- 修复已有全屏应用运行时，D2X 可能在加载「一键添加」按钮时闪退的问题。
- 减少后台应用扫描和方案匹配的开销。设备状态没变化时，两个面板不再反复刷新相同的文字和图标。
- 面板隐藏后停止不再可见的动画，收起实时按键页时释放日志行控件。连续拖动磨砂滑块时，跳过过期的模糊计算。
- 修复暂停后恢复映射时双圆短暂变空心的问题，避免把重连误看成断开。

### 安装与迁移

**首次安装**：运行 [D2X-1.0.0-Setup.exe](https://github.com/Exusiai5kra/D2X/releases/download/v1.0.0/D2X-1.0.0-Setup.exe)，不要下载 Source code 代替安装包。安装器按需提供 ViGEmBus 和 HidHide。直连和键盘模式不需要虚拟手柄驱动；虚拟 DS5 / DSE 另需 HIDMaestro 和管理员权限。

**从 ControllerHelper 0.x 升级：**

1. 建议先导出方案备份。关闭旧版的登录启动，从托盘退出旧版。
2. 手动运行上方安装包。仓库和程序已更名，旧更新器可能无法完成这次升级。
3. D2X 安装版首次启动时，会从旧版配置目录复制缺少的方案、外观、扳机、通用和更新设置。**保留原文件，不覆盖已有 D2X 设置**。便携版的 `Data` 目录不在自动迁移范围内。
4. 核对方案后再卸载旧版。全局接管、管理员权限和登录启动按需重新开启。后续可在「软件设置 → 关于」检查更新。

[使用指南](https://github.com/Exusiai5kra/D2X/blob/v1.0.0/docs/GUIDE.zh-CN.md) · [面板操作速查](https://github.com/Exusiai5kra/D2X#面板操作速查表) · [反馈问题](https://github.com/Exusiai5kra/D2X/issues/new/choose) · [与 0.1.0 对比](https://github.com/Exusiai5kra/D2X/compare/v0.1.0...v1.0.0)

### English · D2X 1.0.0

**ControllerHelper is now D2X.** This is the first stable release under the D2X name, for DualSense and DualSense Edge on Windows 11 x64.

- **Your games now live on the dashboard.** Click a running game’s name to create a profile. Drag names to arrange them and middle-click empty space to tidy up. Dropping a profile outside the window deletes it; you can undo this in Profile Manager.
- **Activation is now per app.** A launcher can use a profile only in the foreground while the game keeps it until exit. In Profile Manager, click to edit or double-click to apply. Applying manually turns off automatic switching.
- **Switch outputs without leaving the game.** Hold PS + Options until the wheel opens, then release the buttons. Aim with the left stick, adjust rumble with the right, and let the left stick return to center to apply. Press Circle before centering to cancel.
- **Less background work.** This release reduces app scanning and redundant redraws, releases hidden log rows and fixes a startup crash when a fullscreen app is already running.

**Upgrading from 0.x:** Disable the old app’s login startup, exit it from the tray and [run the installer manually](https://github.com/Exusiai5kra/D2X/releases/download/v1.0.0/D2X-1.0.0-Setup.exe). D2X copies missing settings without overwriting existing files. Portable `Data` folders are not migrated automatically. Check your profiles before uninstalling ControllerHelper, then re-enable controller hiding, elevation and login startup if needed.

## 0.1.0 · 手柄轮盘与实时按键

**拿起手柄就能切输出、调震动、查改键。** 按住 PS + Options，等轮盘出现后松开。左摇杆指向目标，回中确认。右摇杆调震动，R1 试震，圆圈键取消。

- **双圆仪表板**　左上是实体手柄，右下是实际输出。点击左上试震，点击右下切换直连，在双圆上滚动可切换六种模式。快捷面板同步显示。
- **按键对照**　新按键从左侧进入。日志用手柄图标逐行显示同一次提交的输入与输出、按住时长和提交时间。
- **游戏方案**　核对最近的前台程序，点「一键绑定」。在仪表板选择「生效方案」会立即应用，独立编辑仍在「方案管理」。
- **手柄导航**　左摇杆移动磁吸光标，按住方块键自由移动，右摇杆滚动。焦点在侧栏时用肩键翻页，主面板按三角键和圆圈键返回游戏。
- **震动强度**　修复轮盘试震和持续震动不跟随当前强度的问题。直连时原生震动由游戏控制。USB 直连可尝试四声道触觉测试。

升级前建议导出方案。首次启动会显示协议和可跳过的图示引导。独立日志入口移至仪表板。切换输出可能使手柄重连，直连下游戏仍能收到按键。

### English · 0.1.0

Hold PS + Options to open the output wheel. Release the buttons, point the left stick at a mode and return to center to apply it. Adjust rumble with the right stick, test with R1 or cancel with Circle.

The dashboard and quick panel share six output modes and live button prompts. Bind the last foreground game, check the active profile, and compare physical input with submitted output in the dashboard log. Hold Square for a free cursor. Triangle + Circle dismisses the full panel.

Export your profiles before upgrading. First launch shows the agreement and an optional illustrated tour. Direct mode passes input to the game and leaves native rumble under its control.

## 0.0.6

这版可以直接用手柄改键。想让同一款游戏的启动器和游戏本体共用按键设置，在「方案管理」里把两个程序加到同一个方案即可。

### 从 0.0.5 升级

- 保留原有的单应用方案、名称和改键。建议先导出全部方案备份，尤其是准备回退旧版时。旧版无法完整表示多应用绑定。导入会替换全部方案，操作前会提示确认。
- 完整面板默认打开仪表板。改键在左侧「按键映射」，震动强度在「反馈与音频」。快捷面板原来的震动滑块换成了自动切换开关。
- 「直连」保留面板操作和实时读数。游戏仍可能收到同一次按键。要停止读取，请暂停转换，用鼠标或托盘恢复。

### 方案与实际输出

- 「方案管理」列出全部方案、绑定应用、输出型号和生效状态。可以新建、改名、重置、导入导出，或在确认后删除整个方案。全局方案受保护。
- 「添加应用」把运行中的程序或选中的 .exe 加到当前方案。重名应用按完整路径区分，悬停可查看路径。移动已有绑定需要确认。每个应用可单独解绑，最后一个解绑后仍保留方案和改键。
- 「编辑方案」决定改动保存到哪里。「当前生效」可手动指定方案，也可在列表点「立即生效」。手动选择期间可以编辑其他方案，恢复自动切换或重启后按原偏好匹配。
- 自动切换优先匹配前台应用。常驻方案会保持到最后一个绑定进程退出，再回到其他符合条件的方案。全部退出后恢复全局默认。也可选「仅在前台时生效」。手动指定的游戏方案检测到绑定程序运行后，最后一个退出时也会解除手动选择。
- 键盘输出根据同一方案的全部绑定检查前台应用。未绑定的独立方案不会向任意窗口发键。导入检查重复绑定，调试包中的方案摘要隐藏新增的程序路径。

### 手柄导航和改键

- 方向键或左摇杆移动，× 确认，○ 逐级返回。子页返回到对应导航图标，△ 定位设置，创建键展开或收起侧栏，L1 / R1 切页，Options 切换面板。下拉框可浏览后确认或取消，滑块支持撤销。
- Edge 左右 Fn 可开关快捷面板，保留已映射的 Fn。设备需能单独上报 Fn。「软件设置 → 通用」可分别关闭手柄导航和 Fn 呼出。用手柄操作面板时虚拟输出回中，松开按键再继续游戏。
- 按键表支持按输入或输出查找，分普通、组合、长按三层。选中输出后按 □ 监听实体键，或在详情里手动选键。冲突时可交换或共用。监听时可录入 ○ 和创建键。快捷面板也能改键。
- 焦点框平滑移动，滚动后重新对齐，在列表边缘裁剪。修复开关被跳过、菜单分隔线占焦点、弹窗无法操作、返回后焦点丢失和重复描边。解除绑定和删除默认选中取消。

### 仪表板、测试和外观

- 仪表板显示设备型号、连接方式、回报率、电量和实际输出，可快捷切换映射输出。五张卡片支持显示、隐藏、排序和恢复默认。默认显示设备与方案，可加快捷入口、操作日志和死区预览。布局在本机各方案间共用。
- 操作日志卡片和独立窗口共用记录。两处都隐藏后停止记录。直连和暂停时不记按键。日志时间表示软件提交输出的时间。
- 「摇杆与扳机 → 测试死区」暂停手柄导航、Fn 和切页，按 ○、Esc 或点返回退出。直连时可看两根摇杆和 L2 / R2 的原始读数，未生效的映射置灰，仍可预调。
- 侧栏可折叠，收起后悬停显示名称。右下角悬浮区显示实际输出、生效方案和保存状态。统一卡片、圆角、图标、深浅色对比度和页面过渡，移除鼠标跟随光效。按键图标使用 Kenney Input Prompts（CC0）。
- 快捷面板可反复开关，拖动后再次打开回到鼠标所在屏幕右下角。托盘和任务栏图标跟随实际输入输出，刷新失败会重试。暂停按钮上半部表示输入，下半部表示输出。
- 界面字体覆盖主面板、快捷面板、弹窗、菜单和日志，图标保留专用字体。应用背景新增填充、适应、拉伸、平铺、居中和跨区，支持实时切换，保留磨砂、透明度和深色压暗。跨区以多屏桌面为一张画布，不修改系统壁纸。

### English

**Upgrading from 0.0.5** keeps existing profiles and mappings. Export a backup before going back to an older build. Older versions cannot represent multiple apps per profile. Import replaces all profiles after confirmation.

- **Profiles** — Add a launcher and a game to the same profile, move an app with confirmation, or unlink it without losing your mappings. Delete a profile separately. The global profile is protected. Keyboard output checks all bound foreground paths. Imports reject duplicate bindings and diagnostic summaries omit app paths.
- **Activation** — Edit one profile while another stays active. Pin a profile from the dashboard or profile list. Automatic switching favors the foreground app, then an eligible running profile, then the global default. Once a pinned game has run, closing its last bound process clears the override. Foreground-only mode remains available.
- **Controller navigation** — Navigate with the D-pad or left stick. Cross confirms, Circle backs out to the sidebar, Triangle focuses Settings, Create toggles the sidebar, L1/R1 change pages and Options switches panels. Edge Fn toggles the quick panel when reported separately and free of mappings. Both controls can be disabled in General. Virtual output returns to neutral during panel navigation.
- **Remapping** — Browse by input or output across normal, chord and hold layers. Press Square to listen, or pick a button manually. Swap or share a binding from either panel. Fixed focus clipping, skipped toggles, menu separators, dialog navigation and focus restoration. Destructive dialogs start on Cancel.
- **Dashboard and logs** — Reorder or hide device, profile, shortcut, log and dead zone cards. The log card and separate window share one history. Recording stops when both are hidden. Logs show submission time. Direct and paused modes skip logging.
- **Direct mode** — Preview raw sticks and triggers while mappings are dimmed. Dead zone testing suspends navigation, Fn and page changes until Circle, Esc or Return. Games may still receive physical input in Direct mode. Pause stops reading the controller.
- **Windows and appearance** — Collapsible navigation, animated focus and page changes, grouped mappings with Kenney icons, and a floating status display. The quick panel reopens at the bottom right of the current monitor. Its auto-switch toggle replaces the rumble slider, now under Feedback & audio. Tray and taskbar icons track live devices and retry failed updates. The pause button uses matching colors.
- **Fonts and backgrounds** — Apply your font to both panels, menus, dialogs and logs. Choose Fill, Fit, Stretch, Tile, Center or Span for the app background, with blur and dimming preserved. Windows wallpaper is unchanged.

## 0.0.5

第一次装，连上 PS5 手柄后，等快捷面板显示「Xbox 已连接」就能进游戏了。默认模拟 Xbox 360 手柄，不用先绑定游戏。游戏本身支持 DualSense 的话，点「直连」就行。

从旧版升级，原来的方案、游戏绑定和 PS 键设置都会保留。0.0.4 的更新入口还在「调试与支持」，升到这版后移到了「关于」。

### 这次改了什么

- 方案能改名了。点完整面板标题旁的铅笔就能改，留空保存会恢复原名。
- 快捷面板只留了 Xbox 和直连两种输出。DS4、DS5、DSE 和键盘移到了完整面板的「其他」里。
- 新方案按 PS 键默认不会弹出任何窗口。需要呼出 Game Bar 的话，可以在「按键映射」里改。
- 现在能分清「手柄已连上电脑」和「Xbox 转换已就绪」了。托盘图标也会跟着手柄和输出模式变化。感谢 [@AkiR1n](https://github.com/Exusiai5kra/D2X/pull/5) 画的新图标。
- 只开快捷面板时不记录按键。完整面板的日志会随窗口高度调整行数，鼠标移上去时，底色和文字之间也留了些空隙。

### 修复

- 部分 Windows 11 电脑打开 Game Bar 后，虚拟 Xbox 手柄会断开。现在这段时间会继续从同一只手柄读取输入。
- 调整了鼠标跟随光效的计算方式，移除了上次崩溃时调用的 WinUI 查询。安装后也会通知 Windows 刷新图标。

### English

On a fresh install, connect your PS5 controller and wait for **Xbox 已连接** in the tray panel. You're ready to play. For games with native DualSense support, choose **直连** (Direct).

Upgrading keeps your profiles, game bindings and PS button settings. In 0.0.4, check for updates under **调试与支持**. In 0.0.5, updates have moved to **关于** (About).

- Click the pencil next to a profile name to rename it. Clear the field and save to restore the original name.
- The quick panel now offers Xbox and Direct. You'll find DS4, DS5, DSE and keyboard output under **其他** in the full panel.
- The PS button no longer opens anything by default in new profiles. You can still assign it to Game Bar.
- The panel shows when Windows sees the controller and when Xbox output is ready. Thanks to [@AkiR1n](https://github.com/Exusiai5kra/D2X/pull/5) for the new tray icons.
- The quick panel alone no longer logs button presses. The full panel log fits the available space.
- Fixed a disconnect when opening Game Bar on some Windows 11 systems. Also changed how the hover effect works after a WinUI crash and added an icon refresh during setup.
