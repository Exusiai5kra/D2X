# D2X 维护手册：从提交 PR 到发布正式版

给仓库维护者的操作速查。下面用 `1.0.1-preview.22 → 1.0.1` 举例，不表示这些版本已发布。文中的 GitHub 按钮使用英文界面名称。

**最重要的区别：合并 PR 是接收代码；预览版可以自动发布；正式版要由维护者决定，推送正式标签才会启动正式发布。** 用户电脑是否自动安装，由用户自己的 D2X 设置决定。

[仓库首页](https://github.com/ExusiaiSkraCovenant/D2X) · [待处理 PR](https://github.com/ExusiaiSkraCovenant/D2X/pulls) · [自动任务](https://github.com/ExusiaiSkraCovenant/D2X/actions) · [全部版本](https://github.com/ExusiaiSkraCovenant/D2X/releases) · [最新正式版](https://github.com/ExusiaiSkraCovenant/D2X/releases/latest)

## 1. 我现在要做什么？

| 目的 | 从哪里操作 | 操作后会发生什么 |
| --- | --- | --- |
| 自己提交修改 | [新建 PR](https://github.com/ExusiaiSkraCovenant/D2X/compare/preview...)，目标选 `preview` | 自动测试，不会仅因开 PR 就发布 |
| 接收自己或他人的修改 | [Pull requests](https://github.com/ExusiaiSkraCovenant/D2X/pulls) → 选 PR → 看差异和测试 → 合并 | 进入目标分支；合入 `preview` 后默认静候 5 分钟再准备公开预览包 |
| 手动构建预览版 | [D2X Nightly Preview](https://github.com/ExusiaiSkraCovenant/D2X/actions/workflows/nightly.yml) → Run workflow | 这是**发布**任务，不是只在本地打包 |
| 正式发布 | 从验收过的预览提交准备转正 PR → 合入 `main` → 推送正式标签 | [D2X Release](https://github.com/ExusiaiSkraCovenant/D2X/actions/workflows/release.yml) 构建、校验、发布并设置 Latest |
| 只测试，不让用户收到更新 | 保持开发分支，查看 PR 的 Checks 或按第 8 节本地验证 | 不合并、不推标签、不运行预览发布任务 |
| 查权限或规则 | [协作者](https://github.com/ExusiaiSkraCovenant/D2X/settings/access) · [分支规则](https://github.com/ExusiaiSkraCovenant/D2X/settings/rules) | GitHub 可能要求本人再次验证 |

## 2. 权限：谁能合并、谁能发布？

已启用两套规则，均没有配置绕过名单：

| 分支 | 允许的操作 | GitHub 强制要求 |
| --- | --- | --- |
| [main · 正式分支](https://github.com/ExusiaiSkraCovenant/D2X/settings/rules/29992423) | 通过 PR 接收修改，自己提交的 PR 也能自己合并 | 必须走 PR，GitHub Actions 的 `build-and-test` 必须通过；所需审批人数为 0；禁止强推、删除 |
| [preview · 预览分支](https://github.com/ExusiaiSkraCovenant/D2X/settings/rules/29992521) | 允许正常推送、PR 合并及工作流从 main 自动同步 | 禁止强推、删除；不强制 PR 或测试通过，维护时仍应先看测试 |

- **当前谁能合并：**配置规则时，GitHub 的 Manage access 页面显示没有其他协作者。现阶段只有仓库所有者能手动合并。审批人数 0 表示不需要另找人批准，不是任何人都能点合并，也不是测试一过就自动合并。
- **外部贡献者：**可以 Fork、提 PR、评论；没有写入权就不能直接改原仓库、合并自己的 PR 或发布原仓库版本。
- **如果以后授权写入：**具有写入权限的协作者通常也能合并符合条件的 PR，能直接推送 preview。当前两条规则只管分支，不单独保护 `v*` 标签。添加协作者前，如需独占发版权，先另行设计标签或发布审批规则，留意不要误拦自动预览标签。
- **建议的分工：**维护者决定接收哪些改动、什么时候转正；GitHub Actions 执行测试、构建和发布。测试通过不等于实体手柄、蓝牙和游戏已经实测。

### 预览版合并需要我授权吗？

**现在外部贡献者提的 PR，要等你决定是否合并；一旦合并进 preview，自动发布预览包不会再向你确认。** 这是两个不同的动作：

| 场景 | 你是否需要操作 |
| --- | --- |
| 别人从 Fork 提交 PR，测试已通过 | 仍要由有合并权限的人点 Merge。当前没有其他协作者，普通贡献者不能自己合并。批准运行测试不等于同意合并。 |
| 你自己提 PR | 不用另找人点 Approve。你检查后点 Merge，再点 Confirm merge。未单独启用自动合并时，测试通过不会替你点合并。 |
| 有写入权的人直接推送 preview，或 Nightly 把 main 同步到 preview | 不需要再经过你的 PR 审批。当前规则没有要求 preview 上的每次变更都必须由你签字。 |
| preview 更新后满足出包条件 | 工作流可以自动公开预览包，不需要第二次授权；正式版不会因此自动转正。 |

如果只想先审代码、不想让测试用户马上收到预览版，先不要合入 preview。要让每次预览发布都必须经你确认，需另行设置发布审批或改为手动发布；仅提高 PR 审批人数不能解决这个问题。

## 3. 我自己怎么提 PR？

PR 是把来源分支的修改合进目标分支的请求。GitHub 上 **base 是收件方，compare 是改动来源**。日常开发选 `base: preview`，不要顺手使用默认的 `main`。

### 方法 A：只用 GitHub 网页改文档或小文件

1. 打开仓库的 **Code**，用左上角分支下拉框选择 **preview**。再次打开分支框，输入新名字，例如 `docs/update-guide`，选 **Create branch … from preview**。确认分支栏已切到新分支。
2. 打开目标文件，点铅笔 **Edit this file**。修改后点 **Commit changes…**，写一句具体说明，提交到刚创建的开发分支。不要直接提交到 preview。
3. 点 **Compare & pull request**。没有横幅就进 **Pull requests → New pull request**。检查 `base: preview ← compare: docs/update-guide`，查看下方文件差异。
4. 点 **Create pull request**，填写标题和正文，再点 **Create pull request**。未完成时选 **Create draft pull request**；准备好后点 **Ready for review**。
5. 如果助手已经帮你开好 PR，不要再开第二个。直接按第 4 节审查。例如 [PR #19](https://github.com/ExusiaiSkraCovenant/D2X/pull/19) 的目标是 preview。

### 方法 B：在 Windows 本地改代码，再到网页提交

在 D2X 仓库根目录打开 PowerShell。首次操作先运行 `git remote -v` 核对 origin；`git status` 必须显示工作区干净。若已有未提交修改，先确认归属，不要切分支、重置或清理文件。

~~~powershell
git status
git fetch origin --tags
git switch -c fix/output-notice origin/preview
~~~

修改后按第 8 节测试，检查 `git diff`。下面的路径是示例，只暂存实际改动的文件；不要把配置、驱动、安装包或日志提交进去。

~~~powershell
git diff
git add -- CHANGELOG.md
# 如有代码修改，用 git add -- 文件路径 逐个加入
git diff --cached
git commit -m "修复切换手柄模式时的通知黑框"
git push -u origin fix/output-notice
~~~

回到网页按方法 A 第 3 步开 PR。后续修改继续提交并推送同一来源分支，原 PR 会自动更新，测试会重新运行。不要强推。

### 标题和正文怎么写

- **标题**：用通俗中文写清场景和变化。例如「修复切换手柄模式时的通知黑框，减少退出后按键卡住的问题」。不要只写「P0/P1 优化」或技术名词。
- **正文**：改了什么、怎么验证、哪些还没实测、是否影响配置或升级。关联问题可写 `Fixes #问题编号`，只引用而不准备关闭时写 `Refs #问题编号`。
- **更新日志**：发布时自动取已合并 PR 的标题和作者。合并前在右侧 Labels 选 `bug` / `performance` / `enhancement`（修复与优化）、`feature`（新功能）或 `documentation` / `skip-changelog`（跳过）。未标记时按标题推断。仅需额外说明时才补 [CHANGELOG.md](../CHANGELOG.md) 的「未发布」。按 **🛠️ 修复与优化 → ✨ 新功能 → 👷 构建者** 排列，有内容才写，条目附 PR 或提交链接。构建者列公开账号、具体贡献和对应链接。详见 [日志规范与模板](RELEASE_NOTES.md)。

## 4. 我怎么审查、合并或拒绝 PR？

1. 打开 **Pull requests → 选中 PR**。看标题下方的目标分支和来源分支，确认不是误投 main。目标错了可以用标题旁 **Edit** 修改 base；改完重新看差异和检查结果。
2. 看 **Conversation** 了解目的，再看 **Files changed**。重点检查是否夹带无关文件、敏感信息、驱动下载地址、安装器或工作流改动。别人提交的代码不要未经审查就在本机运行。
3. 看 **Checks → D2X CI / build-and-test**，确认最新提交通过。首次外部贡献有时会看到 **Approve and run workflows**：先审工作流与脚本，确认可信后再批准。该按钮只是批准运行测试，不是合并。
4. 有问题时，在 **Files changed** 点具体行旁的加号写评论，再点 **Review changes → Request changes → Submit review**。等作者改完重新检查。因为不强制他人审批，不要依赖评论代替最终把关。
5. 接受时回 **Conversation** 底部，推荐选择 **Create a merge commit → Merge pull request → Confirm merge**。自己的 PR 无需也不能自己点 Approve；别人的 PR 可以先 Approve，但 Approve 本身不是合并。不要启用自动合并，除非确定要交给系统执行。
6. 看到紫色 **Merged** 后再看 **Actions**。只清理已合并且不再使用的临时分支，不要删除 main 或 preview。不想接收时点 **Close pull request** 并写原因；没决定就先留着。

### 如何否决 PR

- **确定不接收**：打开 PR → Conversation → 滚动到底部 → **Close pull request**。如要说明原因，先在评论框写理由，再点 **Close with comment**（按钮名称可能略有差异）。检查状态为 Closed 而不是 Merged。关闭不删除对方代码，不会发布这个 PR。误关时若来源分支仍可用，可点 **Reopen pull request**。
- **愿意等修改**：Files changed → Review changes → Request changes，写清需要改什么。PR 保持 Open；目前不强制审批，不能把拒绝审查当作永久禁止合并。
- **已经合并**：不能用 Close 撤销。点 Revert（可用时）并检查新建的反向 PR，合并后再验证。发布过的安装包并不会随之消失。

**别人怎么提交：**对方在仓库点 **Fork**，从对应的 preview 建分支、修改并推送，在原仓库选择 **New pull request → compare across forks**。左边选原仓库 preview，右边选自己的 Fork 和开发分支。你仍按上面步骤决定是否合并。

## 5. 什么时候会自动发布预览版？

| 触发动作 | 结果 |
| --- | --- |
| 向 main / preview 开 PR 或更新 PR | 触发 CI；仅开 PR 不发布 |
| 推送或合并到 main / preview | 启动检查，尝试将 main 同步到 preview；最后一次推送后约 5 分钟开始同步和检查，符合打包条件就自动发布，不必等到凌晨 |
| 每天北京时间 02:00（UTC 18:00） | 定时检查，GitHub 排队可能延迟，不保证每天产生新包 |
| 正式 Release 发布事件 | 工作流监听正式发布；由默认 GitHub Actions 令牌产生的事件可能不会连锁触发，仍有分支推送和定时检查 |
| 推送符合要求的正式标签 | 触发正式发布流程，详见第 6 节 |

同步是 **main → preview**，不是自动把 preview 转正。打包输入与已有正式版或预览版相同、当前提交已有版本标签时，普通运行会跳过。只改 README 或日志通常不出包；用户指南 `docs/GUIDE.zh-CN.md` 属于打包输入。若基准是 1.0.0，通常生成 `1.0.1-preview.N`，N 取自工作流运行编号，不保证连续。

**一次合并多个 PR：**先检查每个 PR，再逐个合入 preview。每次推送都会重新计时，前一次等待任务显示 Cancelled 属正常现象。只取消等待，不强行打断上传；构建时分支已变动会跳过过期包。打包耗时和 GitHub 排队另算。若间隔过长，可能发出多份预览。

**我想现在手动发预览包：**

1. 先看 [preview 的最新提交](https://github.com/ExusiaiSkraCovenant/D2X/commits/preview/)，确认没有混入未验收的内容。工作流还会同步 main，不是随意选择某个历史提交打包。
2. 打开 **Actions → D2X Nightly Preview → Run workflow**，工作流来源通常选默认分支 main。实际打包目标是同步后的 preview。
3. 手动运行跳过 5 分钟等待，正常不要勾 **Force publish…**。只有确认要在没有新改动时也公开新包，才勾选它。点 **Run workflow**。
4. 查看运行中的 **sync → nightly**。若跳过，先看 Summary 说明。成功后到 **Releases** 检查 **Pre-release** 标志和安装包，正式版仍应是 **Latest**。
5. 自动维护会先验证最新预览包可下载、摘要一致，再清理旧的非 0.x 预览发布和附件，保留源代码标签。要留存特定预览安装包，请提前另存。

## 6. 怎么把验收过的预览版转成正式版？

**不要直接取消旧预览版的 Pre-release 勾选。** 预览安装包内部版本仍带 preview，正式版要用正式版本号重新构建。以下以 1.0.1 为例，所有命令都要换成实际版本。

### A. 锁定候选版本，准备转正分支

1. 在 Releases 打开验收过的预览版，记下标签和提交 SHA。检查安装、升级、旧配置、USB / 蓝牙、重连和游戏切换。未实测项要如实记录。
2. 确认工作区干净，执行下面的命令。示例标签不存在就停下，不能拿最新 HEAD 顶替。若候选之后又有提交，先看清哪些改动不应进入正式版。

~~~powershell
git status
git fetch origin --tags
git show -s --oneline v1.0.1-preview.22
git log --oneline v1.0.1-preview.22..origin/preview
git log --oneline v1.0.1-preview.22..origin/main
git switch -c release/1.0.1 v1.0.1-preview.22
~~~

如果 main 有候选不包含的修复，先在转正分支整合并重新验证，不能默认为旧预览测试覆盖了这些变化。临近发布时尽量暂停合并无关改动。

### B. 修改版本和更新说明

1. 在 [winui/D2X.csproj](../winui/D2X.csproj) 把 Version 改为 `<Version>1.0.1</Version>`，不带 v，也不带 preview 后缀。
2. 正式发布会按上一正式版以来的全部有效 PR 自动填充，不用复制最后一次预览说明。仅有人工补充时，将 CHANGELOG 的 `## 未发布` 改为 `## D2X 1.0.1`，上方重新放一个空的 `## 未发布`；按需更新主页和指南。
3. 使用 Node.js 22 或更高版本检查。以下示例中的版本号必须替换。

~~~powershell
# 仅在填写了手动版本小节时执行下面两条（取消行首注释）
# node scripts/release-notes.mjs write 1.0.1
# git add -- CHANGELOG.md docs/releases/1.0.1.md
node scripts/release-notes.mjs check 1.0.1
git diff
git add -- winui/D2X.csproj
# 如有改动，另行暂存核对过的主页、指南等文件
git diff --cached
git commit -m "准备发布 D2X 1.0.1，更新版本号和发布说明"
git push -u origin release/1.0.1
~~~

### C. 网页合并到 main

1. 进入 **Pull requests → New pull request**，这次是 **base: main ← compare: release/1.0.1**。检查所有文件差异，不要多带未验收的功能。
2. 写清候选标签、测试范围和升级注意事项。等 `build-and-test` 通过，按第 4 节合并，优先保留合并提交，便于同步两个长期分支。
3. 打开 **Code → main → Commits**，复制这次合并后 main 上的完整提交 SHA。到 **Actions → D2X CI** 确认对应 SHA 的 main 检查也通过。到这里**还没有发布正式版**。

### D. 本地推送正式标签——真正启动发布

在仓库根目录的同一个 PowerShell 窗口逐段操作。先做只读检查；如有报错、版本不匹配、标签已存在或检查未通过，停止。

~~~powershell
git fetch origin --tags
$version = '1.0.1'
$sha = Read-Host '粘贴刚验收的 main 合并提交完整 SHA'
if ($sha -notmatch '^[0-9a-fA-F]{40}$') { throw 'SHA 格式错误' }
git merge-base --is-ancestor $sha origin/main
if ($LASTEXITCODE -ne 0) { throw '提交不在 main 历史中' }
git show -s --oneline $sha
git show "${sha}:winui/D2X.csproj" | Select-String '<Version>'
if (git ls-tree --name-only $sha -- "docs/releases/$version.md") { git show "${sha}:docs/releases/$version.md" }
git tag --list "v$version"
git ls-remote --tags origin "refs/tags/v$version"
~~~

核对版本和正文，最后两条查标签的命令应执行成功且**均无输出**。确认确实要发布后再执行下面两行。只推本次标签，不用 `git push --tags`。

~~~powershell
git tag "v$version" $sha
if ($LASTEXITCODE -eq 0) { git push origin "refs/tags/v$version" }
~~~

### E. 发布后验收

- [D2X Release](https://github.com/ExusiaiSkraCovenant/D2X/actions/workflows/release.yml) 对应标签运行成功：版本、源码、日志匹配；构建并验证安装包，创建草稿，检查附件后发布。不要在网页提前手建同名 Release。
- [Latest](https://github.com/ExusiaiSkraCovenant/D2X/releases/latest) 指向目标版本，附件为 `D2X-1.0.1-Setup.exe`，不是检查版，不带预览后缀。核对下载及 SHA-256。
- 旧正式版、同版本号预览版分别检查更新。最后查看 Nightly 的同步结果。若转正准备阶段已经提升项目版本号，Nightly 可能开始生成下一补丁的预览版；它不代表正式版已发布。

## 7. 用户电脑会不会自己升级？

以 **D2X 1.0.0 标准安装版**为准，入口是 **软件设置 → 关于**。便携或测试副本不能代替安装版验证更新。

| 设置 | 默认值 | 实际效果 |
| --- | --- | --- |
| 更新渠道 | 正式版 | 只看正式版；选「预览版（含正式版）」后才会检查预览版 |
| 启动时检查更新 | 开 | 启动约 5 秒后检查，默认发现新版只提示 |
| 自动更新 | 关 | 打开后正常每 12 小时安排一次后台检查；发现可用版本后等待安全空闲再安装 |

手动更新：切换渠道后点 **检查更新**，核对版本，再点 **更新并重启**。自动安装要求后台发现更新，面板关闭、程序不忙、没有活动应用专属方案、手柄未连接，并处于暂停或已释放设备的状态，连续满足约 30 秒才开始尝试；安装前还会校验安装包并再次判断。

同一基础版本号下，正式版高于预览版：`1.0.1-preview.22 < 1.0.1`。但 `1.0.2-preview.1` 高于 `1.0.1`。切回正式渠道不会自动降级，也不会替用户永久退出预览渠道；想以后只收正式版，需要自己切换渠道。

## 8. 出问题先看哪里？

| 现象 | 下一步 |
| --- | --- |
| main 的合并按钮灰色 | 看是否为 Draft、是否有冲突、最新提交的 GitHub Actions / build-and-test 是否成功。0 人审批不免除测试。不要为了合并关闭保护。 |
| CI 失败或等待授权 | 在 Checks 打开失败步骤，看第一条具体错误。外部 PR 先审查脚本；修复后推送原分支。仅环境偶发失败再用 Re-run failed jobs。 |
| 没有新预览包 | 看 Nightly 的 sync、Summary 和 nightly 是否跳过。同步冲突要在临时分支解决并向 preview 提 PR，不要强推。 |
| 正式发布失败 | 先看 Actions、标签和 Releases 草稿、附件是否已存在。只在确认可安全重试时重跑原标签任务，不重复创建同名发布、不移动已发布标签。代码需要修复时走新补丁版本。 |
| 需要撤销已合并的修改 | 在原 PR 点 Revert（若可用），审查反向 PR 后再合并。撤销代码不会自动撤回已发布安装包；已发版本有问题应发布修复版本。 |

本地基础检查：在 Windows 仓库根目录执行，任一步失败先处理，不继续发布。

~~~powershell
node scripts/release-notes.mjs check
dotnet restore D2X.slnx --locked-mode
dotnet test D2X.slnx -c Release --no-restore
$v = ([xml](Get-Content winui/D2X.csproj -Raw)).SelectSingleNode('/Project/PropertyGroup/Version').InnerText
dotnet publish winui -c Release -o work/ci --no-restore
dotnet publish src/D2X.Daemon/D2X.Daemon.csproj -c Release -o work/ci --no-restore "-p:Version=$v"
./installer/Verify.ps1 -AppDir work/ci
./scripts/Measure-Ram.ps1 -AppDir work/ci
~~~

工程红线与内存基准参见 [工程与可维护性规范](ENGINEERING-STANDARDS.md) 与 [运行时内存优化报告](RAM-OPTIMIZATION-REPORT.md)。完整安装包测试和依赖准备见 [构建和版本维护](RELEASING.md)。工作流原文：[CI](../.github/workflows/ci.yml) · [预览版](../.github/workflows/nightly.yml) · [正式版](../.github/workflows/release.yml)。规则或工作流调整后，以仓库实际配置为准。
