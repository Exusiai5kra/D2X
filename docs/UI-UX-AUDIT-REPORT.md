# D2X 全项目 UI/UX 统一性检查与优化报告

> 本报告覆盖 D2X 主应用（快捷面板、完整面板、工作区、设置页、映射编辑器、弹窗与浮卡、托盘输出提示、输出轮盘）以及 `ComponentGallery` 组件画廊的全面 UI/UX 统一性审计与代码落地结果（R1 & R2）。

---

## 1. 统一设计令牌清单（Unified Design Token Inventory）

### 1.1 表面与边框令牌（`ProtocolTheme.cs` & `Dashboard.xaml` & `App.xaml`）

| 令牌 / 符号 | 浅色模式 (Light) | 深色模式 (Dark) | 高对比度回退 | 定义位置 |
| --- | --- | --- | --- | --- |
| **窗口基础底色** (`SurfaceBase`) | `#FFF3F3F3` (`243,243,243`) | `#FF202020` (`32,32,32`) | 系统主题背景 | `ProtocolTheme.SurfaceBase` / `App.SetTheme` |
| **卡片表面** (`CardSurface` / `Card`) | `#FFFFFFFF` / `CardBackgroundFillColorDefaultBrush` | `#FF2B2B2E` (`43,43,46`) / `CardBackgroundFillColorDefaultBrush` | 系统对比色 | `ProtocolTheme.CardSurface` / `Dashboard.xaml` |
| **卡片描边** (`CardBorder` / `Card`) | `CardStrokeColorDefaultBrush` (`#0F000000`, `1px`) | `CardStrokeColorDefaultBrush` (`#18FFFFFF`, `1px`) | 系统前景色 | `ProtocolTheme.CardBorder` / `Dashboard.xaml` |
| **浮卡表面** (`FloatingSurface`) | `#FFFBFBFC` (`251,251,252`) | `#FF323235` (`50,50,53`) | `SystemControlBackgroundAltHighBrush` | `ProtocolTheme.FloatingSurface` / `FloatingCard` |
| **浮卡描边** (`FloatingBorder`) | `#1C808080` (`1px`) | `#2AFFFFFF` (`1px`) | 系统对比描边 | `ProtocolTheme.FloatingBorder` / `FloatingCard` |
| **胶囊浮层** (`CapsuleSurface` / `CapsuleBorder`) | `#FFFFFFFF` / `#1E000000` (`1px`) | `#FF303034` (`48,48,52`) / `#2AFFFFFF` (`1px`) | `UIColorType.Background` / `Foreground` | `ProtocolTheme.CapsuleSurface` / `CapsuleBorder` |
| **命令控件表面** (`ActionSurface` / `ActionEdge`) | `#0E000000` / `Transparent` | `#16FFFFFF` / `Transparent` | `SystemColorButtonFaceColor` / `ButtonTextColor` | `App.xaml` ThemeDictionaries |
| **弱填充胶囊** (`ControlMetrics.Pill`) | `#0E000000` | `#16FFFFFF` | `Transparent` + `1px` 边框 | `ControlMetrics.Pill` |

### 1.2 主题色传播令牌（`Palette.cs`）

- 单一来源：`Dashboard.PaletteKeys`（20 个画刷键，覆盖 `SliderTrackValueFill*`、`SliderThumbBackground`、`ToggleSwitchFillOn*`、`ToggleSwitchStrokeOn*`、`ToggleSwitchKnobFillOn*`、`SelectorBarItemSelectedBorderBrush`、`AccentButtonBackground*`、`AccentButtonForeground*`）。
- 统一更新函数：`Dashboard.ApplyAccentResources(ResourceDictionary resources, Color color)`，前景对比色统一使用 `Dashboard.AccentInk(color)`（WCAG 相对亮度阈值 `(l + 0.05)^2 > 0.0525` 切换黑/白前景色）。
- 主界面（`Dashboard.ApplyAccent`）与组件画廊（`ComponentGallery.ApplyAccent`）共享同一 `ApplyAccentResources` 逻辑，并在切换深浅色或拖动 Gallery `ColorPicker` 时实时同步。

### 1.3 圆角、尺寸与间距令牌（`ControlMetrics.cs` & `App.xaml`）

| 令牌 | 数值 (DIP) | 适用对象 |
| --- | --- | --- |
| `CommandHeight` / `RowHeight` | `40` | 命令按钮、`TextBox`、`PageComboBox`、悬浮底栏 (`DockPill` / `CompactDockPill`)、`QuickAction`、列表行 |
| `Radius` (`DockRadius`) | `20` | 40px 高胶囊按钮、输入框、底栏、`QuickSchemeSurface`、下拉菜单项 |
| `OverlayCornerRadius` | `14` | `Card`、`FloatingCard`、`InputPreview.Card`、下拉弹层、`Expander` / Gallery 卡片 |
| `Icon` / 圆形图标半径 | `32 × 32` (`r = 16`) | 标题栏图标（`Pin`、`Hide`、`MinimizePanel`、`MaximizePanel`、`ClosePanel`）、`BackToProfile`、`GalleryBrowser.back`、`GamePicker.RefreshButton`、底栏工具图标、嵌入式 `InputPreview` 操作图标 |
| 间距阶梯 | `Tight=4` / `Gap=8` / `GroupGap=12` / `SectionGap=16` | 行内控件间距、分组内边距、表单分区间隔 |
| 设置页容器边距 | `Page.Margin = (24, 0, 20, 0)` | 全屏设置页左右留白，确保右侧 `ToggleSwitch` 与垂直滚动条保留充足安全间隙 |

### 1.4 按钮与交互控件样式规范（`App.xaml` & `ControlMetrics.cs`）

- **标准命令按钮**：`CommandButton`（无边框 `ActionSurface`，`MinHeight=40`，`CornerRadius=20`，`Padding=14,0`）。
- **标准命令开关按钮**：`CommandToggleButton`（与 `CommandButton` 完全对齐的 `ToggleButton` 样式）。
- **底栏/快捷主操作按钮**：`ControlMetrics.QuickAction`（基于 `CommandButton` + `DockToggleTemplate`，`BorderThickness=0`，高对比度自动回退 `1px` 边框）。
- **圆形图标按钮 / 开关图标**：`ControlMetrics.RoundIcon` + `SubtleButtonStyle`（`Button`）或 `SubtleToggleButtonStyle`（`ToggleButton`），统一 `MinWidth=0, MinHeight=0, Width=32, Height=32, CornerRadius=16, BorderThickness=0, Padding=0`。
- **焦点与动效**：`ControlMetrics.FocusWithin`（仅键盘/手柄导航显示 2px 内聚焦点环，高对比度交由系统绘制）；悬浮状态使用 `DockToggleTemplate`（10%/18% 前景叠加）或 `CardCommandTemplate`（13%/23% 叠加）。

### 1.5 文字层级（Typography Scale）

| 层级 | 字号 (px) | 字重 | 用途 |
| --- | --- | --- | --- |
| 页面标题 | `22` | `SemiBold` | `SectionTitle`（设置页）、`InputPreview.Title` |
| 设备 / 指标名称 | `21` | `SemiBold` | `Dashboard.Metric`（`InputModel`、`OutputModel`） |
| 分组标题 | `16` | `SemiBold` | 工具浮层标题、设置分组 `Header`、卡片标题 |
| 正文与主操作 | `14` | `Normal` | 常规正文、`QuickAction` |
| 方案与次级按钮 | `13` | `Normal` / `SemiBold` | `MiniName`、`Hint`、`KeyLine`、胶囊列表行 |
| 说明与辅助状态 | `12` | `Normal` | `Dashboard.Minor`、次要状态与辅助提示 |

---

## 2. 逐项 UI/UX 一致性检查与修改落地清单

| ID | 区域 / 视图 | 发现的不一致问题 | 根因分析 | 统一修复方案 | 修改文件与精确符号 | 状态 |
| --- | --- | --- | --- | --- | --- | --- |
| **UX-01** | Gallery 主题底色 | Gallery 背景为 `Rgb(30,30,32)` / `Rgb(243,243,245)`，与主界面 `Rgb(32,32,32)` / `Rgb(243,243,243)` 有肉眼可见色差 | 两处硬编码独立 RGB 值，未抽取共享表面令牌 | 新增 `ProtocolTheme.SurfaceBase(dark)` 并让 `ComponentGallery.Theme` 与 `OutputWheel.ApplyTheme` 统一引用 | `winui/Models/ProtocolTheme.cs` (`SurfaceBase`)<br>`winui/Views/ComponentGallery.cs` (`Theme`)<br>`winui/Controls/OutputWheel.cs` (`ApplyTheme`) | 已落地 |
| **UX-02** | Gallery 主题色传播 | Gallery 中 `AccentButton`、`ToggleSwitch`、`PageSlider`、`ProgressBar` 及 Gallery 托管 `CommandDialog` 显示默认系统紫，且不随 `ColorPicker` 联动 | `ComponentGallery.Root.Resources` 未注册 `PaletteKeys`，`Theme()` 与 `ColorPicker.ColorChanged` 未刷新画刷 | 提取 `Dashboard.ApplyAccentResources`，在 `ComponentGallery` 构造时注册 `PaletteKeys` 并在 `Theme()` 与 `ColorPicker.ColorChanged` 实时同步 `app.Accent` 与自选色 | `winui/Models/Palette.cs` (`PaletteKeys`, `ApplyAccentResources`, `ApplyAccent`)<br>`winui/Views/ComponentGallery.cs` (`ComponentGallery`, `ApplyAccent`, `Theme`, `Basics`) | 已落地 |
| **UX-03** | Gallery 返回按钮 | `GalleryBrowser.back` (`32×32`, `r=16`) 呈现默认外框线，与主界面 `Dashboard.BackToProfile` 无边框轻图标不一致 | `back` 使用默认 `Button` 样式，未套用 `SubtleButtonStyle` 与 `ControlMetrics.RoundIcon` | 为 `back` 套用 `SubtleButtonStyle` 并调用 `ControlMetrics.RoundIcon(back)`（统一 `BorderThickness=0`、`MinHeight=0`） | `winui/Views/GalleryBrowser.cs` (`back`, `BuildShell`)<br>`winui/Controls/ControlMetrics.cs` (`RoundIcon`) | 已落地 |
| **UX-04** | Gallery 卡片描边与目录瓦片 | Gallery 详情卡片缺少 `1px` `CardStrokeColorDefaultBrush` 描边，目录瓦片 `tiles` 混用默认 `Button` 边框与主题画刷 | `ComponentGallery.Add` 与 `GalleryBrowser.Register` 未绑定统一的 `cardStroke` / `CardSurface` 令牌 | 新增 `ProtocolTheme.CardSurface` / `CardBorder`，为 `card` 与 `tiles` 统一设置 `BorderThickness=1` + `cardStroke` + `tile` | `winui/Models/ProtocolTheme.cs` (`CardSurface`, `CardBorder`)<br>`winui/Views/ComponentGallery.cs` (`cardStroke`, `Add`, `Theme`)<br>`winui/Views/GalleryBrowser.cs` (`Register`) | 已落地 |
| **UX-05** | Gallery 规范示例控件截断 | `MetricSample()` 中 `PageComboBox` 在 `Width=128` (`Padding=14,0,32,0`) 下将 `"当前方案"` 截断为 `"当前方…"` | 固定宽度未计入 32px 右侧箭头内边距及 125%/150% DPI 文本测量余量 | 将 `MetricSample` 中的 `PageComboBox` 宽度调整为 `156` | `winui/Views/ComponentGallery.cs` (`MetricSample`) | 已落地 |
| **UX-06** | Gallery 快捷键网格对齐 | `Dialogs()` 快捷键行使用 `Cells(3, ...)` 均分且未拉伸按钮，与设置页 `ShortcutSettings.BuildShortcuts()` 结构不一致 | Gallery 单独用简易 `Cells(3)` 拼接，未复用 `146px` 标签列 + 双等分拉伸列 + 表头布局 | 重写 `Dialogs()` 快捷键网格为表头（`操作 / 键盘 / 手柄`）+ `146px` 标签列 + 双 `HorizontalAlignment.Stretch` 按钮列 | `winui/Views/ComponentGallery.cs` (`Dialogs`) | 已落地 |
| **UX-07** | Gallery 组件覆盖度 (R2) | 缺少**托盘输出提示 (`ToastWindow` 胶囊)** 与**面板卡片及悬浮底栏 (`Card` / `DockPill` / `QuickAction`)** 预览，且 `文字层级` 标题示例如 `24 px` 而非实际 `22 px` | 新增托盘胶囊与新版底栏控件后未同步补充到 Gallery | 在 `Navigation()` 新增交互式 `托盘输出提示` 卡片（可切换输出模式并重播进场动画），在 `Basics()` 新增 `面板卡片与悬浮底栏` 卡片，修正字体表为 `22 px` | `winui/Views/ComponentGallery.cs` (`Navigation`, `Basics`) | 已落地 |
| **UX-08** | 快捷/完整面板切换按钮统一 | 完整面板 `Quick` 使用默认 `Button` 模板 + `CardStrokeColorDefaultBrush` 边框，而快捷面板 `Full` 使用无边框 `DockToggleTemplate` | `Dashboard.xaml` 中的 `Quick` 未调用 `ControlMetrics.QuickAction` 且残留独立样式属性 | 在 `Dashboard.xaml` 与 `Workspace.CreateWorkspace` 中对 `Quick` 统一应用 `ControlMetrics.QuickAction`（保留右对齐与 `MinWidth=98`） | `winui/Dashboard.xaml` (`Quick`)<br>`winui/Views/Workspace.cs` (`CreateWorkspace`) | 已落地 |
| **UX-09** | 弹窗刷新图标按钮 | `GamePicker.RefreshButton` 缺失 `SubtleButtonStyle` 与 `BorderThickness=0`，与其它 32×32 圆形图标不一致 | 直接构造裸 `Button` 并手工指定尺寸 | 调用 `ControlMetrics.RoundIcon(RefreshButton)` 并设置 `SubtleButtonStyle` | `winui/Controls/GamePicker.cs` (`GamePicker`) | 已落地 |
| **UX-10** | 状态切换按钮样式退化 | `AxisPreview.AxisTest` 与 `HeroCard.PreviewKeys` 在关闭测试/预览时回退到 `DefaultButtonStyle`（带边框且高度/圆角不一致）而非 `CommandButton` | 状态切换分支误写为 `"DefaultButtonStyle"` | 两者统一回退为 `"CommandButton"` 样式 | `winui/Controls/AxisPreview.cs` (`SetAxisTest`)<br>`winui/Controls/HeroCard.cs` (`SetKeyPreview`) | 已落地 |
| **UX-11** | 键位选择器与弹窗命令按钮 | `Editor.KeyPicker`、`KeyboardPage` 主按钮及弹窗网格瓦片、`BindingList.ActionButton` 构造裸 `Button`，背景/边框/状态不统一 | 多处手工拼装 `new Button` 属性而未继承 `CommandButton` / `SubtleButtonStyle` | 分别统一为 `ControlMetrics.Command`、`SubtleButtonStyle` + `ControlMetrics.Pill`、`CommandButton` 样式（保留高亮选中边框） | `winui/Views/Editor.cs` (`KeyPicker`, `KeyboardPage`)<br>`winui/Controls/BindingList.cs` (`ActionButton`) | 已落地 |
| **UX-12** | `InputPreview` 与标题栏 `ToggleButton` 样式 | 独立版 `Freeze` 缺 `BorderThickness="0"` 与统一内边距；`Card` 圆角 `12` 与全局 `14` 不一致；嵌入版 `Freeze` 与标题栏 `Pin` 未套用无边框轻图标样式 | `SubtleButtonStyle` 仅支持 `Button` 导致 `ToggleButton` 无法复用，XAML 缺专用 `ToggleButton` 样式 | 在 `App.xaml` 新增 `CommandToggleButton` 与 `SubtleToggleButtonStyle`，应用于 `Freeze`（独立/嵌入）与 `Pin`，并将 `InputPreview.Card` 改为 `CornerRadius="14"` | `winui/App.xaml` (`CommandToggleButton`, `SubtleToggleButtonStyle`)<br>`winui/Dashboard.xaml` (`Pin`)<br>`winui/InputPreview.xaml` (`Freeze`, `Card`)<br>`winui/InputPreview.xaml.cs` (ctor) | 已落地 |
| **UX-13** | 弹窗三层嵌套圆角与边框 | `FloatingCard`（15px/1px框）包 `CommandDialog`（14px/实底）再包 `Editor.cs` 网格（14px/42或246灰底），出现两至三层嵌套底色和圆角 | 宿主、对话容器与内容网格各自重复设置圆角、内边距与背景色 | 由 `FloatingCard` 独占单层 `1px` 边框与 `14px`（新建方案 `20px`）圆角背景；移除 `CommandDialog` 与 `Editor.cs` 内层网格的冗余背景和内边距 | `winui/Controls/FloatingCard.cs` (`FloatingCard`)<br>`winui/Services/InterfaceFont.cs` (`CommandDialog.Expand`)<br>`winui/Views/Editor.cs` (`KeyPicker`, `KeyboardPage`) | 已落地 |
| **UX-14** | 设置页右侧滚动条挤压 | 全屏设置页 `Page.Margin = (40,0,12,0)` 导致右对齐 `ToggleSwitch` 贴近垂直滚动条（仅 ~2px 间距） | 左侧留白过大、右侧余量不足 | 调整为平衡边距 `new(24, 0, 20, 0)` | `winui/Views/Workspace.cs` (`StyleSheet`) | 已落地 |
| **UX-15** | 权限提示胶囊与方案行细节 | 快捷面板下 `AdminDismiss` 高度改 28 但宽度仍为 30（非正圆），`AdminRestart` 缺 `CommandButton` 无边框样式；`ProfileManagement` 方案行未显式声明高对比度边框开关；胶囊表面色在三处重复硬编码 | 局部属性调整遗漏联动尺寸与共享胶囊色值 | 令 `AdminDismiss` 保持 `28×28 (r=14)`、`AdminRestart` 套用 `CommandButton`；统一胶囊色至 `ProtocolTheme.CapsuleSurface`/`CapsuleBorder`；`CreateProfileRow` 显式对齐 `BorderThickness` | `winui/Services/AdminIsland.cs` (`ConnectAdminIsland`, `PaintAdminIsland`)<br>`winui/Dashboard.xaml` (`AdminRestart`)<br>`winui/Navigation/TrayWheel.cs` (`OnTrayScroll`)<br>`winui/Views/ProfileManagement.cs` (`CreateProfileRow`) | 已落地 |
| **UX-16** | `Verify.ps1` 沙盒构建支持 | `Verify.ps1` 内部 `dotnet publish -c Checks` 无法透传 `-p:EnableSourceControlManagerQueries=false`，沙盒下 SourceLink 报错 | `Verify.ps1` 未开放 MSBuild 附加参数 | 新增可选 `[string[]]$MsbuildArgs = @()`（默认空数组，保持 CI 默认行为完全兼容） | `installer/Verify.ps1` | 已落地 |

---

## 3. Gallery 完备性与风格对齐总结

- **卡片数量与分类结构**：Gallery 现有 **32 组**组件预览卡片（全部 6 个专业分类均已覆盖，且兼容现有 `cards[0]` 雷达、`Inspect(1)` 双圆及 `dialogs[0..4]` 索引契约）。
- **视觉同步**：Gallery 浅色/深色基础底色与卡片边框完全对齐主程序（`Rgb(243,243,243)` / `Rgb(32,32,32)` + `1px` `CardStroke`）；`PaletteKeys` 注册至 `Root.Resources` 并随主题切换及 `ColorPicker` 实时联动；`GalleryBrowser.back` 与 `MetricSample`、`Dialogs()` 快捷键表格与主程序布局/样式 100% 对齐。
- **独立核验与截图说明**：完整 UI 与 Gallery 自动化检查（`Verify.ps1 -Full` + `--smoke --toast-check` + Light/Dark PNG 视觉检查）将在非沙盒图形会话中由验证器执行（沙盒内因 `AppWindow.IsShownInSwitchers = false` 触发系统 `E_NOTIMPL` 限制，详见 `docs/RAM-OPTIMIZATION-REPORT.md` §1）。
