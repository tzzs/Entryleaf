# Windows x64 发版手册

**真实密码存储仍待验收。** [Release](../workflows/release.yml) 的审批范围是 Windows 二进制及随附文件。Release Please 可能先创建标签和源码版本。标签、[CI](../workflows/ci.yml) 成功或源码下载页都不能证明签名、实机验收或独立评审已完成。

## 独立构建与复验

本地自用的源码构建无需购买公开信任签名。先按[个人构建与独立评审](REVIEW.md)使用可信源码、合成账号和独立的 Windows x64 环境复核。脚本生成 `dist/local-build.json` 和 `dist/Entryleaf.cdx.json`。使用 `core.autocrlf=false` 检出，保持文件字节不变。自包含发布时不把本机 Git 签出信息写入调试标识，提交 ID 仍由物料清单和审批流程单独核对。

正式发版另须核对同一提交、标签、源码版本和未签名目录摘要。审核人在干净仓库中按以下方式确认候选标签。不要使用待发版作业自己输出的值作为独立审批依据。

```powershell
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$tag = (Read-Host '输入已核准的候选标签').Trim()
if ($tag -cnotmatch '\Av[0-9]+\.[0-9]+\.[0-9]+(?:-[A-Za-z0-9.-]+)?(?:\+[A-Za-z0-9.-]+)?\z') { throw '标签格式错误' }
$commit = git rev-parse --verify HEAD
if ($commit -cne (git rev-parse "refs/tags/$tag^{commit}")) { throw '标签与审核提交不同' }
if ((Get-Content -LiteralPath .\package.json -Raw | ConvertFrom-Json).version -cne $tag.Substring(1)) { throw '版本不符' }
pwsh -NoProfile -File .\.github\release\reproduce.ps1 -Commit $commit
```

## 自动检查的覆盖范围

- 本机运行[存储检查](../../test/release/check-storage.ps1)需使用普通 Windows 账户。它在临时目录中用不同进程创建合成库、备份、恢复、重开、改密和复核，比较源文件及全部字段，检查并发恢复、权限变化、只读、模拟空间不足和 14 个进程中断点。Node.js 独立核对备份中的全部合成字段。测试项目单独编译，发布包检查拒绝测试组件和故障注入入口。断电记录自测只检查判定逻辑。
- [CI](../workflows/ci.yml) 的两台托管 Windows 虚拟机通过临时构件交换固定的两个合成密文文件，仅保留一天。第二台校验文件摘要，验证本机 DPAPI 正常、源库无法打开、加密快照可恢复，并独立重建和比较发布文件。它还在新建的 96 MiB 虚拟磁盘上检查 Windows 实际空间不足错误。不得在开发机上启用托管环境变量。
- [安装检查](../../test/release/check-installer.ps1)要求支持 [Hash 参数](https://jrsoftware.org/ishelp/topic_filessection.htm)的 Inno Setup 6.5 以上版本。脚本用同一源码的不同版本号模拟升级和回退。每次成功后逐文件核对并运行安装的 `Entryleaf.exe`，未取得退出码时验收失败。分别占用启动程序、主 DLL、存储组件和语言资源，验证升级前拒绝且旧文件不变。仅在一次性的 GitHub 托管 Windows 环境启用正式安装登记、升级中断和卸载，在各步骤比较同一份合成个人库和备份的摘要，重新打开并恢复记录。真实旧版仍须另行验证。
- 安装器先在目标卷生成临时文件。通过摘要、独占读回和文件属性检查后，才使用[同一个文件句柄改名](https://learn.microsoft.com/en-us/windows/win32/api/winbase/ns-winbase-file_rename_info)，拒绝覆盖已存在的目标。两个隔离安装包分别测试复制时摘要不符，以及最后一步的摘要不符、独占冲突、长度异常、缺少删除权限和目标名称冲突。后五种应返回 21，无可启动入口，已验证的主 DLL 保持不变。逐种复测修复。失败可能留下临时文件，修复时仅清理能确认与安装内容完全相同的副本。

- 卸载时只删除与安装包长度和摘要都一致的普通启动文件。未能独占打开、验证或标记删除时，文件可能保留。托管测试会检查正常卸载，并在重装后放置同名同长度的无关文件，确认再次卸载不改变其内容。

本机可在受信任的临时构建目录中运行以下命令，测试包禁用安装登记、快捷方式及自动启动。脚本输出临时测试目录路径。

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

## 复测内存、分页与删除残留

仅在有还原点且与个人资料隔离的合成测试机中进行。将构建清单摘要、Windows 版本、账户权限、浏览器版本和每轮测试范围写入验收记录。可参考[最近一次实测](../../ACCEPTANCE.md)。

1. 分别为主密码、只预览、只保存、显示详情、待确认冲突、备份和删除样本分配独立的合成标记。只检查测试程序持有的对象。测试器用摘要校验输入，及时清零构造样本的缓冲区。验证密钥和显示用的内存页在压力下仍然锁定，隐藏后字符清零，锁库后密钥清零且待确认预览失效。分别在显示详情、等待接收、预览未确认时锁定 Windows，复核原库摘要、接收目录清理和重新验证。
2. 使用空白的独立虚拟磁盘作为客机唯一分页盘，记录实际使用峰值及系统加密和关机清理设置。保持系统保护开启。每轮更换标记，分别设置 ASCII 和 UTF-16LE 普通内存对照。缺少相应编码的同轮阳性对照时，不能根据零命中判断保护有效。出现命中时同时排查应用、测试器及系统组件，保留有争议的结果。
3. 在另一块独立测试盘上，按大小和写入方式配对检查保留、直接删除、手选覆盖删除及自动接收。自动接收在给出路径前验证 EFS 目录，在收到文件时核对其加密属性。测试确认、取消和重启后凭收据清理。无法启用 EFS 时应拒绝发放自动接收路径。
4. 正常关机，核实专用虚拟盘标识与长度，仅统计各自预先指定的完整测试标记。检查跨读取边界的匹配，保留阳性和阴性对照。仅报告逻辑块结果。宿主机、客机系统盘和日常使用的磁盘不在范围内。完成后恢复测试机并移除临时盘。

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
2. 等待 `READY 14`。14 个进程分别在首次恢复、写主库、更改主密码、写加密备份和接收合成 CSV 的不同阶段暂停。脚本没有关机能力。确认虚拟机名称、快照和进程存活后，仅对测试机执行断电重启。必须在屏幕所示 UTC 截止时间前开始新一次系统引导。4 分钟从首个子进程启动前计时。未就绪、正常退出或超时都应中止本次测试。
3. 使用原测试账户和同一路径，以 `-Mode Verify` 复验。检查清单时限、检查点、系统本次启动的异常重启事件 41、首次恢复能否重试、主密码切换前后状态、每个合成字段、备份完整性和导出清理。逐项记录结果，之后恢复快照。虚拟机重置能检验客户机文件系统行为，无法覆盖宿主机断电或物理设备写缓存丢失。

## 签名和受保护环境

### 选择发布身份

- [微软 Artifact Signing 资格](https://learn.microsoft.com/en-us/azure/artifact-signing/quickstart)目前要求公开信任的个人开发者位于美国或加拿大。中国大陆个人不符合这个选项的地域条件。私有信任或自签证书不能为普通下载者提供相同的发布者验证。无需为本地源码测试购买服务或导入根证书。
- 开源项目可先核对 [SignPath Foundation 条件](https://signpath.org/terms)，包括开源许可证、持续维护、已有对应形式的发行版和公开文档。符合条件再[提交申请](https://signpath.org/apply)。基金会证书的发布者是基金会。请先确认项目、地区、目录签名和整套签名顺序能否被接受。
- 如需以个人身份签署非商业开源发行版，可咨询 [Certum 的个人开源签名条件](https://support.certum.eu/en/code-signing-required-documents/)。先向官方确认目前是否接受中国大陆个人、可用的身份核验方式、费用、证书显示名称，以及对 EXE、DLL、CAT 和时间戳的支持，再决定是否购买。以上其他服务均未在本项目中接入或验证。
- 身份核验由申请人在服务商官网完成。不得通过 PR、聊天或仓库提交证件、口令、令牌或私钥。更换签名服务需要改造并复验签名步骤，不能把其他服务的账号直接写入 Azure 变量。

### 配置发布流程

当前自动发布仅接入 Azure Artifact Signing。以下操作由有权限的维护者在公开发行前完成。

1. 先在 GitHub 保护主分支和版本标签。要求独立评审和两项 Windows 检查。选择 [Settings → Environments](https://docs.github.com/en/actions/how-tos/deploy/configure-and-manage-deployments/manage-environments)，新建 `password-release`，设置可信的 Required reviewers，勾选 Prevent self-review，关闭管理员绕过。限制为已保护的 `main` 和受保护的版本标签，按实际使用的触发方式收紧范围。
2. 符合资格时，在 Azure 通过公开信任身份核验后建立签名账户与证书配置。按[实际 GitHub OIDC 声明](https://docs.github.com/en/actions/reference/security/oidc)把联合身份限定到此仓库和环境，仅授权签署指定证书配置。不要将长期密钥上传 GitHub。
3. 在该环境设置下列变量。每次更换提交都要重新评审并独立计算未签名目录摘要。工作流提交、已审核的主分支 CI 提交、标签指向的提交须一致。PR 临时合并提交不能替代这些检查。

| 环境变量 | 来源 |
| --- | --- |
| `AZURE_CLIENT_ID`、`AZURE_TENANT_ID`、`AZURE_SUBSCRIPTION_ID` | Azure 应用、租户和订阅 |
| `SIGNING_ENDPOINT`、`SIGNING_ACCOUNT`、`SIGNING_PROFILE` | 签名服务区域端点、账户和证书配置 |
| `ENTRYLEAF_PUBLISHER` | 预先核准的完整证书主题，大小写须一致 |
| `REVIEWED_COMMIT`、`REVIEWED_PAYLOAD_SHA256` | 本次审核批准的 40 位小写提交 ID 和 64 位未签名构建摘要 |

审批后，工作流先签 `Entryleaf.Vault.exe`，重建主程序以绑定新摘要，再签署主程序、安装包和目录文件。上传前验证五份文件及时间戳，并用待上传的安装包测试升级中断、修复和回退。上传后重新下载五份文件核对。人工验收须由审批人核实。如上传后的复核失败，附件可能已公开，应立即暂停分发，保存证据、调查并通知受影响用户。不要把失败的版本标为可用。

## 下载后复核

在受信任、已审核的源码目录中运行。将同版安装包、便携 ZIP、`Entryleaf.cdx.json`、`SHA256SUMS.txt` 单独放进 `.\review\assets`，将 `Entryleaf.cat` 放在 `.\review`。从独立可信渠道取得核准的完整发布者主题、版本、提交和目录文件摘要。不要从待验证安装包本身取发布者作为预期值。

```powershell
$ErrorActionPreference = 'Stop'
$env:ENTRYLEAF_PUBLISHER = Read-Host '输入批准的完整发布者主题'
$params = @{
    Assets = '.\review\assets'
    Catalog = '.\review\Entryleaf.cat'
    Commit = (Read-Host '输入已核准的 40 位提交 ID').Trim()
    Version = (Read-Host '输入不含 v 的版本号').Trim()
    ExpectedCatalogSha256 = (Read-Host '输入独立核实的 64 位目录文件 SHA-256').Trim()
}
$digest = .\.github\release\verify-distribution.ps1 @params
```

脚本只校验，不启动下载的程序。校验通过后如需核对解包版，解压至全新目录，再以 `check-publish.ps1 -Directory <目录> -ExpectedSha256 $digest` 逐项比对。签名后的摘要与签名前不同。安装版另需核对卸载器等安装器生成的文件。发生错误时停止安装并复核来源。
