# D2X · 构建和版本维护

唯一仓库：https://github.com/Exusiai5kra/D2X 。旧地址由 GitHub 转发；不要在原账号下再建同名 ControllerHelper 仓库，以免旧链接失效。已有克隆可用 `git remote set-url origin https://github.com/Exusiai5kra/D2X.git` 更新。

## 日常开发

- **[更新日志与 PR 标题规范](RELEASE_NOTES.md)**：PR 标题用通俗中文说明具体变化。发布时自动汇总 PR，CHANGELOG 的「未发布」区仅作补充，按「修复与优化 → 新功能 → 构建者」排列，无内容的板块不写。

- Windows 11 x64、.NET 10 SDK、PowerShell。先向 preview 提交 PR；合入 main 前核对预览分支的输入、配置与升级兼容性，保留提交历史。
- 解决方案：`D2X.slnx`。`src/D2X.Core` 不引用 WinUI；`src/D2X.Daemon` 发布无头守护进程 `D2X.exe`，`winui/D2X.csproj` 发布按需拉起的界面宿主 `D2X.UI.exe`，工程与性能边界规范见 [工程与可维护性规范](ENGINEERING-STANDARDS.md) 与 [运行时内存优化报告](RAM-OPTIMIZATION-REPORT.md)。运行库和 NuGet 依赖使用锁文件，不上传 work、bin、obj、用户配置、调试压缩包或驱动安装文件。
- CI 在推送 main、preview 或向它们提 PR 时编译，检查产品名和版本，运行模拟输入、配置迁移、首帧前全屏检测回归。

```powershell
dotnet restore D2X.slnx --locked-mode
dotnet test D2X.slnx -c Release --no-restore
$v = ([xml](Get-Content winui/D2X.csproj -Raw)).SelectSingleNode('/Project/PropertyGroup/Version').InnerText
dotnet publish winui -c Release -o work/ci --no-restore
dotnet publish src/D2X.Daemon/D2X.Daemon.csproj -c Release -o work/ci --no-restore "-p:Version=$v"
./installer/Verify.ps1 -AppDir work/ci
```

## 安装包与验收

按 .github/workflows/release.yml 的固定来源，将 NSIS-Tool 3.13.0 解压到 work/nsis-3.13，将 ViGEmBus_1.22.0_x64_x86_arm64.exe 和 HidHide_1.5.230_x64.exe 放到 work/。`scripts/Verify-Drivers.ps1` 在下载后和打包前校验驱动签名及固定 SHA-256；升级时同时核对 `installer/SetupHost.cs` 里的安装时摘要。不能用测试驱动代替。需保留同名旧包时，向 Build 传 `-OutputDirectory work/新目录`。

```powershell
./installer/Build.ps1
$v = ([xml](Get-Content winui/D2X.csproj -Raw)).SelectSingleNode('/Project/PropertyGroup/Version').InnerText
./installer/Verify.ps1 -Setup "D2X-$v-Setup.exe" -Full
```

Build 在同一输出目录生成安装版和便携 ZIP。先从公共载荷生成 ZIP，隔离解压并检查内容、驱动及双端 Exit 87，再加入安装器专属文件编译 Setup。普通全新安装完成后直接启动 WinUI 3 新手引导，不显示 NSIS 完成页。已有配置、升级与 `/S` 不自动弹出向导；`/PROTECTED` 保留仅校验行为。

Verify 在独立目录用 /S /VERIFY 解包，不安装驱动、不改真实配置。先检查 `D2X.exe` 与 `D2X.UI.exe` 正式版资源、身份及旧测试参数（exit 87）拒绝行为，再构建 `Checks`，核对宿主、运行时清单、XBF 和 PRI 一致后，仅在测试副本中换入包含测试入口的 `D2X.UI.dll`。核心库和其他依赖均来自正式包。检查版不能对外发布；使用自定义 SDK 时为 Build 和 Verify 均传 `-Dotnet` 绝对路径。-Full 增加 Gallery、交互、深浅色界面检查，需要图形会话。测试目录包含 portable.flag，禁止用它代替正式包。发布前另外在干净环境检查安装、登录启动、升级、卸载、USB / 蓝牙、暂停恢复和游戏切换，未实测项目不得写成已通过。

## 正式版

1. 更新 `winui/D2X.csproj` 中的 `Version`（作为版本号单一来源，由 `D2X.Daemon.csproj`、打包脚本和 CI 自动继承或传入）、中英文主页与指南。仅有人工补充时整理 CHANGELOG 并运行 `node scripts/release-notes.mjs write 1.0.1`。自动汇总不需要预建文件。运行 `node scripts/release-notes.mjs check 1.0.1`（替换版本号），核对截图没有个人信息。
2. 确认目标提交在 main 上，CI 通过。使用 `git tag v1.0.0 <已验收提交>` 和 `git push origin refs/tags/v1.0.0`。如需重跑，选择对应标签的工作流；不在分支上生成同名新标签。
3. D2X Release 核对源码、标签、版本说明，构建并隔离解包安装程序，运行核心和启动测试，再创建草稿。按文件名逐项核对 Setup.exe 和 Portable.zip 的字节数、上传状态和 GitHub SHA-256 后才发布，发布后再次核验两份附件并确认 Latest。不要覆盖正式资产、重写标签或强推。失败先检查草稿和实际发布状态，再决定是否修复后发新补丁。
4. 核对 Latest 的安装包下载和应用内检查更新。旧版安装后若需回退，先备份配置，卸载本版后手动安装历史版本；应用不会自动降级。

## 仓库设置与授权

- 建议 Topics：`dualsense`、`dualsense-edge`、`xinput`、`vigem`、`hidhide`、`winui3`、`windows`、`gamepad`、`adaptive-triggers`。社交预览使用 [1280 × 640 封面](../assets/social-preview.png)。
- 合并前要求 `build-and-test` 通过。启用自动删分支前保护 `main`、`preview` 两个长期分支；清理旧分支时重新核对远端提交和未合并 PR，不删标签。
- D2X 自有代码和文档采用 [MIT 许可证](../LICENSE)。发布时核对 `D2X-LICENSE.txt` 与 `THIRD-PARTY.txt` 随包提供，保留各依赖的许可和声明。
- 第三方授权须单独核实：[AkiR1n 的上游提交](https://github.com/AkiR1n/ControllerHelper/tree/405ac38485d2557ddf773af7a29d73097366221f) 未见项目级许可。再分发前需确认双圆、主题、四声道触觉的上游部分、应用及托盘图标等贡献和 `hidusbf.sys` 的授权，或替换相关材料。详见 [THIRD-PARTY.txt](../THIRD-PARTY.txt)。

## 预览与日常维护

Nightly 等待连续推送静默 5 分钟（手动触发免等待），从上个正式版以来已合并的 PR 生成累计说明；「未发布」区只作补充。Nightly 同步 main → preview，冲突时停止，不改写历史。打包输入没变或提交已有标签时跳过。正常从 1.0.0 推导 1.0.1-preview.N，N 为工作流运行编号（1–65534）。预览包也须通过解包测试，不设为 Latest。验证最新预览可下载且摘要匹配后，只清理较旧的 D2X 预览发布，保留源码标签及 0.x 历史。

更新器使用 GitHub Releases，正式渠道读取 Latest，预览渠道按数字比较正式和预览版本。同一版本正式版优先。安装前检查下载地址、大小和 GitHub SHA-256；该摘要与安装包源自同一平台，不等同于独立代码签名。
