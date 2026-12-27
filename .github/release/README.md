# Windows x64 发版手册

**真实密码存储仍待验收。** [Release](../workflows/release.yml) 的审批范围是 Windows 二进制及随附文件。Release Please 可能先创建标签和源码版本。标签、[CI](../workflows/ci.yml) 成功或源码下载页都不能证明签名、实机验收或独立评审已完成。

## 独立构建与复验

由另一位审核人在独立的 Windows x64 环境复现候选版。使用全新检出，检出前设 `core.autocrlf=false`，不要复用构建缓存。使用 PowerShell 7.4+、.NET SDK 10.0.405 和普通桌面账户。在仓库根目录执行，`$tag` 换成候选标签。任何失败都应暂停放行。

```powershell
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$tag = 'v0.2.0'
$commit = git rev-parse HEAD
if ($commit -cne (git rev-parse "refs/tags/$tag^{commit}") -or (git status --porcelain)) { throw '检出不符' }
dotnet new globaljson --sdk-version 10.0.405 --roll-forward disable
pwsh -NoProfile -File .\verify-windows-sdk.ps1 -Prepare
pwsh -NoProfile -File .\test\kdbx\check.ps1 -Prepare
pwsh -NoProfile -File .\test\release\check-storage.ps1
pwsh -NoProfile -File .\restore-publish.ps1
dotnet publish Entryleaf.csproj -c Release -r win-x64 --self-contained true --no-restore "-p:Version=$($tag.Substring(1))" -p:UseSharedCompilation=false -o .\bin\publish\win-x64
$dll = '.\bin\publish\win-x64\Entryleaf.dll'
foreach ($test in '--check-release-files','--check-personal-vault','--test-import','--check-browser-import') {
    dotnet $dll $test
}
$commit
.\.github\release\check-publish.ps1
pwsh -NoProfile -File .\.github\release\audit-go.ps1
.\.github\release\new-sbom.ps1 -Commit $commit
```

对照同一标签另一次干净构建的提交和 `Unsigned payload SHA256`。摘要覆盖签名前的发布目录，排除 PDB。另查 `dist\Entryleaf.cdx.json` 的源码版本、依赖、许可和维护状态。记录两台机器的环境、摘要、[安全评审](../../SECURITY.md#发版前)、整改复核与实机结果。禁止用待发布作业自身输出代替独立复现证据。

## 自动检查的覆盖范围

- 本机运行 [存储检查](../../test/release/check-storage.ps1) 需使用普通 Windows 账户。它会创建临时测试库，验证目录权限变化、只读文件、模拟空间不足、写入和更改主密码期间进程退出、备份恢复和中断接收清理。Node.js 独立核对备份中的全部合成字段。测试项目单独编译，发布包检查拒绝测试组件和故障注入入口。
- [CI](../workflows/ci.yml) 的两台托管 Windows 虚拟机通过临时构件交换固定的两个合成密文文件，仅保留一天。第二台校验文件摘要，验证本机 DPAPI 正常、源库无法打开、加密快照可恢复，并独立重建和比较发布文件。它还在新建的 96 MiB 虚拟磁盘上检查 Windows 实际空间不足错误。不得在开发机上启用托管环境变量。
- [安装检查](../../test/release/check-installer.ps1) 使用两个不同版本，逐文件核对安装、升级和回退。分别占用启动程序、主 DLL、存储组件和语言资源，验证升级前拒绝且旧文件不变。检查旧版符号文件与程序集匹配时可清理，改动过的同名文件须保留。脚本仅在一次性的 GitHub 托管 Windows 环境启用正式安装登记、升级中断和卸载。本地可在受信任的临时构建目录中运行以下命令，测试版禁用安装登记、快捷方式及自动启动。测试输出目录会打印到终端，包含两个测试安装包和测试日志。

```powershell
pwsh -NoProfile -File .\test\release\check-installer.ps1 -Compiler (Get-Command ISCC.exe).Source
```

- 发布恢复流程核对 Windows SDK 和运行时归档的版本、发布者签名、SHA-512 和解包内容。还原完成后清理对应的 Windows x64 编译输出，避免 WPF 增量生成文件影响摘要。Go 检查扫描实际编译的演示组件。检查发布目录时一并核对运行时许可文件，生成 SBOM 时比对 Go 模块和运行时的许可原文。依赖升级后应复核上游公告、许可证和固定摘要。
- 签名前校验主分支同一提交最近一次 CI 的两个 Windows 作业都已成功。不接受 PR、其他分支或跳过的作业。若标签创建时 CI 尚未完成，完成后再重试发版。上传前复核远端标签，不覆盖已上传的同名附件。已发布的版本需要修订时请用新版本号。

## 放行前的人工检查

仅在可还原的隔离测试机上使用合成账号，保留原库和离线备份。

- 在账户 A 建库并制作加密备份。账户 B 不能直接打开 A 的本地库。换机或重装后仅用备份和备份口令恢复到空目录，设置新主密码，重启后逐字段核对。试错口令、损坏文件、已有库，确认原库字节不变。
- 实际锁屏、切换用户、闲置和切换前台，检查明文收起、旧会话失效及重新验证。用未同步的独立浏览器资料完成 Chrome 和 Edge 官方导出，验证取消、占用、迟到写入和进程中断后的清理与警告。检查手选原件、临时目录、剪贴板历史及诊断日志。
- 使用容量受限的专用测试卷实测空间耗尽和写入期间断电重启，只接受完整旧版或新版。演练安装、升级中断、回退到已验证版本和恢复备份。核对桌面集成授权边界及存储后端互操作性。未覆盖的场景保留为阻断项。
- 分别验证当前用户和所有用户安装。全机安装后以普通权限启动，检查程序目录不可写、个人库入口可用、演示库能建库与重开、主题能跨进程保留。确认演示文件和偏好只在用户目录。提权启动时个人库入口应拒绝操作。升级和卸载前后比对已有个人库及加密备份的摘要。
- 若测试演示库的可选 Windows Hello 验证，使用临时本地账户，分别检查未配置、取消、成功及 60 秒后返回。成功仅能打开演示库，拒绝或超时不得改写演示文件。每次检查都核对个人库没有被创建或解锁。
- 将含合成标记的测试源文件和工具与待检目录分离。记录每次扫描的编码、读失败、链接、大小上限和命中数。两个测试账户注销后补查其可读用户目录、系统临时目录、错误报告、应用程序及系统事件。用已知命中样本校验扫描方法。文件级检查不覆盖内存、分页、物理介质或已删除文件。

## 安装中断与恢复

1. 用普通测试账户备份并验证合成个人库，记录库与独立备份的摘要。使用前一版已核准安装包建立对照，记录安装目录、安装方式和文件清单。测试用版本号只能证明更新逻辑。
2. 在可还原的测试机中，升级写入主 DLL 后中断安装。确认不能通过 `Entryleaf.exe` 启动混合版本。安装日志报告验证失败、退出码非零（包括自检未完成的 `21`）或入口缺失时，停止使用。不要直接运行 DLL、从其他版本拼装文件或删除个人库。
3. 复核安装包签名与发布清单，在相同账户和目录按原安装方式重新安装。要求安装器退出码为零、日志含 `Entryleaf installation verified`，且安装目录逐项匹配签名版。先检查个人库和备份摘要，再开库并逐字段复核。回退前另查旧版能否读取当前库格式，必要时在独立空目录从备份演练恢复。
4. 核对安装目录的额外文件。中断后可能留下 Inno 的 `is-*.tmp`。安装器只处理根目录中符合临时命名规则且与已核验安装文件或卸载程序内容完全相同的副本。残片或未知文件不按通配符删除。托管回归单独记录中断时与发布文件前缀逐字节相同且其余字节全零的临时文件，修复后逐一复核其摘要，其他意外文件仍报错。

## 在离线虚拟机中验证断电恢复

只在已拍快照、仅有合成数据的 VMware 测试机上执行。测试机命名为 `ENTRYLEAF-QA`，禁用网络、共享文件夹及剪贴板。宿主机及日常使用的虚拟机不能作为断电目标。使用已还原依赖的临时构建目录准备只读光盘。

```powershell
dotnet publish test\release\Entryleaf.StorageChecks.csproj -c Release -r win-x64 --self-contained true --source .\obj\local-packages --packages .\obj\local-packages -p:UseSharedCompilation=false -p:DebugType=None -o .\obj\power-disc\test
if ($LASTEXITCODE) { throw '存储测试构建失败' }
Copy-Item -LiteralPath .\test\release\check-power.ps1 -Destination .\obj\power-disc\test
```

1. 将 `obj\power-disc` 的内容制成卷标为 `ENTRYLEAF_QA` 的只读光盘。仅将该光盘接入测试机。在光盘根目录运行 `powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\test\check-power.ps1 -Mode Hold`。
2. 等待 `READY 10`。此时 10 个进程分别在写主库、更改主密码、写加密备份以及接收合成 CSV 的不同阶段暂停。脚本本身没有关机能力。确认虚拟机名称、快照和进程存活，在 4 分钟内仅对测试机执行断电重启。未就绪或超时都应中止本次测试。
3. 使用原测试账户和同一路径，以 `-Mode Verify` 复验。检查新启动时间、系统异常重启事件 41、主密码切换前后状态、每个合成字段、备份完整性和导出清理。逐项记录结果，之后恢复快照。虚拟机重置能检验客户机文件系统行为，无法覆盖宿主机断电或物理设备写缓存丢失。

## 签名和受保护环境

在 GitHub 环境 `password-release` 限制可部署的分支和标签，设置独立审批人并禁止自审。Azure OIDC 联合身份限定到该仓库和环境，仅授予指定 Artifact Signing 证书配置的签名权限。以下变量由受信管理员配置。

| 环境变量 | 来源 |
| --- | --- |
| `AZURE_CLIENT_ID`、`AZURE_TENANT_ID`、`AZURE_SUBSCRIPTION_ID` | Azure 应用、租户和订阅 |
| `SIGNING_ENDPOINT`、`SIGNING_ACCOUNT`、`SIGNING_PROFILE` | 签名服务区域端点、账户和证书配置 |
| `ENTRYLEAF_PUBLISHER` | 预先核准的完整证书主题，大小写须一致 |
| `REVIEWED_COMMIT`、`REVIEWED_PAYLOAD_SHA256` | 本次审核批准的 40 位小写提交 ID 和 64 位未签名构建摘要 |

审批通过后工作流先签 `Entryleaf.Vault.exe`，再重建主程序绑定其新摘要，签署主程序、安装包和目录文件。工作流校验签名、时间戳、组件摘要和文件集合。人工检查结果须由审批人核实，流水线不会代为验证。

## 下载后复核

从可信的已审核源码运行脚本。将同版安装包、便携 ZIP、`Entryleaf.cdx.json`、`SHA256SUMS.txt` 单独放进 `.\review\assets`，将 `Entryleaf.cat` 放在 `.\review`。从独立受信渠道取得完整发布者主题并设置 `$env:ENTRYLEAF_PUBLISHER`。先验证签名目录与载荷，再解包至全新位置。

```powershell
$ErrorActionPreference = 'Stop'
$assets = '.\review\assets'
$cat = '.\review\Entryleaf.cat'
$verify = '.\.github\release\verify-signature.ps1'
& $verify -Path $cat
if ((Test-FileCatalog -CatalogFilePath $cat -Path $assets) -ne 'Valid') { throw '文件与签名目录不符' }
$version = '0.2.0'  # 换成核准标签去掉 v 后的版本
& $verify -Path "$assets\Entryleaf-$version-win-x64-setup.exe"
$dir = ".\review\unpacked-$version"
if (Test-Path -LiteralPath $dir) { throw '请使用全新解包目录' }
Expand-Archive -LiteralPath "$assets\Entryleaf-$version-win-x64-portable.zip" -DestinationPath $dir
& $verify -Path "$dir\Entryleaf.exe","$dir\Entryleaf.dll","$dir\Entryleaf.Vault.exe"
dotnet "$dir\Entryleaf.dll" --check-release-files
if ($LASTEXITCODE) { throw '配套组件摘要不匹配' }
```

便携 ZIP 由签名目录覆盖。还需对照 SBOM 中的提交、版本和文件摘要，核对安装后的三个二进制与解包版一致。验证失败时停止分发，保留失败证据并复查同一候选版本。
