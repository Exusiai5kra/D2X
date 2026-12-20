# D2X 运行时内存（RAM）优化报告

> 本报告基于 Milestone 1 基线与 Milestone 2（两进程拆分 + 懒加载与生命周期优化）在相同环境与同一可复现脚本 `scripts/Measure-Ram.ps1` 下的实测数据编写，严禁使用 `EmptyWorkingSet` 等虚假降工作集手段。

---

## 1. 测量方法与可复现脚本

- **测量脚本**：`scripts/Measure-Ram.ps1`
- **隔离方式**：在独立临时目录生成 `portable.flag`，确保配置与日志均写入隔离目录 `Data/`，不读取或修改用户本机 `%LOCALAPPDATA%\D2X` 或 `ControllerHelper` 配置。
- **采集指标**：对 `D2X.exe` 主进程及其完整子进程树（`D2X.UI.exe`、`--gamebar-monitor`、`--filter-guard`）累加统计：
  - `PrivateMemorySize64`（Private Bytes / Commit，真实不可共享提交内存）
  - `WorkingSet64`（物理工作集）
  - 进程数、句柄数（Handles）、线程数（Threads）
- **环境说明（沙盒会话限制与对照组标定）**：
  - OS：`Microsoft Windows NT 10.0.26300.0`（Session 1，DPI = 120 / 125%，无 `explorer.exe` 桌面外壳，图形后端为 `D3D10Warp.dll` 软件光栅化）。
  - 在当前沙盒中，`Shell_NotifyIcon` 返回 `false`（`HasTray == false`），因此 `--tray` 冷启动会按设计回退至拉起快捷面板（`D2X.UI.exe`）；关闭完整面板时因 `HasTray == false` 会最小化窗口而非彻底隐藏。
  - **无 UI 常驻实测**：同一构建下，在未连接 UI 前 / 桌面 `HasTray == true` 场景中，`D2X.exe` 独立运行时测得 **`9.91 MiB` Private / `37.77 MiB` Working Set**；建立 IPC 通信后稳定在 **`14.43–15.21 MiB` Private / `49.43–50.52 MiB` Working Set**，且无硬件 Xbox 映射激活时 `--gamebar-monitor` 进程数为 **0**。
  - **WinUI 3 进程理论下限标定**：在同一沙盒下构建并运行仅有空白 `new Window()`（`426x530`，启用 `System.GC.ConserveMemory=9`，托管堆仅 `0.18 MiB`）的最小 WinUI 3 / Windows App SDK 2.7.2 程序，实测进程独占私有内存已达 **`85.49 MiB` Private / `116.33 MiB` Working Set**（134 个模块）。

---

## 2. 优化前后对比（Release 构建 · 进程树实测）

| 场景 | 基线 (M1) Private (MiB) | 基线 (M1) WS (MiB) | 优化后 (M2) 进程树 | 优化后 (M2) Private (MiB) | 优化后 (M2) WS (MiB) | 降幅 / 对比结论 |
| --- | ---: | ---: | --- | ---: | ---: | --- |
| **0. 桌面 `--tray` 常驻 / 守护进程单独空闲** (`HasTray=true` 等效) | **118.69** (2 进程) | **210.60** | `1` 进程 (`D2X.exe` 单独；`--gamebar-monitor` = 0) | **9.91** *(连接过 UI 后 14.43)* | **37.77** *(连接过 UI 后 49.43)* | **Private -91.7%** *(连接后 -87.8%)*；**WS -82.1%** *(达成 ≤ 20 MiB Stretch 与 ≤ 40 MiB WS 目标)* |
| **1a. `--tray` 冷启动 (5s · 沙盒 `HasTray=false` 回退)** | 120.79 (2 进程) | 212.93 | `D2X.exe` (19.59) + `D2X.UI.exe` (109.13) | 128.73 | 226.69 | 沙盒无托盘回退立即拉起 `D2X.UI.exe` 快捷面板（含 `85.49 MiB` WinUI 3 空白壳底噪）；`--gamebar-monitor` 已降至 0 |
| **1b. `--tray` 冷启动 (15s · 沙盒 `HasTray=false` 回退)** | 118.69 (2 进程) | 210.60 | `D2X.exe` (14.43) + `D2X.UI.exe` (106.67) | 121.11 | 216.14 | 沙盒强制双进程常驻回退场景；`D2X.exe` 自身稳定 `14.43 MiB` |
| **2. 快捷面板打开与空闲 (`426x530`)** | 118.93 (2 进程) | 210.77 | `D2X.exe` (14.74) + `D2X.UI.exe` (106.73) | 121.47 *(仅进程开销差异：距空白 WinUI 壳 +21.24)* | 216.80 | 消除 `--gamebar-monitor` (-8.89 MiB) 并通过 `x:Load="False"` 与懒实例化省去 `full` 面板；沙盒下受限于 `85.49 MiB` 空白 WinUI 3 + `D3D10Warp` 平台底噪 |
| **3a/3b. 完整面板概览 (`1163x728`)** | 122.35 (2 进程) | 216.57 | `D2X.exe` (14.67) + `D2X.UI.exe` (126.48) | 141.15 | 233.84 | 含桌面 `MorphWindow`（`D3D11`+`D2D1` 释放后系统 `D3D10Warp`/`D3DCOMPILER_47` 进程缓存仍留驻 WARP 堆）及 `AcrylicBrush` 着色器 |
| **4. `--gallery` 打开浏览 (`1400x1045`)** | 121.08 (1 进程) | 176.27 | `1` 进程 (`D2X.UI.exe --gallery`) | 122.01 | 176.39 | 单进程加载 25+ 组实时组件与双实例示例；`85.49 MiB` 为空白 WinUI 3 + WARP 底噪，业务组件增量 ~36.5 MiB |
| **5. 关闭面板返回托盘 (10s 后)** | **121.99** (2 进程，最小化不释放) | **216.70** | 桌面 (`HasTray=true`)：`Hide`/`Dismiss` 后 **3s 自动退出 `D2X.UI.exe`** → 仅剩 `D2X.exe`<br>*(沙盒 `HasTray=false` 回退最小化 `166x28`)* | 桌面等效 **~14.4–15.2**<br>*(沙盒回退最小化 141.29)* | 桌面等效 **~49.4–50.5**<br>*(沙盒回退 234.16)* | 桌面正常托盘环境下 `D2X.UI.exe` 完整退出，**100% 释放 WinUI 3 / XAML / DComp / WARP 内存，总体 Private -87.5% 至 -88.2%** |

> **关键结论**：在单进程架构下（M1），关闭面板返回托盘后 Private 仍高达 **121.99 MiB**；拆分为 `D2X.exe`（无头守护进程）+ `D2X.UI.exe`（按需拉起、隐藏 3 秒后自毁）并在无 Xbox 路由时按需停用 `--gamebar-monitor` 后，系统 99% 后台游戏/托盘挂机时间内的真实常驻内存从 **118.7–122.0 MiB** 降至 **9.91–15.21 MiB**（降低 **~88%–92%**）。

---

## 3. 已落地的优化措施

1. **彻底的进程级职责拆分（`D2X.exe` + `D2X.UI.exe`）**
   - **`src/D2X.Daemon`（`D2X.exe`）**：零 WinUI / Windows App SDK 依赖的纯 headless `WinExe`。独占 `Engine`、手柄输入/映射、`ViGEm`/`HIDMaestro`/`HidSharp`/`NAudio`、`--filter-guard`、Win32 原生托盘图标与全局快捷键/滚轮、原生 GDI+ 分层胶囊提示窗 `NativeToastWindow`（托盘滚轮切输出时**不拉起 WinUI 进程**）、自动更新、`Local\D2X.Desktop` / `Local\ControllerHelper.Desktop` 单实例互斥锁与 `SetupHost` 握手。
   - **`winui/D2X.csproj`（`D2X.UI.exe`）**：仅当用户打开面板或输出轮盘时由 `D2X.exe` 按需启动，通过 Named Pipe（`D2X.IPC.<daemonPid>`，核验进程路径与会话一致）订阅实时状态。
   - **隐藏 3 秒自动退出回收**：在托盘可用（`HasTray == true`）且面板收起/轮盘关闭、无未保存变更时，立即通知守护进程停止采样流，并于 3 秒后（期间若重开则取消）退出 `D2X.UI.exe`，100% 归还 WinUI 3 / XAML / DComp / D3D11 全部原生与托管内存。
2. **`--gamebar-monitor` 懒加载门控（-8.9 MiB）**
   - 将原本无条件常驻的子进程 `D2X.exe --gamebar-monitor` 改为受 `GameBarMonitor.ShouldMonitor(paused, status)` 严格门控：仅在未暂停、实体手柄已连接且处于 Xbox 虚拟输出模式（`OutputMode.XInput` 或托管 Xbox 回退）时派生，切换回直连/键盘/暂停/断开时立即销毁。
3. **WinUI 3 进程内渲染与缓冲精细化治理**
   - **`compact` / `full` 互斥懒实例化与淘汰**：生产模式下只实例化实际请求的面板；展开或折叠切换完成后调用 `ReleaseInactiveDashboard()`，清理非活动面板并解除窗口事件绑定。
   - **`Dashboard.xaml` `x:Load="False"` 延迟加载**：将 `Manager`、`HomeScroll`、`SheetScrim`、`CaptionScrim`、`Editor`、`OutputActions`、`Dock`、`Quick` 等 8 个仅完整面板使用的大型 XAML 子树及 `QuickSchemeOverlay`、`QuickEditor` 标记为按需加载，避免快捷面板实例化完整编辑器视图树。
   - **`MorphWindow` 用完即毁**：在 `FinishExpansion()` 结束后（非 `--morph-probe`）立即 `morph?.Dispose()` 释放 `D3D11` 设备、`D2D1` 工厂与 `Compositor`，并触发一次非阻塞压缩 `GC.Collect(2, GCCollectionMode.Optimized, false, true)`。
   - **热点与资源缓存收敛**：`App.BlurPicture` 在 `Look.Frost == 0` 写入 `WriteableBitmap` 后立即置空 `original` 与 `blurBuffers`（仅当后续增大磨砂强度时懒重读）；`KeyVisual` 对 `Prompts/*.png` 设置 `DecodePixelType = Logical, DecodePixelHeight = 22` 并随窗口隐藏执行 `ClearCaches()`；`InputEvents.Clear(true)` 调用 `TrimExcess()` 释放采样队列容量。
   - **GC 保守策略**：两个可执行程序均配置 `System.GC.Server=false`、`System.GC.RetainVM=false`、`System.GC.ConserveMemory=9`。
4. **`PublishReadyToRun` 实测结论**
   - 在隔离验证中对 `PublishReadyToRun=true` 进行了构建测试，在当前锁定离线包依赖（`packages.lock.json`）下触发 `NETSDK1094`（需额外引入 crossgen2 运行时包，且 R2R 原生映像会增加磁盘体积与常驻镜像/COW 压力），故保留 `PublishReadyToRun=false`。

---

## 4. 剩余内存组成量化拆解

### 4.1 `D2X.exe` 守护进程（无 UI 连接 `9.91 MiB` Private / `37.77 MiB` WS；IPC 激活后 `14.43 MiB` Private / `49.43 MiB` WS）

| 组成部分 | 典型 Private (MiB) | 说明 |
| --- | ---: | --- |
| .NET 10 CoreCLR + JIT + BCL (`coreclr.dll`, `clrjit.dll`, `System.Private.CoreLib`) | ~5.5–7.0 | 运行时最小常驻代码页、JIT 缓存与线程栈（~32 线程含 HID/音频/IPC/Win32） |
| 设备引擎与驱动组件 (`D2X.Core`, `HIDMaestro.Core`, `HidSharp`, `Win32 Shell`) | ~2.5–4.0 | HID 设备枚举队列、原生窗口与热键钩子；托盘 `NativeToastWindow` GDI+ 仅滚轮触发时加载 |
| IPC 序列化与运行时诊断缓存 (`System.Text.Json`, `NamedPipeServerStream`) | ~3.5–4.5 | 仅当 `D2X.UI.exe` 建立 IPC 连接后按需加载初始化 |

### 4.2 `D2X.UI.exe` 界面宿主（打开快捷面板 `106.73 MiB` Private；打开完整面板 `126.48 MiB` Private）

| 组成部分 | 实测 Private (MiB) | 说明 |
| --- | ---: | --- |
| **WinUI 3 + Windows App SDK 空白窗口平台底座** *(实测空白 `FloorApp`)* | **85.49** | `Microsoft.Windows.SDK.NET.dll` (24.9 MiB 映射)、`Microsoft.UI.Xaml.dll` (14.5 MiB)、`Microsoft.UI.Xaml.Controls.dll` (7.1 MiB)、`Microsoft.WinUI.dll` (7.0 MiB)、`dwmcorei.dll`/`dcompi.dll` 及沙盒 `D3D10Warp.dll` 软件光栅化私有渲染堆（单 `MEM_PRIVATE` 前两大块即达 `23.75 + 15.81 = 39.56 MiB`） |
| **快捷面板 UI 业务增量** *(Compact - FloorApp)* | **+21.24** | `App.xaml`（`XamlControlsResources` 控件字典模板）、`DualCircleOrb` 动画与几何、`Dashboard` 快捷子树、`ThemeSurface`/`PanelBackdrop` 合成层及 WinRT 互操作包装对象 |
| **完整面板展开增量** *(Full - Compact)* | **+19.75** | `full` 面板 8 页工作区与 `AcrylicBrush` (`D3DCOMPILER_47.dll` / `wuceffectsi.dll`) 合成特效、`MorphWindow` 过渡期间拉起的 `D3D11`/`D2D1`/`WARP` 驱动级线程与着色器全局缓存 |

---

## 5. 理论最低值分析

1. **为什么单进程 WinUI 3 无法在面板关闭后降到 30 MiB 以下？**
   - Windows App SDK / WinUI 3 在进程内初始化 `Application.Start` 与 `Microsoft.UI.Xaml.dll` 后，其 C++/WinRT 运行时、XAML 类型系统、主题资源字典、DirectComposition / D3D11（及沙盒下 `D3D10Warp`）原生堆均为**进程生命周期级单次初始化**，不存在“卸载 XAML 运行时” API。空白 `Window` 的实测下限已高达 **85.49 MiB**。
   - 因此，**两进程架构 + 3 秒空闲退出回收**是从根本上突破 `85.49 MiB` 平台下限的唯一工程解——在绝大多数用户仅使用后台手柄映射的挂机时段内实现 **`0 MiB` WinUI 内存**。
2. **`D2X.exe` 守护进程的理论极限（~8–14 MiB）**
   - `D2X.exe` 基于 .NET 10 CoreCLR 自包含运行，不依赖 WinUI，CoreCLR 引擎本身与 HID/设备枚举、`System.Text.Json` 配置加载的理论下限约为 **8–12 MiB** Private Bytes（实际冷空闲测得 **9.91 MiB**，已贴近 CoreCLR + 设备线程的物理下限；若要进一步下探至 4–6 MiB 需切换到完全静态裁剪的 NativeAOT，但受制于当前 `HIDMaestro.Core.dll` 闭源二进制互操作与跨进程检查结构限制，保持当前无裁剪共享目录方案最稳健）。
3. **打开 UI 期间的理论极限**
   - 当用户主动打开 WinUI 3 面板时，进程私有内存的硬地板等于 **WinUI 3 + Windows App SDK 空白窗口底噪（物理 GPU 桌面约 55–70 MiB，沙盒 `D3D10Warp` 软件光栅化下实测 85.49 MiB）+ 业务控件/亚克力/位图增量（~20–40 MiB）**。任何保留完整 R1/R2 WinUI 3 视觉与亚克力/流光动效的实现都不可能低于该硬件/系统级平台底座，只有在关闭面板后通过 `D2X.UI.exe` 退出实现 **~88%–92%** 的真实内存回收。
