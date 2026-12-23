# D2X 工程与可维护性规范（Engineering Standards）

> 本规范面向所有参与 D2X 开发与维护的工程师和 AI Agent。所有架构重构、界面调整、性能优化与发布流程均须遵守以下强约束；任何违背本规范的改动不得合入 `preview` 或 `main`。

---

## 1. 架构与进程边界

D2X 采用**“常驻无头守护进程 + 按需拉起 UI 宿主 + 严格隔离危险子进程”**的三层边界设计，根仓库解决方案为 `D2X.slnx`：

| 进程 / 项目 | 程序集 | 职责与强约束 |
| --- | --- | --- |
| **`src/D2X.Core`** | `D2X.Core.dll` | 纯领域模型、映射引擎（`Engine` / `PadInput` / `Mapper`）、设备/驱动控制（`Takeover` / `Devices` / `SteamIsolation`）、IPC 契约（`DaemonIpc.cs`）、配置/更新/权限纯逻辑。<br>**红线：严禁引用任何 WinUI 3、Windows App SDK 或 XAML 程序集。** |
| **`src/D2X.Daemon`** | `D2X.exe` | 用户唯一入口与无头后台守护进程（`WinExe`，零 WinUI 依赖）。独占手柄读取、虚拟手柄输出、Win32 原生托盘图标与菜单（`DaemonShell`）、全局快捷键、Win32 分层 GDI+ 托盘输出提示（`NativeToastWindow`，滚轮切换不唤醒 UI）、自动更新、系统单实例互斥锁与 IPC 服务端（`D2X.IPC.<daemonPid>`）。 |
| **`winui/`** | `D2X.UI.exe` | 按需启动的 WinUI 3 界面宿主（`AssemblyName=D2X.UI`）。通过 `--daemon-pid <pid>` 连接守护进程；仅在面板或轮盘打开期间接收实时状态推送，不直接拥有硬件设备句柄或系统热键。 |
| **`D2X.exe --filter-guard <pid>`** | `D2X.exe` | HidHide 白名单/实体手柄恢复看门狗子进程，守护进程异常退出时保证实体手柄不被永久隐藏。 |
| **`D2X.exe --gamebar-monitor`** | `D2X.exe` | **GameBar 隔离规则**：严禁在 `D2X.exe` 主进程或 `D2X.UI.exe` 进程内直接调用 `Windows.Gaming.UI.GameBar`；必须派生 `--gamebar-monitor` 子进程，且受 `GameBarMonitor.ShouldMonitor(paused, status)` 懒门控——仅在未暂停、已连接实体手柄且处于 Xbox 虚拟输出模式时创建，离开该条件时立即销毁。 |

### IPC 与生命周期铁律

1. **客户端连接严格校验**：`IpcProtocol.VerifyClient` / `VerifyServer` 必须核验 Named Pipe 对端进程 PID、同 Windows SessionId 以及同目录下的预期可执行文件路径（`D2X.UI.exe` / `D2X.exe`）。
2. **独立启动重定向**：若在非测试模式直接单独启动 `D2X.UI.exe`（未携带 `--daemon-pid`、`--gallery` 或 `--install-sony`），必须自动拉起 `D2X.exe` 并立即退出，防止产生孤立无守护进程的 UI。
3. **空闲自毁回收**：当 `HasTray == true` 且面板、轮盘均关闭、无弹窗或未保存配置时，`D2X.UI.exe` 立即通知守护进程停止高频流并释放壁纸缓存（`ReleaseWallpaperScratch()`）、按键位图缓存（`KeyVisual.ClearCaches()`），并于 3 秒后干净退出，将常驻 WinUI 3 内存清零（若 3 秒内重新打开则取消退出）。
4. **日志分离**：`D2X.exe` 写入 `helper.log`，`D2X.UI.exe` 写入 `ui.log`，禁止多进程争抢同一写独占日志文件锁。

---

## 2. UI/UX、动效与 Component Gallery 单一数据源规范

### 2.1 单一数据源与样式约束

- **度量与外观令牌**：所有圆角、控件高度、间距与卡片底色必须复用 `ControlMetrics`（如 `CommandHeight`、`Radius`、`QuickAction`、`RoundIcon`）与 `ProtocolTheme`（`CardSurface`、`CardBorder`、`CapsuleSurface`、`CapsuleBorder`、`Label`、`OutputColor`）。
- **主题强调色字典**：强调色刷子键值统一定义于 `Dashboard.PaletteKeys` 并通过 `ApplyAccentResources` 刷新，禁止在局部视图硬编码独立强调色或绕过 `ThemeSurface`。
- **禁止嵌套双层边框**：`CommandDialog`（`HostCard`）或统一卡片外框已提供 1px 描边，内容子组件不得再次嵌套外层 `Border` 产生双线框；禁用 `DropShadow` 类重绘导致的高内存或黑边问题。
- **字体与裁剪边界**：自定义字体通过 `InterfaceFont.Apply` / `InterfaceFont.Dialog` 传播，标签必须设置 `TextTrimming.CharacterEllipsis` 与充足内边距以防 `PageComboBox` 等控件在高 DPI 下裁字。

### 2.2 已验收的 R1 / R2 交互与动效不变量（禁止回归）

以下经多轮审计与打磨确立的交互与动效规则在任何重构中都必须完整保留：

1. **PlanCallout 分支连线动画**（`polish-spec-r2`）：
   - 采用由中心向外展开的颜色+辉光扫掠与灰/彩双闪；**严禁就地修改 `StrokeDashArray`（`DoubleCollection`）**；中断或隐藏面板时必须彻底清理裁剪区域与基线状态。
2. **DualCircleOrb 三段式形态切变辉光**（`polish-spec-r2`）：
   - 遵循 `熄灭 (0~90ms) → 暗态飞行 (90~320ms) → 落点亮起 (150ms)`；任何中断、隐藏、取消或 `SettleForMorph()` 路径都**严禁**让 `heroOrb.GlowPlane` 卡死在 `Opacity = 0`。
3. **MorphWindow 无缝窗口形变**（`morph-spec`）：
   - 保持单次 `MoveAndResize` + `DWMWA_CLOAK` 遮罩同步缩放，零白屏闪烁、零黑边；每次展开/折叠切换结束后必须立即释放临时 `CompositionDrawingSurface` / `CompositionSurfaceBrush` / `SpriteVisual`，并在 `FinishExpansion()`（非 `--morph-probe`）立即 `morph?.Dispose()` 销毁 `D3D11` 设备与 `D2D1` 工厂。
4. **导航、输入与后台静止规则**（`audit-report` & `性能对照`）：
   - **仅允许全局快捷键**：禁止局部按键劫持，非全局槽位不得注册系统热键；主界面与设置子页须支持手柄 `L1/R1` 肩键切页与 `Esc` 逐层退出。
   - **自适应扳机手柄导航**：`PadControls` 必须保留 `ContentControl` 递归，确保自适应扳机滑块等内嵌控件可获得手柄焦点。
   - **前后台自适应采样**：仅在 `PanelActive && !Minimized` 时开启 40ms 高频刷新、雷达/流光动画（`ThemeSurface.SetMotionActive`）和麦克风监测；最小化或隐藏至托盘时退回 250ms 低频 tick 并停用所有合成动画与预览行；异步检测全屏应用（`FullscreenApp`）并排除 `D2X.exe` / `D2X.UI.exe`。
   - **位图与壁纸内存边界**：`KeyVisual` 对 `Prompts/*.png` 必须设定逻辑解码尺寸（`DecodePixelHeight = 22`）并用 `KeyVisual` / `KeyLine` 规范缓存键；`Look.Frost == 0` 时写入 `WriteableBitmap` 后立即释放原始 `byte[]` 与 `BlurBuffers`；`WallpaperLayer` 须保持平铺与 `RasterizationScale` DPI 适配；受限窗口环境下对 `AppWindow.IsShownInSwitchers` 调用统一使用 `App.TrySetShownInSwitchers` 保护。

### 2.3 Gallery 预览与视觉门禁

- 凡新增或修改 UI 控件、配色、提示胶囊或弹窗样式，**必须同步在 `winui/Views/ComponentGallery.cs` 注册实时示例**。
- 提交前须通过 `D2X.UI.exe --gallery --gallery-check`（`tests/UI/GalleryChecks.cs` 校验明暗双主题无水平溢出、单层 1px 边框、`PaletteKeys` 对齐、`PageComboBox` 不截断等 140+ 项断言），并对新增视觉组件在 Light / Dark 双主题下做视觉审查。

---

### 2.4 WinUI 3 窗口边框与透明合成红线（防白框 / 黑边）

- **严禁**普通 WinUI 3 `Window` 使用 `SetBorderAndTitleBar(false, false)` + 透明 `PanelBackdrop` + XAML 外层圆角或外边距模拟透明浮窗。这会在桌面合成时露出黑角、黑底矩形或 1px 异色方框。
- OOBE、托盘菜单、输出轮盘、完整 / 快捷面板必须使用 `WindowChrome.ApplyRoundedBorderless`。保留原生边框、移除标题栏，Windows 11 由 DWM 负责圆角与阴影；随主题同步 `DWMWA_USE_IMMERSIVE_DARK_MODE` 和 `DWMWA_BORDER_COLOR`（不透明 COLORREF，高对比度保留系统默认色）。Gallery 外窗保留系统标题栏。
- 客户区根容器不透明、100% 贴边（`CornerRadius = 0`、`Margin = 0`），只对内部内容做动画。虹膜切换结束或中断后才同步窗口底色与边框。检查深浅色客户区四边像素和原生属性，截图不代替桌面合成实测。
- 仅真正需要透明点击穿透的浮层（如 `ToastWindow`）可用 `WS_POPUP | WS_EX_NOREDIRECTIONBITMAP` + `DesktopWindowXamlSource` 或 Win32 `WS_EX_LAYERED`。保留 `WindowAndBranchTests` 的源码门禁。

## 3. 兼容性、安全与发布一致性不变量

1. **单实例与升级握手**：
   - 守护进程必须按顺序持有 `Local\D2X.Desktop`（主锁）与 `Local\ControllerHelper.Desktop`（防止 0.x 旧版同时抢占实体手柄）。
   - 守护进程必须创建 `Local\D2X.Update.<pid>` 并响应 `Local\D2X.Paused.<pid>`，收到安装器 `SetupHost` 退出信号后须先通知并等待 `D2X.UI.exe` 退出，再保存配置并退出，确保 NSIS 升级重命名 `$INSTDIR` 无文件占用冲突。
   - 参数兼容：`--tray`、`--login`、`--silent`、`--paused`、`--setup-start`、`--install-sony`、`--restart-admin`（凭据票据校验 `PermissionsLogic.AwaitPrevious`）、`--gallery`。
2. **Release 安全守卫（Exit 87）与 `Checks` 一致性**：
   - **双端 Exit 87**：在 `Release` 构建下，`D2X.exe` 与 `D2X.UI.exe` 收到任何测试/内部开关（`--smoke`、`--test`、`--device`、`--loopback`、`--gamebar-test`、`--direct-panel-test`、`--gallery-check`）必须立即返回退出码 `87`，绝不允许启动主循环或修改驱动/配置；`D2X.UI.exe` 在 `Release` 下亦拒绝 `--gamebar-monitor` 与 `--filter-guard`。
   - **零测试载荷与零字节偏移检验**：`Release` 产物严禁包含 `<Smoke>`、`<VerifyGallery>` 或 `*.Tests.dll`；`installer/Verify.ps1` 校验 `Checks` 与 `Release` 产出的全部 `*.xbf`、`D2X.UI.pri`、`D2X.UI.exe`、`D2X.UI.deps.json`、`D2X.UI.runtimeconfig.json` **SHA-256 完全一致**，仅将 `D2X.UI.dll` 替换为 `Checks` 版本后执行 `--test`、`--smoke` 与 `--gallery-check`。
   - **正式版双资产**：每次正式发布必须用同一份 Release 载荷同时构建、校验并公开 `D2X-<version>-Setup.exe` 和 `D2X-<version>-Portable.zip`。发布前、后都须按文件名核验两份附件的上传状态、字节数（1–268435456）及 SHA-256，不能依赖附件顺序。Nightly 遵循相同规则。
   - **便携 ZIP**：唯一顶层目录 `D2X-<version>-Portable/`。随包提供空 `portable.flag`、运行库、资源、说明、许可证与签名驱动 `drivers/hidusbf.sys`，不得混入用户数据、测试程序集、卸载器、NSIS 文件或离线驱动安装包。必须解压后逐文件比对，复验驱动签名与哈希，并检查两个入口的 `--smoke` 均返回 87。
   - **共享目录裁剪禁令**：`D2X.exe` 与 `D2X.UI.exe` 发布到同一安装目录并共享 `D2X.Core.dll` 及 BCL 运行时，禁止单独对任一项目开启不兼容共享依赖的 `PublishTrimmed`。
3. **热路径零分配与稳定性**：
   - `HotPathTests` 校验的隐藏态周期 tick、输入采集与映射循环（`Engine` / `InputEvents.Record` / `PadInput` / `Mapper`）必须保持 **0 字节堆分配**；隐藏面板或停止日志时必须调用 `InputEvents.Clear(true)` 触发 `TrimExcess()` 并释放 `InputPreview` 视图行。
   - `SafetyTests` 与 `HidHide` (`Takeover.Protect` / `Takeover.Recover`)、直连轮询（`DirectPanelReader`）、模式灯（`ModeLamp`）与 `InputStream.Write` 稳定性不得回退。
4. **三方驱动与锁文件完整性**：
   - `vendor/HIDMaestro/HIDMaestro.Core.dll` 的 SHA-256 必须严格等于 `ad4ca788f37a29cc4ef23e4d43e71f7352712cf7593afeee69580c2ead6072b0`。
   - 所有项目依赖变更必须同步更新对应 `packages.lock.json`，确保 `dotnet restore D2X.slnx --locked-mode` 通过。

---

## 4. 防臃肿 / 防面条代码与强制验证门禁

### 4.1 代码组织与资源回收守则

- **按责内聚、严禁上帝类膨胀**：硬件采集与协议放在 `D2X.Core`；托盘/热键/更新调度/IPC 宿主放在 `D2X.Daemon`；UI 按 `Views/`、`Controls/`、`Navigation/`、`Models/`、`Services/` 拆分，新增功能优先提取至独立小模块，禁止向 `App.xaml.cs` 或 `Dashboard.xaml.cs` 堆砌跨层业务逻辑。
- **XAML 延迟加载优先**：仅完整面板或二级弹出层使用的大型 XAML 子树应使用 `x:Load="False"` 延迟实例，并在双面板切换/隐藏时调用 `Dashboard.Teardown()` 释放子视图及外部事件订阅（防止 `window.AppWindow.Changed` 等长生命周期事件持有已销毁面板引用）。
- **禁止无界静态缓存与原生句柄泄漏**：任何字典/列表/队列缓存（如 `InputEvents`、`KeyVisual`、`PressChip`、`WallpaperLayer`）必须具备明确上限或随隐藏清理；所有 Win32 句柄、D3D11/D2D1 接口、`NamedPipe`、`Timer`、`CancellationTokenSource`、`Mutex`、`EventWaitHandle` 必须实现 `IDisposable` 并在退出/切换路径释放。
- **禁止伪优化与脆弱补丁**：严禁使用 `EmptyWorkingSet` 等 API 掩盖真实 Commit/Private Bytes；修复缺陷须定位整类同构路径（例如同时覆盖 Compact 与 Full，或同时覆盖 `D2X.exe` 与 `D2X.UI.exe`），禁止针对单一测试输入打特判补丁。

### 4.2 依赖准入门槛

新增 NuGet 包或原生 DLL 前必须全部满足：
1. 有明确不可替代的工程理由且许可证兼容 `THIRD-PARTY.txt`。
2. 同步提交 `packages.lock.json` 并通过 `dotnet list D2X.slnx package --vulnerable --include-transitive`。
3. 实测新增内存与安装包体积增量：守护进程 `D2X.exe` 单独空闲 Private Bytes 不得突破 `RAM-OPTIMIZATION-REPORT.md` 既定基线预算（目标 ≤ 20 MiB），且不得将 WinUI/图形库引入 `D2X.Core` 或 `D2X.Daemon`。

### 4.3 合入前必跑门禁清单

每次代码变更合入前，本地与 CI 须逐项通过以下门禁（Windows 沙盒下传 `-p:EnableSourceControlManagerQueries=false`）：

```powershell
# 1. 更新日志与锁文件依赖校验
node scripts/release-notes.mjs check
dotnet restore D2X.slnx --locked-mode

# 2. 核心单元测试（包含 HotPathTests 零分配与 SafetyTests）
dotnet test D2X.slnx -c Release --no-restore

# 3. 正式双进程产物发布与完整性/Parity/Checks 验收
dotnet publish winui -c Release -o work/ci --no-restore
dotnet publish src/D2X.Daemon/D2X.Daemon.csproj -c Release -o work/ci --no-restore
./installer/Verify.ps1 -AppDir work/ci -Full

# 4. 运行时内存回归测量（对比 docs/RAM-OPTIMIZATION-REPORT.md）
./scripts/Measure-Ram.ps1 -AppDir work/ci
```
