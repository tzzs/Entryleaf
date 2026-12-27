# Entryleaf 本地库选型记录

**演示库决策（2026-12-20 UTC）**　采用 gokeepasslib/v3 v3.7.2 处理 KDBX 4.1 演示文件。WPF 已接通限定样本的本地组件。测试口令 A 和 B 都是公开的，演示库不接收个人凭据。

**浏览器导入开发构建（2026-12-24）**　[个人库](src/Personal/PersonalVault.cs)独立于下述演示组件，在本机通过 Windows DPAPI 当前用户与独立主密码保护导入结果。密文保存于 `%LOCALAPPDATA%\Entryleaf\personal.vault`。不使用演示库的样本编号、KDBX 文件、备份或恢复功能。格式、风险和限制见[安全说明](SECURITY.md)，操作见[导入指南](BROWSER-TRANSFER.md)。

## 演示库与桌面程序的连接

[构建项目](Entryleaf.csproj) 先离线构建 [Windows 组件](test/kdbx/cmd/demovault/main.go)，将其摘要编入 WPF。[DemoStorage.cs](src/Demo/DemoStorage.cs) 启动时校验组件，使用固定工作目录。组件支持 `create`、`open`、`save`、`merge`、`edit`、`delete`、`pin`、`inspect`、`backup` 和 `restore`。WPF 与组件交换 60 位样本掩码。原有 0–14 编号保持不变。每条可另选备用演示密码（加 15）、带 `-02` 的用户名（加 30）或两者（加 45）。全部 60 个编号均为固定值。同站同名在库内只能存在一个版本，包括编号 5 和 14 对应的冲突项。不同站点允许同名。

- `save` 只追加。`merge` 只能加入原始 CSV 清单内编号 3–14 的记录，如替换必须逐条保留相同站点和用户名。合并无法单独删除账号。
- `edit` 只允许一条记录切换到同一基础编号的其他变体。`delete` 只允许移除一条。所有修改都核对原库版本和结果集合，拒绝无效编号、重复身份或过期请求。
- `pin` 只切换当前库内一条记录的 Favorite 标签。无星标的原有库可照常打开。有星标时输出额外的星标集合，必须是账号集合的子集。编辑沿用原条目的标记，合并按完整站点和用户名继承，删除移除。新增和再次导入不继承已删除条目的标记。
- `inspect` 校验当前库版本、账号集合和备份，返回验证过的备份摘要与编号，不替换任一文件。WPF [比较页面](src/Demo/BackupReview.cs) 只汇总变化计数。替换已有文件时将预览版本传回组件，主库或备份版本发生变化都会拒绝。在 Windows 上实测占用、损坏、错口令与旧确认，见[故障测试](test/kdbx/cmd/demovault/failure_windows_test.go)。
- [逐条选择](src/Demo/ImportChoices.cs) 在界面侧构建目标集合。[管理页面](src/Demo/AccountManagement.cs) 限制可编辑的选项。组件独立检查允许的集合变化，无法证明操作者的意图。此接口只用于本地演示。

组件实际写入 KDBX 条目，读取时解码并核对整组演示字段，只把匹配的编号、星标编号和密文摘要返回 WPF。WPF 从固定清单还原对应值。真实凭据无法通过这个接口存取。锁定撤销内存会话，退出后不持有后台进程。

[编解码边界](test/kdbx/cmd/demovault/codec.go) 仅接收 64 KiB 以内、无压缩且与固定编码器匹配的单块文件。先限制头部与 KDF 参数，再由库验证完整性并解码，随后核对元数据和样本字段。3.7.2 编码器在认证结束块后还输出 36 个零字节。保留原始输出并用 TestPinnedEncoder 固定这项观察。该检查只适用于当前依赖，不能推断其他实现兼容，升级时需要重新核查。

主库写入和备份恢复在同目录暂存、同步、验证、检查版本后用 MoveFileEx 切换。已有文件必须先通过解码，恢复操作也允许主库缺失。独占文件锁用于串行化组件。界面确认替换已有备份或用备份替换当前内容。只保留一个备份版本。检测到旧的主库版本时拒绝提交。该方案尚未验证掉电、恶意并发或 Windows 权限继承。见 [组件测试](test/kdbx/cmd/demovault/main_test.go) 与 [窗口和存储验收](ACCEPTANCE.md)。

## 选择依据

| 实现 | 许可、维护与审查依据 | 决策 |
| --- | --- | --- |
| [gokeepasslib](https://pkg.go.dev/github.com/tobischo/gokeepasslib/v3) | [MIT 许可](https://github.com/tobischo/gokeepasslib/blob/v3.7.2/LICENSE.md)，具备公开源码、标签和测试。[3.7.1 与 3.7.2 发布记录](https://github.com/tobischo/gokeepasslib/releases)涉及截断处理、未知元素、附件和 Argon2id。3.7.2 发布于 2026-12-20。 | 通过本地实验准入。最新改动较新，未知元素可能被跳过，只改写本项目的演示文件。 |
| [Rust keepass](https://docs.rs/crate/keepass/0.18.9/source/README.md) | MIT，项目对 KDBX 4.1 写入仍标为实验性。 | 可评估独立读取对照，暂不选作写入端。 |
| [.NET Pidamg.KeePass.Kdbx](https://github.com/pidamg/keepass-dotnet) | MIT，已发布版本仍在 [0.x](https://www.nuget.org/packages/Pidamg.KeePass.Kdbx)，原生 .NET 路线但版本积累有限。 | 跟踪 API 稳定性和独立审查。 |
| [kdbxweb](https://www.npmjs.com/package/kdbxweb) | MIT，npm 的 2.1.1 距今约五年。仓库与 npm 版本不同，Argon2 还需外部实现。 | 不采用陈旧分发包，也不补写密码学。 |
| [PyKeePass](https://github.com/libkeepass/pykeepass) | 可读写 KDBX 3/4，GPL-3.0。 | 尚未核对其传递依赖与组合分发条件，当前未引入。 |

没有找到涵盖 gokeepasslib 3.7.2、其依赖以及此适配器的独立审计结论。当前可以由第三方逐行复核、重跑，但公开源码和单机验证不能替代审计。当前只对 MIT/BSD 组件的内部演示用途作工程筛选，未对外分发或作法律结论。

## 源码与复核路径

- [固定源码提交](https://github.com/tobischo/gokeepasslib/tree/edf2a2c9155641eb88069796417dbb9d7374011d)对应 Go 官方模块代理的 v3.7.2 来源记录。核对了 database.go、decoder.go、header.go 和上游读写示例。使用库的 KDBX 4.1 选项，打开 ValidateHashes 并在写入前保护密码字段。库创建盐、生成密钥并完成全套编解码。按 [RFC 9106 第 4 节](https://www.rfc-editor.org/rfc/rfc9106.html#section-4)第二档的内存、迭代和并行度配置 Argon2id（64 MiB、3、4），解码后回查参数。
- [go.mod](test/kdbx/go.mod) 与 [go.sum](test/kdbx/go.sum) 固定完整测试构建所用的四个外部模块。go list -deps -test 实查为 gokeepasslib/v3 3.7.2、[tobischo/argon2 0.2.0](https://pkg.go.dev/github.com/tobischo/argon2)、golang.org/x/crypto 0.61.0、golang.org/x/sys 0.51.0。第一个 MIT，后三个 BSD 三条款，已核对包内声明并保存[许可及版权文本](test/kdbx/THIRD_PARTY_NOTICES.md)。
- [Go 官方下载](https://go.dev/dl/) Windows amd64 1.26.12 压缩包的 SHA-256 为 9c7ccefaccc9865cc5493fb02f6eddc053d45acbc6e86f30ab6c400613d7fcf4。仅在项目 obj/kdbx-check 解压，沿用机器原 Go 安装。使用官方模块校验数据库，go mod verify 通过，测试禁用模块代理和自动切换工具链。需从可信缓存或干净源运行，压缩包摘要不能保证解压后的文件未被本地进程修改。
- 运行 [check.ps1](test/kdbx/check.ps1) 与 [vault_test.go](test/kdbx/vault_test.go)，命令见 README。独立的 TestSyntheticVault 使用 os.Root 限制在本次临时目录内。每轮独立生成随机主口令、错误口令和假条目。备份是验证过的完整加密文件，使用独占创建和同步写入，读取后比对并重新解码。这个独立测试只向新位置恢复。组件另行测试已有演示库替换。
- [实际测试记录](preview/kdbx-checks.txt)包含 KDBX 4.1 回读、锁定拒绝读取和备份、错误口令撤销会话、解码器直接拒绝错误口令及损坏、恢复失败不产生半成品、移除本轮临时原库后仅凭备份恢复。锁定只撤销适配器引用，无法证明托管内存清零。早期单库记录没有覆盖跨实现读取。新增的独立核对见下节。

## 使用官方 KeePass 2.62 独立核对

2026-12-23 UTC。在原 Windows 目录用 [Entryleaf.Vault.exe 的构建源](test/kdbx/cmd/demovault/main.go)创建全新的 KDBX 4.1，写入三个站点、三个预设样本和一个星标。没有使用浏览器、个人库、CSV 或命令行明文凭据。独立的 [C# 读取器](test/kdbx/KeePassInterop.cs)以 Microsoft .NET Framework 4.8 编译，按[官方开发文档](https://keepass.info/help/v2_dev/plg_index.html)引用便携版 KeePass.exe 中的 KeePassLib。关闭可选原生库，使用内存流。读取器不接受路径、任意主口令或导出请求。主项目明确排除其源文件，运行和分发目录不含 KeePass。

- [组件回归](preview/desktop/storage-08b2b7681cda4f589c3533482f797ef7.txt)共 13 个顶层测试通过。覆盖锁定拒绝、错误测试口令撤销会话、原库及备份损坏拒绝、旧版本拒绝、替换失败、验证与恢复。
- [独立读取结果](preview/desktop/interop-0eed427f001447f1987d32deb19da361.txt)和[首次完整通过记录](preview/desktop/interop-7399a27b69244fb5a1054d594b22ef8c.txt)分别使用新目录。两轮均通过条目内容、密码保护标记和星标比对，独立打开原库和备份。错误测试口令、改动的加密内容、截断内容均被官方读取器拒绝。增加一条测试记录后由 Entryleaf 恢复原备份，密文版本与备份一致，KeePass 再次读到原来的三条。
- 验证中 Windows PowerShell 5.1 的脚本策略不允许启动，未改执行策略。直接在 PowerShell 7 中调用 Framework 程序集时类型加载失败。最后沿用项目的 pwsh 7 脚本，由系统 Framework 编译器构建测试读取器。起初对损坏文件返回的 IOException 无法归类。对照固定版官方源码后，只认可指定读取方法与完整损坏错误的严格匹配，其他 I/O 错误继续失败。
- 结论仅涵盖 Entryleaf 生成的固定子集向官方 KeePass 的单向读取。反向读写、扩展字段、独立 Windows 账户、真实凭据和独立审计仍未通过。不能凭此将公开演示口令用于个人密码。

[测试脚本](test/kdbx/check-keepass.ps1)固定[官网便携包](https://keepass.info/download.html)、[发布摘要](https://keepass.info/integrity.html)和签名证书。Windows x64 的受测版本信息如下。

| 核验对象 | 值 |
| --- | --- |
| KeePass-2.62.zip SHA-256 | `49B008E4CA9E9DB9CB22E1173EC0F7676235B5309D7B47213CF81010CD1BBEED` |
| KeePass.exe SHA-256 | `AFB89B74AE1B8519F483D600095F4DF8D86628178AF6ACDC5F2B23888C89C3F3` |
| Authenticode | Valid，Dominik Reichl，证书指纹 `7D31591AF4F25C5C1869BA51A9BA22286D422870` |
| 核对诊断的官方 2.62 源码包 SHA-256 | `9C07B0539A013EE5E22B26FD806E472C1858BC2F3F7B3B4406F4404774263AC0` |

先按 README 构建 Release。首次准备仅在明确指定 `-Prepare` 且本地缓存缺失时请求官网指向的固定发布包。准备时校验包后仅提取所需程序集。默认命令直接复核已有缓存。脚本使用 `obj\keeper-check` 下独立的运行目录及 `preview\desktop\interop-*.txt`，不会安装 KeePass。

```powershell
pwsh -NoProfile -File test\kdbx\check.ps1
pwsh -NoProfile -File test\kdbx\check-keepass.ps1 -Prepare
pwsh -NoProfile -File test\kdbx\check-keepass.ps1
```

## 原先评估的独立应用

### KeePass 2.x / KeePassLib

- [官方发布完整性页](https://keepass.info/integrity.html)列出 2.62、2.61.1 等版本与签名。以 2.62 为调研基准。进入评估前检查[安全公告](https://keepass.info/help/kb/sec_issues.html)，记录修复版本与维护响应。
- [官方许可](https://keepass.info/help/v2/license.html)为 GPL-2.0-or-later，组件另有声明。[官方插件教程](https://keepass.info/help/v2_dev/plg_index.html)通过引用 KeePass.exe 使用 KeePassLib，示例目标是 .NET Framework。尚未确认可直接供 .NET 10 桌面进程使用的官方独立库、支持承诺或二进制兼容性。同名第三方 NuGet 包不能继承官方来源证明。
- [文件事务说明](https://keepass.info/help/kb/faq.html)描述默认先写临时文件再替换，空间不足可导致事务失败。须确认拟用 API 也开启事务，失败时禁止改用直接覆写。需实测 Windows 文件权限继承、文件占用和崩溃恢复。
- [上游审查说明](https://keepass.info/help/kb/trust.html)不能证明候选版本、所选构建和 Entryleaf 的适配代码都已受评。需取得对应版本审查材料、差异和整改记录。

### KeePassXC

- [官方下载页](https://keepassxc.org/download/)提供 2.8.0 和历史发布入口。[验签指南](https://keepassxc.org/verifying-signatures/)说明签名与 SHA-256 摘要。以 2.8.0 Windows 包作为互操作对照候选。
- [2.8.0 的 COPYING](https://github.com/keepassxreboot/keepassxc/blob/2.8.0/COPYING)列出 GPL-2 或 GPL-3 及单独组件条款，[用户指南](https://keepassxc.org/docs/KeePassXC_UserGuide)以 GPLv3 描述应用。须核对确切构建、所选许可与随包组件。指南列出的 CLI 可直接操作数据库，但本项目不经 argv、终端或标准流传递凭据。尚未确认满足本项目约束的稳定嵌入 API。
- 同一指南的 Safe saves 默认在同目录写临时库并原子替换。对照测试须记录实际保存模式，关闭不安全降级，验证权限不足、锁冲突或中断后原库可读。应用默认设置不能证明独立调用底层代码时具有相同行为。
- [上游审查目录](https://keepassxc.org/audits/)列出的范围包括 2.7.9 Windows 10 和 2.7.4 源码。[2.7.4 报告摘要](https://keepassxc.org/blog/2023-04-15-audit-report/)涉及数据库读写，也指出锁定后的内存清理有改进空间。未确认这些结论覆盖 2.8.0、所选 Windows 版本或本项目。

## 接口和供应链门槛

1. Entryleaf 当前采用 [MIT License](LICENSE)，并保留[许可说明](NOTICE.md)、[原 MIT 声明](NOTICE-MIT.txt)与各第三方组件的原有许可。若未来引入 copyleft 后端或原生库，须按实际链接、进程通信、打包与分发方式独立审查许可兼容性与对应义务。
2. 固定上游发布、不可变源码提交、签名者指纹、包摘要、构建工具链、目标架构、所有传递依赖及许可证，生成 SBOM。分别对 KeePass 的 .NET 引用与 KeePassXC 的原生运行库留档。禁用浮动版本和在线回退。在两套干净环境离线重建，比较未签名产物，解释每个差异。上游验签只核对来源与完整性。已完成本机 Go 测试和官方读取器交叉检查，未复现两套独立构建。
3. 后端只提供会话解锁、锁定撤销、按已验证应用标识列出遮蔽摘要、按一次性选择取单条、原子导入、加密备份及恢复验证。生产接口不得沿用含明文字符串的演示 Account。取值前复核会话、窗口、字段和授权，锁定或焦点变化撤销待处理选择。拒绝未授权、提权或无法确认的目标。不引入跨应用通用输入。
4. 仅接受经过验证的 [KDBX 4.x](https://keepass.info/help/kb/kdbx.html) 子集，交由成熟实现完整验证后才允许访问。无法确认版本、认证失败、超限或取消均拒绝，禁止自动修复、降级、创建空库覆盖和记录异常原文。

## 发版阻断验收清单

下列项目针对将来可能采用的通用 KDBX 后端。当前的 [Windows 个人库与便携加密备份](SECURITY.md)有独立的[测试记录](ACCEPTANCE.md)和[发版手册](.github/release/README.md)。2026-12-27 的跨系统构建比对和 DPAPI 恢复测试不证明通用 KDBX 双向兼容。以下项目仍须用隔离的 Windows 测试账户与合成条目验证，留存版本、操作、固定结果码和聚合计数。

- [ ] 两端互建、互读、修改后再打开。核对 Unicode、重复项、附件、历史和未知扩展，不能无损保留时拒绝改写。
- [ ] 用户 A 手动锁定、超时、切用户和实际锁屏期间取消取值。用户 B 无权读 A 的受限目录、备份和会话。分别验证副本缺少正确凭据时拒绝，以及在授权恢复环境持正确凭据时可恢复。可移植 KDBX 本身不绑定 Windows 账户。
- [ ] 在已通过的合成故障测试外，再测缺失密钥文件、不支持的版本和超限输入。拒绝返回部分条目，原库和备份不变。旧的合法副本回滚另测，完整性验证不能判断新旧。
- [ ] 验证磁盘满、只读、文件占用、并发改写、保存中断和进程退出。原库或已完整提交的新库可重新打开，不能静默覆盖冲突。检查临时文件、ACL、标准流、日志和诊断工件未泄露标记。
- [ ] 跨账户和独立实现的加密备份恢复到独立位置，重开并核对条目后方可切换。损坏备份恢复失败不影响工作库。完成升级与回退演练、独立安全审查和许可复核后再决定是否进入下一阶段。
