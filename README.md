# Entryleaf

**[下载 Windows x64 预览版](https://github.com/tzzs/Entryleaf/releases/tag/v0.1.0-preview.1)** · [首次运行](RELEASE-NOTES.md) · [Chrome 与 Edge 的直接移交](BROWSER-TRANSFER.md) · [验收](ACCEPTANCE.md) · [威胁模型](SECURITY.md)

解压后从 `Entryleaf\Entryleaf.exe` 启动。此预览只处理内置演示数据和指定测试样本，无法迁移 Chrome 或 Edge 中保存的密码。对于 GitHub 读者，文档里指向 `preview/` 的截图、日志及取证资料仅保留在原电脑，未上传到仓库或压缩包。

本版本整体采用 [GNU 通用公共许可证第 3 版](LICENSE)（SPDX 标识为 `GPL-3.0-only`）。[许可说明](NOTICE.md)列出了原有 MIT 授权及第三方组件的适用范围。

Windows x64 的 WPF 交互原型。默认打开本地 KDBX 4.1 演示库入口，每次启动均锁定。**只用项目生成的样本**。两组测试口令都公开，任何人都可以解锁演示数据。请勿输入真实密码或选择个人浏览器导出文件。

## 直接运行

在 `E:\workspaces\local-vault-bridge` 双击 `Entryleaf.cmd`。新版程序位于 `bin\Release\Kdbx\net10.0-windows\Entryleaf.exe`，需与同目录的 `Entryleaf.Vault.exe` 及其他运行时文件一起使用。旧的无 Kdbx 子目录版本仍是内存原型。不要以管理员身份启动。

### 其他应用能否自动填充

**爱奇艺的测试入口在主程序里。** 创建或解锁本地演示库，进入账号目录的「设置 → 桌面应用」并保持登录建议开启。先在受测版本的爱奇艺打开「密码登录」，自己确认两栏为空。点 Entryleaf 的「空表单测试」，在 30 秒内回到该窗口聚焦账号框。点浮层里的遮蔽测试账号一次，查看账号和密码圆点后清空测试值，切勿提交。关闭设置、锁定、切走已识别的窗口或等建议到期都会停止本次操作。此功能只写入固定无效测试号与一次性样本，不从演示库或浏览器取密码。

[爱奇艺真实窗口的悬浮建议](preview/desktop/video-choice-37052.png) · [选择后两栏](preview/desktop/video-result-42704.png) · [主程序设置页](preview/desktop/window-c54791e9247c429eb2699e3e9725b127/settings.png) · [导入页](preview/desktop/window-c54791e9247c429eb2699e3e9725b127/sources-narrow.png) · [实机条件和限制](DESKTOP-CHECKS.md)

正式客户端实测只覆盖指定 Windows 版本的爱奇艺密码页。验收用 UI Automation 调用一次可见建议按钮，密码框显示圆点，未登录。真人鼠标、真实凭据和其他版本未验收。微信和网易云音乐只检查当前窗口，未识别到可填写的登录表单。另有 `Entryleaf-DesktopCheck.cmd`，只预览爱奇艺提示，45 秒后退出，不填写。

**Windows QQ 9.9.36.53722 的独立检查**。双击 `Entryleaf-QQ.cmd`，60 秒内回到空白的 QQ「账密登录」页面并聚焦账号框。已在真实窗口验证提示出现并在失焦后收起。另一次获授权的实机试验成功填入假号，但密码框没有可见掩码，未提交。一次性试验已结束，当前入口只读，两栏填充仍禁用。查看[实机截图与验证步骤](QQ.md)。

原目录内另有 `Entryleaf-Partner.cmd`，用于两个独立测试程序协作的演示。已验证后台拒绝，前台填入尚未通过。仅用固定假数据，未接入现成第三方应用。查看[独立应用验收与复现步骤](PARTNER.md)。

### 本轮可直接体验

- [账号目录](preview/compact-login/sessions/layout-stars.png) 和 [窄窗](preview/compact-login/sessions/layout-narrow.png) 使用已回读的 9 条演示账号。点行尾星标后可选「常用优先」。本地库的星标随 KDBX 保存，排序选项存在本机偏好内。只读展示目录和本地库互相独立。
- 展开本地库的一行，点「本站演示」进入相应内置站点。聚焦账号框后再选择一条建议。默认先显示该站点的常用账号。内置账号不会发送到其他程序。
- 在「备份与恢复」点「创建备份」。后续有改动时点「核验与恢复…」，先看[差异](preview/compact-login/sessions/layout-restore-narrow.png)。可取消，只有确认才替换主库。覆盖原备份也要先核对差异。只剩备份时入口提供恢复，防止误建空库。
- 「导入账号」按 Windows 系统安装记录显示 Chrome 和 Edge 版本。**两者均未接通直接密码导入**，不扫描个人配置，不使用 PIN 或 Windows Hello 取得浏览器密码。「启动后自动预览」只处理项目内置清单。详见[浏览器能力边界](DESKTOP-CHECKS.md#浏览器导入)。
- [独立 KDBX 核对](BACKEND.md#使用官方-keepass-262-独立核对)已用官方 KeePass 2.62 读取新建的测试库、备份和恢复结果。仅验证单向兼容，公开测试口令不能保护个人数据。
- 本轮的[冲突预览](preview/compact-login/sessions/edge-review.png)来自前台演示窗，使用内置合成清单。以上目录和恢复界面来自离屏 WPF 渲染。最新前台测试状态和阻断见 [本地验收](ACCEPTANCE.md)。

### 第一次使用

- **先看账号目录**。点「浏览 128 个示例账号」。这组内存样本分布在 32 个域名，包含常见站点名和虚构站点。没有密码，也不会访问这些网站。输入 `garden` 查看同站 18 个账号，输入 `garden robin` 找到其中一条。可用星标、常用、最近使用和排序，初始有 8 个星标。示例目录里新增的展示记录在退出预览后清空。
- **试登录建议**。点「登录演示」，再点 Garden Demo 的账号框。建议浮在账号框下方，暂时遮住密码框。点一行填入两栏后收起，不自动登录。按 Esc、移开焦点或切换目标都会撤销建议。此处只支持应用内演示。
- **试持久化**。退出预览，在入口用公开测试口令 A 创建演示库。默认进入账号目录，在侧栏选择「导入账号」或「备份与恢复」。可用「新增账号」选择一个固定合成账号，再确认写入。只有本地演示库支持编辑、删除、备份和恢复。**Chrome 和 Edge 名称标记的是两组合成样本。内置预览不需要任何文件。另保留历史项目样本的手动文件入口。**
- **外观**。默认跟随 Windows 应用主题，可在入口的下拉框或目录「设置」中改为浅色、深色或高对比。主题、建议开关、启动页、样本预览来源、默认勾选系统验证与锁定设置保存在本地，重新启动后仍有效。窄窗点「导航及设置」。
- **键盘**。Ctrl+F 定位搜索，↓ 进入列表，Enter 展开。宽窗在行内展开，窄窗切换到详情。Esc 返回列表并保留查询，再按 Esc 清空查询。登录建议支持方向键和 Enter。

[浅色目录](preview/compact/accounts.png) · [深色目录](preview/compact/accounts-dark.png) · [同站列表](preview/compact/same-site.png) · [窄窗](preview/compact/narrow.png) · [窄窗详情](preview/compact/narrow-detail.png) · [设置](preview/compact/settings.png)

[弹出前](preview/compact-login/light-before.png) · [弹出后](preview/compact-login/light-after.png) · [深色弹出前](preview/compact-login/dark-before.png) · [深色弹出后](preview/compact-login/dark-after.png) · [导入来源](preview/compact-management/import-sources.png) · [备份](preview/compact-management/backup-tools.png) · [验收](ACCEPTANCE.md) · [图标](art/review.png)

### 无需选择文件的演示

1. 在入口使用「测试口令 A」建库，打开「导入账号」。可以预览 Chrome 样本、Edge 样本，或在「两组合成样本」一行点「预览」。
2. 从空库开始，第一批 6 个新增，点「导入并继续」。第二批新增 3 个、完全重复 2 个、密码冲突 1 个。逐条选择保留或替换，确认后目录显示 9 个账号。每批单独提交，取消第二批不撤销已经确认的第一批。完全一致的批次直接跳过。
3. 若希望启动时检查样本，在导入页将「启动后自动预览」从「关闭」改为一个或两个来源。下次启动，首次成功建库或解锁才会生成预览。自动检查不会自动确认或覆盖。重新锁定再解锁不重复检查。
4. 设置中可以将启动后的默认页面改为登录演示。最小化锁定默认关闭，闲置锁定默认 5 分钟，可选 1、5、15、30 分钟。锁定只影响 Entryleaf，不锁定 Windows。关闭本地库时清空最近使用记录和内存中的星标。下次解锁从 KDBX 重新加载星标。仅预览的示例目录不保存星标。
5. Windows 11 可在入口勾选「使用 Windows Hello 验证本机用户」再点建库或解锁。验证由 Windows 负责，取消、失败或失去目标时保持锁定。此选项只演示本机身份验证，公开测试口令仍用于 KDBX。不能保护真实秘密，Windows Hello 也没有授予读取浏览器密码的权限。

「内置合成数据」只使用编译时固定的演示账号。样本导入不会读取浏览器密码存储、监视个人导出文件夹或向其他应用发送输入。浏览器提供的桌面导出说明见 [Chrome](https://support.google.com/chrome/answer/13068232?co=GENIE.Platform%3DDesktop&hl=zh-Hans) 和 [Edge](https://support.microsoft.com/zh-cn/edge/export-passwords-in-microsoft-edge)。请勿选择真实导出文件。

### 批量导入与多网站匹配

下列原有 CSV 流程使用登录演示左侧的文件按钮。从账号目录先点「返回登录演示」，或直接在「导入账号」页选择对应的「选择文件」。

1. 使用测试口令 A 创建空演示库。若已有库，解锁时沿用建库所选口令。已有记录会影响新增计数，下面按从空库开始计算。
2. 选择“Chrome 样本”，在 `samples\batch\` 中打开 `chrome.batch.csv`。预览显示 6 条新增，确认后创建备份。
3. 选择“Edge 样本”，从同一目录打开 `edge.batch.csv`。看 [冲突预览](preview/compact-batch/edge-conflicts.png)。取消时主库保持 6 条，重新选择并确认后变成 9 条。按网站和用户名共同去重，同名不同站会分别保存。同站同名且密码不同时默认保留原密码，可在该行选择“使用新密码”。
4. 登录框聚焦后，只显示当前演示站点的遮蔽账号。左侧的 Garden、Atlas、Studio 链接只切换应用内的演示登录页。切换会清空两栏并撤销原页面建议。可用用户名开头过滤，点一下卡片就填入本站两个字段，不自动提交。
5. 锁定或退出再开，解锁后仍为 9 条。若在第 2 步已备份，恢复会回到 6 条。完全相同的行自动跳过。单独更新冲突项时，先选“使用新密码”，再点“应用选择”。演示组件只允许固定的测试记录，批量 CSV 的文件名、字段、行数和行序均需与项目生成器一致。

| 站点 | Chrome 首次新增 | Edge 新增 | Edge 默认跳过 | 合计 |
| --- | ---: | ---: | --- | ---: |
| [Garden](preview/compact-batch/garden.png) | 2 | 1 | 1 条密码冲突 | 3 |
| [Atlas](preview/compact-batch/atlas.png) | 2 | 1 | 1 条完全重复 | 3 |
| [Studio](preview/compact-batch/studio-dark.png) | 2 | 1 | 1 条完全重复 | 3 |

两份文件由本地脚本生成，不需要操作浏览器。仅在未生成时执行创建命令。脚本不覆盖现有样本。运行实窗检查时保持桌面空闲，测试只使用自己的演示库。离屏测试从 Edge 开始，实窗测试从 Chrome 开始。

```powershell
if (!(Test-Path .\samples\batch\chrome.batch.csv) -and !(Test-Path .\samples\batch\edge.batch.csv)) { node browser-fixtures.mjs --batch }
node browser-fixtures.mjs --batch --check
# 请先按下方步骤构建新版，再运行这两条
pwsh -NoProfile -File .\check-vault.ps1 -Batch -DataOnly
pwsh -NoProfile -File .\check-vault.ps1 -Batch
```

批量测试的窗口内容和固定步骤记录见 [preview/compact-batch](preview/compact-batch)。图像来自已经显示的 Entryleaf 窗口，按运行桌面的 DPI 渲染其客户区。未截取系统标题栏或其他应用。

### 逐条选择密码与账号管理

[两条冲突](preview/compact-management/conflicts.png) · [搜索](preview/compact-management/search.png) · [编辑](preview/compact-management/edit.png) · [删除确认](preview/compact-management/delete.png) · [删除后](preview/compact-management/after-delete.png) · [重启后](preview/compact-management/reopened.png)

- 解锁本地演示库，点左侧“管理账号”。按网站或用户名片段搜索，不区分大小写。输入 `lun` 可找到三个网站的同名账号。清空搜索可查看全部记录。
- “编辑”可分别切换原用户名和带 `-02` 的用户名、导入密码和备用测试密码。只能选择预设的演示值。网站固定，同站重名时无法保存。修改用户名后重导原文件，原用户名可作为新增项出现。
- “删除”会显示网站和遮蔽账号。点“确认删除”只移除当前主库的这一条。已有备份保留原记录。恢复会同时撤销该备份之后的新增、编辑和删除。
- 复现截图时，从空库先导入 Chrome。在“管理账号”中搜索 `lun`，把 Atlas 的密码切换到备用测试密码并保存，再导入 Edge。预览应显示新增 3、重复 1、密码冲突 2。Garden 选“使用新密码”，Atlas 选“保留原密码”。确认后共 9 条。预览期间可以改选，取消不写库，重开预览默认保留原密码。
- 备份这 9 条。搜索 `lyra`，将 Studio 的这条记录改为带 `-02` 的用户名和备用测试密码。再搜 `lun`，删除其中的 Studio 记录。重启并解锁后应有 8 条，搜 `studio` 应看到 2 条。恢复到刚才的备份后回到 9 条。

下列检查会为各自的三个进程创建独立的测试库。构建后从项目根目录运行。第二条会打开本程序及其系统文件选择器，运行时请留出前台。

```powershell
pwsh -NoProfile -File .\check-vault.ps1 -Management -DataOnly
pwsh -NoProfile -File .\check-vault.ps1 -Management
```

### 单条样本体验

从默认目录点「返回登录演示」后即可看到下列 CSV、站点和备份操作。

1. 保持“测试口令 A”，点击“创建演示库”。已有库时，用建库时的 A 或 B 解锁。自动检查使用自己的测试目录，不会预先创建你的演示库。
2. 点击“Chrome 样本”，在 Windows 文件选择器内选 `samples\chrome.demo.csv`。确认预览为新增 1 条，点“确认导入”。取消会丢弃本次预览。再次选择同一份样本只显示跳过重复。
3. 点击“备份”，再点“锁定”。先选 B 验证拒绝，再选 A 解锁。点击“Edge 样本”，选择 `samples\edge.demo.csv` 并确认。此时共 2 条。
4. 关闭程序，重新双击启动器。解锁后点击 Garden Demo 账号框，在下方两张遮蔽卡片中点一张。只有本窗口的账号和密码框会填入，程序不会提交。也可用方向键和 Enter 选择，Esc 收起。
5. 点“恢复备份…”，检查替换提示，确认后恢复到只有 Chrome 样本的状态。再次重启并解锁，仍应为 1 条。**恢复会移除备份后的新增项**。每次替换已有备份也需确认。

主库和唯一备份位于 `bin\Release\Kdbx\net10.0-windows\demo-data\`，文件名分别是 `demo.kdbx` 和 `backup.kdbx`。目录在构建输出下，清理输出可能同时清掉它们。缺少主库且有备份时可选择“从备份恢复到新库”。若主库无法验证，程序不会自动覆盖或修复它。恢复预览按站点和用户名识别账号，改名会分别计为移除旧名和新增新名。同一身份的密码和星标分别统计。

“登录演示”只使用内存，锁定后清空。这个入口用项目根目录的 `garden.synthetic.csv` 测试多行预览，预期新增 2、重复 1、缺账号 1。确认后有 3 个账号。不要用表格软件打开负测文件 `invalid.synthetic.csv`。

## 构建和验证

源码和 Windows x64 预览版共用同一个发布标签。构建下方的 Release 配置后，运行 `pwsh -NoProfile -File .\package-preview.ps1` 在 `bin\packages\` 创建白名单 ZIP 和摘要。再次核对已生成的包使用 `pwsh -NoProfile -File .\package-preview.ps1 -VerifyOnly`。脚本不联网，不覆盖已有发布包。两项 WinRT 程序集与已固定摘要的微软原包核对，KDBX 组件与主程序中内置的摘要核对。

对普通构建使用 `dotnet .\bin\Release\Kdbx\net10.0-windows\Entryleaf.dll --check-desktop-workflow` 验证布局和拒绝条件。实窗测试运行 `.\bin\Release\Kdbx\net10.0-windows\Entryleaf.exe --check-desktop-window`，报告位于 `preview\desktop\window-<运行编号>\checks.txt`。先完成这两个检查可创建本地证据目录，随后按 [BACKEND.md](BACKEND.md) 核对官方 KeePass 读取。个人电脑的一次性验收构建不在源码包内，普通项目不需要它。

在原目录使用 PowerShell 7、.NET 10 SDK、Node.js 22+。无需 npm install。微软 SDK 引用包 Microsoft.Windows.SDK.NET.Ref 10.0.22000.57 固定在原项目 obj 缓存下。在新环境中需先了解 [Windows SDK 许可](https://aka.ms/WinSDKLicenseURL)，仅在首次缺失包时用 `pwsh -NoProfile -File .\verify-windows-sdk.ps1 -Prepare` 从 NuGet 官方源下载并校验。当前机器已生成样本并缓存便携 Go 工具链。仅在首次缺少缓存时用 `pwsh -NoProfile -File .\test\kdbx\check.ps1 -Prepare` 下载并核对锁定的工具链与模块。其余构建与测试使用本地缓存。样本生成器拒绝覆盖已有文件。

```powershell
Set-Location E:\workspaces\local-vault-bridge
if (!(Test-Path .\samples\chrome.demo.csv) -and !(Test-Path .\samples\edge.demo.csv)) { node browser-fixtures.mjs }
if (!(Test-Path .\garden.synthetic.csv)) { node fixtures.mjs }
if (!(Test-Path .\invalid.synthetic.csv)) { node invalid-fixture.mjs }
pwsh -NoProfile -File .\verify-windows-sdk.ps1
dotnet restore Entryleaf.csproj --source .\obj\windows-sdk --packages .\obj\local-packages
dotnet build Entryleaf.csproj -c Release --no-restore -p:UseSharedCompilation=false
npm.cmd test
npm.cmd run demo
pwsh -NoProfile -File .\test\kdbx\check.ps1
$dll = '.\bin\Release\Kdbx\net10.0-windows\Entryleaf.dll'
dotnet $dll --test-import
dotnet $dll --render-preview
dotnet $dll --render-onboarding
pwsh -NoProfile -File .\check-lifecycle.ps1 -DataOnly
dotnet $dll --render-directory
pwsh -NoProfile -File .\check-vault.ps1 -DataOnly
```

仅在本机桌面空闲时运行以下窗口验收。它会打开自己的测试窗口和系统文件选择器，前台不可用时跳过或失败。跳过不计为通过。各个脚本模式均使用独立的 `flow-<GUID>` 演示数据目录，均由三次独立启动完成。基线结果保存在 `preview\compact-vault`。带 `-DataOnly` 的模式使用离屏 WPF 控件和真实本地组件，不验证前台和系统选择器。

```powershell
pwsh -NoProfile -File .\check-vault.ps1
pwsh -NoProfile -File .\check-lifecycle.ps1
dotnet $dll --check-directory
Get-Content .\preview\compact\window.txt
dotnet $dll --check-ui garden.synthetic.csv
Get-Content .\preview\compact-login\last-attempt.txt
```

## 带引号和 BOM 的合成 CSV 回归

新增样本在 `samples\quoted\` 下，使用与基线相同的两个演示账号，只改变 CSV 的表示方式。Chrome 样本为 UTF-8、五列全引号、CRLF。Edge 样本为 UTF-8 BOM、四列部分引号、LF，最后一行无换行符。测试文件由 Node 生成，不能作为浏览器实际导出的证据。不要把个人文件放到样本目录。

```powershell
if (!(Test-Path .\samples\quoted\chrome.demo.csv) -and !(Test-Path .\samples\quoted\edge.demo.csv)) { node browser-fixtures.mjs --quoted }
node browser-fixtures.mjs --quoted --check
pwsh -NoProfile -File .\check-vault.ps1 -Quoted -DataOnly
# 在本机桌面空闲时运行实窗测试
pwsh -NoProfile -File .\check-vault.ps1 -Quoted
```

`-Quoted` 只选择新样本，报告和预览写到 `preview\compact-vault-quoted\`。不加此开关仍选原来的 `samples\`，写到 `preview\compact-vault\`。两个模式都先比对生成器规定的原始字节，样本缺失或不匹配时停止。不会读取预留给手动测试的 `browser-exports\`。在普通 UI 手动体验时，分别点击两个导入按钮并选中 `samples\quoted\` 下对应浏览器的文件。如果已导入过同一账号，预览只显示重复。

## 导入边界与代码

- Chrome 和 Edge 两个入口均使用用户主动选择文件的 Windows 对话框。开发样本由 [browser-fixtures.mjs](browser-fixtures.mjs) 生成。[Import.cs](Import.cs) 逐行核对来源、指定文件名和固定样本字段。Chrome 使用包含空 note 的 5 列样本，Edge 使用 4 列样本。实际浏览器导出另行验收，当前没有个人密码导入能力。
- Chrome 的 [Chromium 写入器测试](https://github.com/chromium/chromium/blob/159.0.8154.112/components/password_manager/core/browser/export/password_csv_writer_unittest.cc) 可用于对照表头。后续只考虑 [Chrome 官方导出](https://support.google.com/chrome/answer/13068232) 和 [Edge 官方导出](https://support.microsoft.com/zh-cn/edge/export-passwords-in-microsoft-edge)。没有访问浏览器配置、数据库或密钥的逻辑。
- [AccountDirectory.cs](AccountDirectory.cs) 与 [DirectoryStyles.xaml](DirectoryStyles.xaml) 管理列表和详情，[ShowcaseCatalog.cs](ShowcaseCatalog.cs) 只提供内存展示数据。[DirectoryChecks.cs](DirectoryChecks.cs) 在隔离实窗中验证目录。
- [Shell.xaml](Shell.xaml)、[Garden.xaml](Garden.xaml)、[Shell.xaml.cs](Shell.xaml.cs)、[DemoSites.cs](DemoSites.cs) 和 [VaultControls.cs](VaultControls.cs) 管理 UI。ILoginIntegration 只绑定同一进程内明确创建的控件。没有跨应用通用输入、全局监听或自动提交。
- [DemoStorage.cs](DemoStorage.cs) 调用 [本地组件](test/kdbx/cmd/demovault/main.go)，只交换操作、公开口令编号、样本编号集合和文件版本摘要。重启时由组件解码并核对条目，WPF 按编号还原固定演示行。[MemoryVault.cs](MemoryVault.cs) 管理解锁会话和临时模式。
- [ImportChoices.cs](ImportChoices.cs) 负责冲突选择，[AccountManagement.cs](AccountManagement.cs) 负责搜索与单条操作。对应实窗和离屏测试分别见 [ManagementChecks.cs](ManagementChecks.cs) 和 [ManagementDataChecks.cs](ManagementDataChecks.cs)。
- [Checks.cs](Checks.cs)、[VaultChecks.cs](VaultChecks.cs)、[DataChecks.cs](DataChecks.cs) 和 [PickerChecks.cs](PickerChecks.cs) 分别覆盖窗口、三进程交互、存储和系统选择器。Node 预览器独立运行，不接受文件参数。图标可选用 Pillow 和 `python -B art/build.py` 重建。

[浅色](preview/compact-login/detached/render-1-96.png) · [深色](preview/compact-login/detached/render-2-96.png) · [高对比](preview/compact-login/detached/render-3-96.png) · [SVG](art/Entryleaf.svg) · [ICO](art/Entryleaf.ico) · [选型](BACKEND.md) · [威胁模型](SECURITY.md) · [验收记录](ACCEPTANCE.md) · [GPL v3](LICENSE) · [原 MIT 声明](NOTICE-MIT.txt) · [KDBX 依赖声明](test/kdbx/THIRD_PARTY_NOTICES.md)
