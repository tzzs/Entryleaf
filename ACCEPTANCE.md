# Entryleaf 本地验收

## 2026-12-29 内存、分页和虚拟磁盘残留（UTC）

**仍限合成数据测试。** 在同一台离线 Windows 11 专业版虚拟机（内部版本 28000）中，以普通测试账号复测 [`bfd561f`](https://github.com/tzzs/Entryleaf/commit/bfd561f5c8ba76ce7c3827fb33c4624390d9cc10)。409 个未签名应用文件的清单 SHA-256 为 `53F262B36C5C8E93CD90B4A550B26C6CA8F76A7DB41DB6B89C7902A9BC7518B0`。每轮使用不同的合成标记。测试程序与发布文件分开。只有指定测试程序和测试账号参与，未使用个人凭据。

### 修复依据

- `275b9b0` 的预览持有 4,096 个密码字符串。自动接收、取消和中断恢复后，专用文件盘在两轮大样本中均能检出完整的测试密码。现在先给专用空目录启用 EFS，核对收到的文件确实已加密，再读取。无法验证则停止。
- `e5524bb` 的预览改为加密记录。第一轮分页检查未检出完整密码，第二轮仍检出预览标记 10 处和接收后保存与显示样本 4 处，均为 UTF-16LE。后续改为在操作结束时清零用户名、密码和备注，显示时锁页，隐藏后清零。开库时给 DPAPI 提供固定的解密缓冲区。
- 中间构建将保存与显示分开后，第一次在分页盘上检出只保存样本 1 处 ASCII 匹配。测试工具也在复制这个标记。将比对改为使用摘要后，两轮都没有复现。模拟原比对方式的独立对照曾命中 1 处。无法确定首次匹配来自应用还是测试工具。这次结果单列，最终构建使用新标记重测。

### 最终候选的两轮压力测试

客机内存 4 GiB，唯一分页文件为专用盘上的 3,072 MiB 文件。关机清空和分页加密设置读数均为 0，测试没有更改这两项设置。只收缩合成测试进程的工作集。两轮均施加 3,072 MiB 内存负载，正常关机后统计完整标记。

| 轮次 | 场景 | 分页峰值 MiB | ASCII 分页对照 | UTF-16LE 分页对照 | 分页盘凭据命中 | 手选分段写入后残留 |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| V | 预览、保存、显示、重开 | 2,476 | 49,151 | 49,151 | 0 | 1 |
| W | 同上，另含压力下的备份和恢复 | 2,760 | 49,151 | 49,151 | 0 | 0 |

- 每轮 4,096 条预览仅向界面提供遮蔽列表，原始输入已清零。工作集查询确认密钥页在压力前后、显示页在绘制和收缩工作集后仍已锁定。锁库后两段密钥数据清零，旧预览无法提交，读取被拒绝。
- 实际绘制了包括密码行的多行内容。每轮都检查了初次显示和重开后的显示，隐藏后整个字符数组为零，页锁已释放。强制回收后，显示对象和数组的两条弱引用中仍有一条存活。判断依据是直接检查缓冲区内容，不能靠对象回收判断清零。
- 分页盘未检出测试主密码、预览、只保存、显示或待确认样本的完整标记。W 轮另在持续内存压力下提交 4,096 条记录、创建加密备份并恢复到新库，核对总数及最后一条的三个字段。批量用户名、密码、备注、原主密码、备份口令和新主密码在两盘均为零命中。
- 自动接收、取消和凭收据恢复对 146 与 12,434 字节文件均为零命中。手选的 128 行文件一次写入后直接删除，每轮仍有 128 处匹配。对同一写法进行同句柄覆盖、刷盘并删除后，两轮均为零。分段写入的文件即使逻辑覆盖成功，仍可能有旧副本。
- 客机内的导入、个人库和 96 项窗口检查通过。本机隔离目录通过分进程恢复、权限、模拟写满和 14 个中断点检查。同一操作者在两个目录完成干净构建，409 个文件的清单摘要相同。

### 原生浏览器与 Windows 锁屏

Chrome 159.0.8154.113 和 Edge 159.0.4402.78 各用一份空白配置，在浏览器界面导入两条独立的虚构记录。经 Windows 重新验证后，分别导出 339 和 323 字节的 CSV。两份实际文件都继承了 EFS 加密。测试程序调用候选版的接收、预览、提交和重开逻辑，确认接收文件和目录已删除，四对账号与密码匹配，显示后缓冲区清零。关机后两块测试盘都未检出这四个完整密码。上一轮的磁盘与内存负载标记仍可检出。浏览器这一轮没有单独施加分页压力。

在正常启动的 WPF 窗口中先提交两条虚构记录，再分别于下列时刻锁定 Windows。每次均收到了系统锁定与解锁通知。

1. 预览 128 条待确认记录并施加 1,376 MiB 内存负载后。
2. 处于等待 Edge 写入加密接收目录的状态时。
3. 验证 15 秒自动隐藏并重新显示一条记录时。

三次均确认锁屏后没有遗留接收目录，个人库文件摘要未变。返回系统后没有详情，应用要求重新验证。错误主密码被拒绝，正确主密码只能打开原有两条。本轮关机后未检出锁屏测试的完整密码标记。分页峰值仅 18 MiB，同轮压力标记未检出，仅用此轮验证锁屏行为。

### 读取范围与结论边界

仅在虚拟机正常关机并核对盘标识后，顺序读取本轮新建的 4 GiB 分页盘和 768 MiB NTFS 文件盘。查找完整的 64 字符 ASCII 和 UTF-16LE 标记，跨块保留 127 字节。计数指完整匹配次数，不能换算为账号数。分页盘上另有用于确认盘身份的样本。系统盘、浏览器原始资料、宿主内存和宿主分页文件均未读取。未制作进程转储，也未擦写物理设备。

只验证了程序持有的指定对象和这两块盘中的完整标记。不能排除内存其他副本、碎片、系统缓存、压缩内存、休眠、转储、卷快照和备份。普通固定数组仍可能换出。手选文件覆盖只针对当前逻辑文件。虚拟盘无法验证 SSD 控制器内部的旧页和重映射块，不能据此声明[物理介质已经净化](https://csrc.nist.gov/pubs/sp/800/88/r2/final)。

## 2026-12-28 候选版浏览器迁移与系统锁屏复测（UTC）

在断网的 Windows 11 专业版虚拟机中，用全新的普通账户和两份空白浏览器资料复测 `275b9b0`。客机内按清单核对 409 个应用文件，清单 SHA-256 为 `9DF081AA3960CE0AAD11506C9B37A9C27B98CC429BCBDBA9A8D60D794491C722`。直接运行未签名的候选程序，仅使用合成数据。

| 浏览器 | 原生导入与导出 | Entryleaf 接收与预览 | 退出后重新读库 |
| --- | --- | --- | --- |
| Chrome 159.0.8154.113 | 导入 2 条，经 Windows 身份验证后导出 | 新增 2 条，无冲突、重复或跳过 | 2 条，12 个字段相符 |
| Edge 159.0.4402.78 | 导入另外 2 条，经 Windows 身份验证后导出 | 新增 2 条，无冲突、重复或跳过 | 共 4 条，24 个字段相符 |

- 从收到导出文件写入通知到观察到目录消失，Chrome 约 1.33 秒，Edge 约 1.22 秒。确认导入前均未发现导出 CSV、接收目录或待清理收据。当前剪贴板已无接收路径，开启的历史记录中只读到事先放入的对照文本。
- 显示中的账号详情按 15 秒设置自动收起。重新显示时调用 Windows 锁屏，另一次在等待 Edge 导出时按 Win+L。两次均收到系统锁定及解锁事件，原内容不可见，错误主密码被拒绝，正确主密码可重新打开 4 条记录。等待中的接收目录在 Windows 解锁前已消失。
- 注销普通账户后，用独立临时管理员复查。首次有一个 Windows 错误报告临时文件被占用。最终一轮读取 1,877 个文件和 1,037 条事件，读取错误为零，未命中测试密码或主密码标记。跳过 49 个重解析点或脱机项。错误报告目录中的 5 份 CSV 均无浏览器密码表头。
- 个人库目录未命中测试站点、用户名或备注。Chrome 和 Edge 原始资料各有 1 个文件命中站点及用户名。4 个 Windows 最近项目快捷方式和 1 个跳转列表文件保留接收路径片段，另有 4 个文件命中随机接收目录编号。详见[迁移说明](BROWSER-TRANSFER.md)。

以上检查仅覆盖指定样本、文件、事件和剪贴板，不覆盖内存、分页文件、未分配空间或物理擦除。开发版仍限合成数据，发布条件见[安全边界](SECURITY.md)。

## 2026-12-27 本机合成恢复复验（UTC）

以 `61c779f` 为起点复核并修正恢复、导入和安装流程。本节记录修复后在本机普通 Windows 账户中使用隔离临时目录的测试。以下历史虚拟机记录有各自的构建范围，不能作为新文件已通过实机断电、浏览器或锁屏复测的证明。

- 使用两个合成账号，分别在新进程执行建库与备份、恢复、重开、改密及复核。逐条核对 6 个字段和目录权限，验证拒绝覆盖、原库及备份字节不变。双进程都到达首次建目录的位置后才允许继续，连续 3 轮每轮仅一次提交。独立 Node.js 读取器验证合成备份。测试在自己的临时文件中查找指定 UTF-8 和 UTF-16 明文标记，未扫描系统分区、内存或用户数据。
- 14 个子进程中断点包括首次恢复建目录、写入、刷盘和提交。提交前退出可重试，提交后可直接打开。首条记录封装后模拟失败，未提交文件且原会话可用。仅自测断电记录判定，未对宿主机关机。
- 离屏界面回归包含同站相同遮蔽名、反向排列的替换项、Edge 第五列备注、后台保存与接收记录占用。通过触发窗口停用处理程序和实际等待 15 秒分别检查用户名收起。没有使用个人浏览器资料或真实账号。

多个 AI 分别复核存储、导入和安装流程，仍需未参与开发的人员独立评审。个人库继续限用合成数据。

### 对应应用文件的离线中断复验

本轮应用来自 `69e72fbf66bfc3e82ab8f08ba42450a4516e4960`。409 个未签名文件的目录摘要为 `9DF081AA3960CE0AAD11506C9B37A9C27B98CC429BCBDBA9A8D60D794491C722`。本机、两台 [Windows CI 机器](https://github.com/tzzs/Entryleaf/actions/runs/52162525854)与离线 Windows 11 客机的清单一致。以下结果只覆盖这份应用和对应的存储检查代码。

- 客机临时普通账户运行实际 EXE 的三个自检，核对进程退出码及 93 项离屏导入断言后停用账户。先前尝试曾直接在光盘上读取合成样本、以提权账户运行界面检查，或未能取得普通账户进程退出码。均未计入通过结果。重新从只读光盘复制两份合成密文到客机固定盘后核对摘要。
- 独立测试程序在客机中同时停在 14 个检查点。20:27:52 UTC 全部就绪，20:28:05 UTC 对该虚拟机执行一次硬重置。20:28:34 UTC 重新引导，验证此次启动的 Windows 事件 41、时间窗口和所有检查点。首次恢复 4 个阶段、现有库写入 3 个阶段、改密 3 个阶段、备份 3 个阶段及接收 1 个阶段全部通过。未对物理机断电。
- 重置前后分别验证宿主机绑定的库被拒绝，独立备份能恢复，所有字段和访问权限正确。客机正常关机后还原测试前快照，光驱和串口断开，虚拟磁盘链检查通过。本轮未重做下节旧版的真实浏览器导出和系统锁屏操作。

## 2026-12-27 Windows 11 系统级复验（UTC）

**个人库仍限合成数据。** 本轮验证的是本地未签名的候选代码。还需[独立审核人复现构建和复核安全性](.github/release/REVIEW.md)。公开发行另须完成[受保护的签名发布与下载复核](.github/release/README.md)。不要将这里的测试结果用于旧预览包。

离线 VMware 客机为 Windows 11 专业版 x64 28000.1450，启用安全启动和虚拟 TPM 2.0，断开网络、主客机剪贴板、共享目录和拖放。使用两个独立普通账户 A、B 和一个临时系统检查账户。最后另用只做扫描的临时账户，在上述三者都注销后复查占用文件。全部密码及账号为测试值。基线提交为 `45e0dbb2b5ad9b306b58ac9923408cf101c701d9`，含本地未提交修改。两端用 .NET SDK 10.0.405、Go 1.26.12 和独立空目录编译。客机仅使用只读介质上的 151 个构建输入文件、固定工具链、依赖及校验清单。4 个 Windows 包的 SHA-512、签名与解包内容均已校验。409 个待签名文件的 SHA-256 逐一相同，目录摘要为 `3BD14B157D6C57CB177EFD1196186ABEEE8CB8AC230295BA865C2B22C2C75873`。这是同一操作者跨系统复现，仍须由独立审核人复核。

| 检查 | 结果 |
| --- | --- |
| 跨系统与跨账户 | 宿主机生成的本地库不能在客机打开，独立加密备份可以恢复。B 自己的本地库可打开，直接读取 A 的原库被文件权限拒绝。复制 A 的密文到 B 的受保护目录后，提供正确的 A 主密码仍不能解锁。 |
| 真实窗口 | A 经安装版保存加密备份，B 在空目录用文件选择器恢复 2 条记录。错误口令、复用备份口令及错误的当前主密码均被拒绝。成功改密后自动锁定，旧主密码失效。已有库和损坏备份由独立检查验证拒绝覆盖。重启后 A、B 均逐字段核对，包含中文、引号和换行。 |
| 浏览器迁移后再恢复 | A 将包含 4 条实际浏览器导出记录和 2 条原记录的个人库制成加密备份。B 在另一空目录通过安装版的存储接口恢复，正常重启后逐字段复核 6 条记录及访问权限。A 的主密码和备份口令均不能直接打开恢复库。两个用户原有库和备份文件保持不变。 |
| 会话与显示 | 新版在普通账户下实际验证失焦收起、显示 15.03–15.06 秒后隐藏、空闲 300.234 秒后锁定、Win+L、切换至 A 并返回 B。收到锁定、断开、连接、解锁事件后旧会话不可继续使用。新会话须再验证。安装版窗口的显示保护标志为 17，测试密码未出现在检查的无障碍属性中。 |
| 全机安装 | 在受保护的 Program Files 中安装及升级，检查全机登记和 409 个文件。普通权限可进入个人库，无法写入主程序、主 DLL、存储组件和卸载器。以管理员权限启动时个人库入口拒绝访问。卸载后安装目录、全机登记消失，两名测试用户的 3 份个人库文件、2 份加密备份和演示库、偏好共 7 个文件摘要不变。 |
| Windows Hello | 限演示入口。未配置、取消、超过 60 秒才完成正常系统验证均保持锁定，文件未变。临时账户配置 PIN 后，在期限内可打开演示库并重新锁定。全程未创建个人库。未测试人脸和指纹。 |
| 浏览器接收 | 核对同一版的 409 个文件后，用普通用户和全新离线配置分别验证 Chrome 159.0.8154.113、Edge 159.0.4402.78。各用内置密码管理器导入 2 条测试记录，按系统提示验证身份并导出到 Entryleaf 接收路径。检查时接收目录、CSV、待清理记录均为零。关闭程序后逐字段核对，导入 Chrome 后共 4 条，导入 Edge 后共 6 条。新增的 4 条中每条 6 个字段均相符，原来的 2 条未变。 |
| 复制与清理 | 用普通文本对照确认 Windows 剪贴板历史有效。接收路径带排除标记，未进入历史。两款浏览器退出后，当前剪贴板与历史中均未检出测试密码标记或接收路径。另验证两次迟到写入均保留警告和待清理记录，重试可清除指定文件。 |
| 空间与故障 | 96 MiB NTFS 测试卷实际耗尽时，保存、改密、备份都保留既有数据，释放空间后可重试和恢复。另验证 10 个进程退出点。强制重置客机后核对新启动时间及 Windows 事件 41，主库写入、改密、备份各 3 个阶段和 CSV 接收共 10/10 通过。首次演练缺少验证清单，结果作废，在独立目录完整重跑。 |
| 安装与恢复 | 用基线源码和独立测试版本号模拟旧版。普通账户安装、四处文件占用导致的失败、升级中断、修复、回退、卸载、重装均完成。最后一轮逐个核实 B 的 3 份个人库文件（现用库及两份保留的旧库）和 3 份加密备份，摘要均未变。回退后原版 407 个文件匹配，额外三份是经验证的运行库许可文本。未用实际旧版签名安装包模拟版本回退。 |
| 桌面与互操作 | 客机桌面流程 222 条断言通过。官方 KeePass 2.62 能读取演示 KDBX 的 3 条样本和 1 个星标，恢复备份通过。该结果仅覆盖演示库单向读取。个人库加密备份另由 Node.js 验证全部字段。常规发布版三进程演示库流程共 61 条检查，另用单独的 [Partner 测试构建](PARTNER.md)通过 36 条策略断言和自建双进程前后台验证。全程未向现成第三方应用写入密码。 |

12 月 26 日实际浏览器导出的构建摘要为 `B1B971F7C9B67AB81A8E1FC5877733632C4C481E9895F095D688C8A4B16D9C10`。本轮修复演示库与偏好路径后，409 个文件中只有 `Entryleaf.dll` 变化。两轮数据分别记录。12 月 26 日记录还包含占用、异常退出、超时和手选 CSV 等场景。物料清单演练核对了 417 个组件和全部 409 个文件的摘要，`govulncheck` 对实际发布目录中的 Go 组件未报告已知漏洞。

**发现与整改**

- 全机安装后，原代码曾尝试把演示库和偏好写入 Program Files，普通用户无法建库或保存主题。修复后改用当前用户目录。实测建库、重开、保存和跨进程恢复深色主题，程序目录没有相应副本。已有的用户配置目录内旧演示数据继续使用。
- 从只读介质复制测试库时，原只读属性导致测试无法清理。改为新建受保护的临时文件并复制字节。复验原文件属性和摘要均未改变。
- 旧安装器遇到被占用的文件时曾部分更新。现在先检查每个目标，四种占用情况下所有旧文件保持不变。只回收与旧程序集匹配的调试符号，改过内容的同名文件继续保留。
- 升级中断曾留下可启动的混合版本。新安装器在更新期间停用入口，核验其余 408 个文件后最后安装并校验启动程序。使用与发布版相同的压缩方式，在写入期间中断安装，确认无启动入口，修复后 409 个文件全部匹配。另用故意写错 DLL 摘要的检查包做反向验证，全新安装或覆盖安装均返回退出码 21，未留下启动程序。
- 多轮中断在程序目录留下 4 个不完整的 Inno 临时文件。逐字节复核后，2 个与 `clrgc.dll` 的前缀匹配，2 个与 `D3DCompiler_47_cor3.dll` 的前缀匹配，其余字节均为零。安装器不猜测不完整文件的归属。修复时已确认的完整临时副本被清理，另行放置的同名模式无关文件保持原样。

**明文与系统报告**

在浏览器复验前，A、B 登录时分别有 56 和 52 个文件被占用。两账户注销后，分别扫描 2,577 和 2,279 个文件，读取错误为零，未检出本轮标记。对 22 个合成标记逐项验证 UTF-8、UTF-16LE、UTF-16BE 跨读取边界的检出能力，66 项对照均通过。

初次按程序名检查错误报告时，虚拟机名也触发了匹配。单独比对 XML 计算机名和事件内容后，只在判断报告归属时排除该主机名字段。明文检测仍检查完整事件与解码文本。

浏览器导出及跨账户恢复后，A 登录时有 73 个文件被占用。A、B 注销后复扫两人的目录，文件读取错误为零。在登录新账户后，Windows 错误报告目录曾有 1 个文件被占用，严格检查返回 11。原检查程序重试时读取错误为零。原检查账户登录时仍有 70 个文件被占用。该账户注销后，另一个限时账户完成以下复查，结束时即停用。各范围单独统计，子目录不重复相加。

| 三个测试账户全部注销后 | 读取文件 | 跳过重解析点或脱机项 | 读取错误 | 超过 512 MiB | 标记命中 |
| --- | ---: | ---: | ---: | ---: | ---: |
| A，含浏览器资料 | 3,225 | 46 | 0 | 0 | 0 |
| B，含新恢复的库 | 2,330 | 45 | 0 | 0 | 0 |
| 原检查账户，排除已知测试源码和工具链目录 | 2,188 | 45 | 0 | 0 | 0 |
| Windows 错误报告 | 153 | 0 | 0 | 0 | 0 |
| Windows 临时目录 | 373 | 0 | 0 | 0 | 0 |
| 回收站 | 5 | 0 | 0 | 0 | 0 |
| 测试交换区及操作日志 | 72 | 0 | 0 | 0 | 0 |

三份用户目录共读取 7,743 个文件，未发现 CSV。合计跳过 136 个重解析点或脱机项。Windows 错误报告目录的 36 份诊断 CSV 未检出浏览器导出表头。应用程序、系统及两类 PowerShell 事件共 2,762 条，读取错误和测试标记命中均为零。仅因主机名匹配的 61 条报告未计入应用相关报告。

检查限于上述范围和指定合成标记，未检查物理扇区、未分配空间、已删除数据、分页、内存、卷影副本或第三方副本。虚拟机强制重置没有覆盖物理设备掉电时的缓存行为。结果不能证明安全擦除。

## 2026-12-26 Windows 11 专业版离线虚拟机实测（UTC）

**通过两款浏览器的合成密码迁移与清理复测。** 仍限测试数据，发布签名和独立评审未完成。使用同一台 VMware 虚拟机的测试快照，断开网络、共享目录、拖放和主客机剪贴板。用独立的普通 Windows 账户运行浏览器和 Entryleaf，浏览器未登录、未同步。只通过浏览器的密码管理器导入测试文件、确认导出，按 Windows 安全窗口的提示验证临时账户。没有从日常配置提取密码。

| 修复版测试 | Google Chrome | Microsoft Edge |
| --- | --- | --- |
| 浏览器版本 | 159.0.8154.113 | 159.0.4402.78 |
| 浏览器导入与导出 | 2 条，267 字节 | 2 条，255 字节 |
| 实际导出格式 | 5 列，含备注与转义引号 | 5 列，含备注与转义引号 |
| 自动接收后重新开库 | 2/2 匹配 | 2/2 匹配 |
| 本次从最终写入事件到删除事件 | 约 0.88 秒 | 约 0.98 秒 |
| 自动接收后、确认入库前后 | 接收目录、收据、剪贴板路径均已清理 | 接收目录、收据、剪贴板路径均已清理 |

关闭客户端后，用独立测试程序通过个人库接口重新打开，逐条核对来源、站点、用户名、密码和备注。四条记录全部匹配，覆盖逗号、双引号和中文。上表耗时来自单次文件事件，不能作为删除时限。

- 两款浏览器在此环境都可能只打开新标签页。按[操作说明](BROWSER-TRANSFER.md)手动打开设置并使用「只复制接收路径」完成迁移。缺少具名卸载项时，界面也能通过签名验证过的安装文件显示正确版本。
- 取消接收会清理仍属于本次操作的剪贴板内容。用户后来复制的其他文字或完全相同的路径均保留。复制时检查了排除历史、云同步和监视器的标记。该检查不证明所有第三方软件都会遵守标记。
- Chrome 写入后强制结束客户端，重启前检测到 1 个含测试密码的 CSV。下次启动在解锁前清理文件、接收目录、收据及路径。Edge 文件被占用时取消，界面显示明文警告，检测到 1 个含测试密码的 CSV。释放占用后重新进入个人库，文件和收据清除。两次异常后再次开库，原有四条记录不变。
- 另建空库，用系统选择器手动导入两款浏览器另存到独立目录的文件。确认后各保留 1 个明文原件，未自动删除。两次将原件换成同名无关文件，点删除均被拒绝且替代内容保留。放回原件后重试，扫描未再找到明文测试标记。关闭客户端、重开手动导入的密码库，四条记录再度全部匹配。

- 不写入文件，实际等待 5 分钟。接收超时后，目录、收据和本次复制的剪贴板路径均清理完成。退出后再次开库，四条记录仍匹配。
- 从干净目录重建，409 个待签名发布文件的整体摘要与虚拟机实测构建一致。个人库、浏览器导入、桌面流程（223 条断言）、存储中断与备份、Go 和 Node 回归通过。

**明文检查范围**　浏览器和客户端关闭后，在该测试用户的个人目录（含临时目录、下载和浏览器配置）与本次测试文件目录查找四个合成密码和测试主密码的 UTF-8、UTF-16LE、UTF-16BE 字节序列。扫描 774 个可读文件，约 57 MiB，未检出测试密码标记或 CSV。剪贴板无测试密码或接收路径，待清理记录为零。7 个文件不可读，跳过 19 个链接，未能检查该用户的回收站目录。单文件上限 128 MiB，本次无超限文件。未检查内存、分页文件、卷影副本或已删除的磁盘扇区。文件删除不能证明安全擦除。

## 2026-12-24 浏览器导入开发构建

Windows 本机，开发版未打包。使用[操作指南](BROWSER-TRANSFER.md)所述的用户确认导出流程。下面的日志和截图保存在原电脑，均为合成数据或不含账号值的状态信息。

| 范围 | 验证结果 |
| --- | --- |
| 编译与解析 | Release 0 警告、0 错误。`--test-import` 退出 0，含合成样本规则、Chrome 和 Edge 列映射、UTF-8、引号、换行、备注、空用户名、国际域名、端口、同批歧义、跨批冲突和容量限制。 |
| 实际浏览器 | 通过各自独立、全新且离线的测试配置，在 Chrome 159.0.8154.113 和 Edge 159.0.4402.78 中分别加入虚构站点记录。打开两个设置地址，确认 Chrome 显示「导出密码 / 下载文件」，Edge 的「…」菜单显示「导出密码」。未点击导出、触发系统认证或访问用户现有配置。 |
| [导入流程](preview/compact-login/browser-236656f8a12b4d8fbb0d89137944fcf5/checks.txt) | `--check-browser-import` 共 44 条通过记录。向专用路径写入合成 CSV，实测空占位、临时改名、占用、超时、清理、损坏、取消、后台隐藏、手动打开提示和只读选择。Chrome 新增 2 条，Edge 新增 1 条、重复 1 条、冲突 1 条。后台不能选择或取消替换，也不能提交。前台选择替换后重开验证 3 条及来源。核对搜索、互斥显示、计时 15 秒后自动隐藏、锁定和取消在途接收。 |
| [个人库重复验证](preview/compact-login/personal-stress-8143a7d5bc9f4502bcdf7c257a8bebf1.txt) | 初版替换文件时在 30 轮中复现 2 次 [Windows 1175](https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-replacefilew)。改为同目录写入并解密校验、版本复核、重命名替换。重新运行 [PersonalVaultChecks](test/checks/PersonalVaultChecks.cs) 30 轮全部通过，每轮包括错误主密码、篡改、截断、文件被占用时原库不变、并发保存、过期拒绝、连续 12 次写入和重开。 |
| 窗口与回归 | [非激活窗口](preview/desktop/window-4d4de474e75c4b4cb5b038d424ac0818/checks.txt)、[216 条桌面断言](preview/desktop/ui-925971164b834841b4a31641f4be40e9/checks.txt)、[18 种离屏布局](preview/compact-login/detached/layout.txt)、启动页与目录渲染均通过。五组 `-DataOnly` 多进程检查、13 项 KDBX 测试、9 项 Node 测试均通过。 |

[启动入口](preview/compact-login/browser-236656f8a12b4d8fbb0d89137944fcf5/start.png) · [Chrome 导入](preview/compact-login/browser-236656f8a12b4d8fbb0d89137944fcf5/chrome.png) · [Edge 窄窗](preview/compact-login/browser-236656f8a12b4d8fbb0d89137944fcf5/edge-narrow.png) · [冲突选择](preview/compact-login/browser-236656f8a12b4d8fbb0d89137944fcf5/conflict-narrow.png) · [高对比目录](preview/compact-login/browser-236656f8a12b4d8fbb0d89137944fcf5/directory-contrast.png)

**验证范围**　WPF 测试替换浏览器启动、文件选择和前台判断，实际运行窗口控件、文件接收、解析、加密保存与回读。测试未用系统剪贴板、个人资料或真实密码。在已运行的无头实例中，再次用命令行打开网址没有出现新标签，普通测试网址也相同。尚未验证正常桌面的自动跳转、浏览器认证和「另存为」到接收目录的全过程。页面提供手动设置地址和接收路径。免文件移交、物理锁屏、个人库备份恢复和独立安全评审均未验收。

## Windows x64 预览 0.1.0-preview.1

2026-12-23 UTC。以下 `preview/` 路径仅供原电脑核对，仓库不含客户端画面、个人配置、库或原始日志。下面的结果覆盖合成数据。未通过项保留到下一次独立验收。

| 范围 | 实测结果 |
| --- | --- |
| 构建 | 主程序、常规桌面检查、QQ 检查的 Release 构建均为 0 警告、0 错误。[二进制摘要](preview/desktop/release-e92a7c5bb3c34bae842b14dffa823276.txt)核对通过，主程序不含临时取证和 KeePass 独立读库工具 |
| 界面 | [216 条离线断言](preview/desktop/ui-de3fdbb36b304bb1a3dd194e73578a4d/checks.txt)通过。[主程序窗口](preview/desktop/window-93be274e861144c586c9f209ee09b98a/checks.txt)在 175% DPI 验证侧栏、设置、后台拒绝、返回、宽窄导入、浏览器状态与锁定。未操作其他应用或触发认证 |
| 生命周期 | `pwsh -NoProfile -File .\check-lifecycle.ps1 -DataOnly` 三个进程共 49 条断言通过。验证冲突、再次重启、常用、撤销、锁定和备份恢复。原报告与本轮报告摘要逐一相同 |
| 存储 | `node --test test/preview.test.mjs` 9 项通过，仅验证早期解析器。[13 项 KDBX 测试](preview/desktop/storage-24b0b9b2e77b4ef19786ff0c1e56defa.txt)与[官方 KeePass 单向读取](preview/desktop/interop-db2ad4ba129f4c2496fc2499610f4ca2.txt)通过。均不证明真实导入 |
| 发行包 | `pwsh -NoProfile -File .\package-preview.ps1 -VerifyOnly` 复核 12 个文件。Windows x64 ZIP 共 9,874,560 字节。SHA-256 为 `5990865c47d6ca1e3f3265868d710928ebdeb2841e617bb8d1bd987912362579`。实窗使用打包前的同一批文件。未在另一台干净系统安装 |
| 阻断 | [Chrome、Edge 的免文件移交](BROWSER-TRANSFER.md)、个人密码、独立安全审计、真实锁屏和全版本第三方填充均无通过证据。请勿用于真实凭据 |


## 微信、网易云音乐和爱奇艺

[实测表及日志](DESKTOP-CHECKS.md)记录了真实窗口与自动化方式。爱奇艺建议宽 491 像素，下方间距 10 像素，两个输入框相距 108 像素。第一次只填入账号。第二次获单独许可后，取消两栏间的主动移焦，经 UI Automation 调用一次可见建议。[选择前](preview/desktop/video-choice-37052.png)与[只读核对](preview/desktop/video-result-42704.png)显示固定无效账号和密码掩码，保持登录页，未提交。

第二次自动验收因写入后焦点变化退出 6，日志为 Returned / Unconfirmed。只读结果核对退出 0，截图已目视确认。没有读取密码明文。完成阶段的焦点判断已修正并通过离线回归。未进行第三次填写或真人鼠标验收。微信仍为账号选择状态，网易云音乐只读检查 UIA 6 个节点、MSAA 19 个节点，均无可用字段。两者均未验证填写。

- [原程序窗口](preview/desktop/window-c54791e9247c429eb2699e3e9725b127/checks.txt)在实际 175% DPI、非激活条件下调用侧栏按钮，覆盖[设置](preview/desktop/window-c54791e9247c429eb2699e3e9725b127/settings.png)、[导入](preview/desktop/window-c54791e9247c429eb2699e3e9725b127/sources-narrow.png)、后台拒绝、返回与锁定。测试专用组件创建并重新读取三站点演示库，未冒充前台建库操作。
- [204 条离线断言](preview/desktop/ui-c3b8fa74cac94e81a8c39f8fb9b6b3d4/checks.txt)通过，包括全部阶段的焦点变化、过期、取消、重复尝试、遮蔽、按钮及多主题布局。100%、150%、200% 为离屏 WPF 缩放，未改显示器设置。
- [KDBX 组件的 13 个顶层测试](preview/desktop/storage-08b2b7681cda4f589c3533482f797ef7.txt)及[官方 KeePass 2.62 单向读取](preview/desktop/interop-0eed427f001447f1987d32deb19da361.txt)通过。详见[独立复核命令和限制](BACKEND.md)。
- 本机 Chrome 和 Edge 的系统安装记录可识别。两者的直接密码移交、真实账号测试和后台同步均未完成。未用 CSV 模拟直导。

## Windows QQ 实窗

[实机记录与截图](QQ.md) 显示，Windows QQ 9.9.36.53722 已通过聚焦提示、原布局保持、失焦收起和独立入口。一次获授权的测试中，通过 WPF 按钮的无障碍操作选中建议，假号输入成功。密码框在当时与 88 秒后都没有可见掩码。QQ 保持在登录页，未提交。**单击双栏填充未通过**。真人鼠标点击未测。已恢复默认只读检查，不再键入。

## 独立应用验收

[跨进程验收](PARTNER.md) 把授权策略、布局、真实后台拒绝和前台点击分开记录。[无界面检查](preview/partner/data.txt)通过 36 项策略断言和 3 次跨进程拒绝。[真实独立窗口](preview/partner/ui.txt) 未取得前台，一次后台请求被拒绝，正向单击填入尚未完成。该 Partner 试验与上面的爱奇艺固定测试不共用写入路径。

## 账号管理与存储结果

在原目录进行离线构建和验收，未操作任何浏览器配置、系统验证弹窗或真实凭据。再次运行测试会更新同名阶段记录。

| 项目 | 范围和观察 |
| --- | --- |
| 构建 | Release 0 警告、0 错误。Go 工具链摘要、锁定模块和修改文件的 gofmt 检查通过 |
| 三进程数据 | 49 项通过。创建、错误与过期请求拒绝、6 条备份、冲突选择后 9 条、跨进程读取、编辑保留星标、删除后重新添加不继承、恢复 6 条、再次打开核对版本。核对 60 个合成变体的同站遮蔽名。见 [创建](preview/compact-login/sessions/data-create.txt)、[重开](preview/compact-login/sessions/data-open.txt) 与 [恢复](preview/compact-login/sessions/data-verify.txt) |
| 备份 | [两个 Go 包通过](preview/compact-login/sessions/storage-checks.txt)。新增 10 个故障和恢复场景，覆盖主库或备份损坏、异口令、过期版本、账号集合不符、主库缺失、Windows 文件占用和重试、预览后备份被替换。另验证整库星标与未知标签拒绝。测试临时目录无残留 KDBX。Go 和数据记录无固定样本账号、口令标记 |
| 离屏视觉 | [宽窗](preview/compact-login/sessions/layout-stars.png)、[窄窗](preview/compact-login/sessions/layout-narrow.png)、[恢复比较](preview/compact-login/sessions/layout-restore.png)、[窄窗比较](preview/compact-login/sessions/layout-restore-narrow.png) 来自已核验快照。修复窄窗截断和深色搜索底色。逐行检查 392、420 DIP 下可显示带后缀的遮蔽名。另有[登录布局 18 项](preview/compact-login/detached/layout.txt)，覆盖两种宽度、三主题和三种虚拟 DPI |
| 前台基础流程 | 本轮扩充测试前曾一次完整通过三次实窗启动，建库、取消、最小化锁定、重启预览、合并 6 到 9 条、本站三条建议和再次解锁。保留[空库](preview/compact-login/sessions/empty.png)、[合成来源](preview/compact-login/sessions/sources.png)、[冲突](preview/compact-login/sessions/edge-review.png) 等 WPF 客户区渲染。仅合成内置清单，不调用浏览器或 CSV |
| 前台扩展流程 | 最新尝试在第一步遇到 [foreground=False](preview/compact-login/sessions/create.txt)。已取消测试中的主动激活，等待 10 秒仍不能确认前台即停止。未执行阶段分别标为 [未运行](preview/compact-login/sessions/open.txt) 和 [未运行](preview/compact-login/sessions/verify.txt)。新版聚焦搜索样式、星标按钮、详情到本站演示、单击填入、到期点击和恢复确认未获得最终实窗通过证据 |
| 系统验证 | 只读可用性为 Available。模拟覆盖验证结果及 60 秒有效期。未使用真人 PIN 或生物识别，也未对 Windows 实际锁屏、讲述人或多显示器做验收 |

运行目录为仓库根目录。前四条无需用户让出前台，最后一条仅在空闲本地桌面运行。两种三进程验收都使用独立项目内合成库，拒绝启动 Windows 验证提示。

```powershell
dotnet build Entryleaf.csproj -c Release --no-restore -p:UseSharedCompilation=false
pwsh -NoProfile -File .\test\kdbx\check.ps1
pwsh -NoProfile -File .\check-lifecycle.ps1 -DataOnly
dotnet .\bin\Release\Kdbx\net10.0-windows\Entryleaf.dll --render-preview
pwsh -NoProfile -File .\check-lifecycle.ps1
```

真实凭据开放和发布仍受阻。浏览器直导、后台同步、通用跨应用填充、生产密钥管理、独立审计、双向 KDBX 互操作、独立系统账户、断电和磁盘满仍待验证。

## 早期启动、样本导入、系统验证与自动锁定

### 已通过

- 在原 Windows 工作目录启动 `Entryleaf.cmd`，通过 UI Automation 核对新进程的示例目录、建库或解锁按钮、Windows Hello 复选框和主题选择器均可见且可用。随后正常关闭该实例。没有提交系统验证。
- Release 离线构建 0 警告、0 错误。微软 SDK 引用包 10.0.22000.57 位于项目 obj 缓存，SHA-512、微软签名证书指纹和 NuGet 签名核查通过。Windows SDK 许可须在发版前复核。原版入口与 KDBX 帮助程序路径未变。
- 设备只读可用性检查返回 Available。测试传入枚举结果，验证只接受 Verified，拒绝取消、未配置、忙、策略限制、重试耗尽、会话变更和失去前台。这些用例没有触发系统验证，也没有验证真实 PIN 或生物识别。
- 三次独立启动共 30 条非交互断言。首次保存和重载偏好、拒绝非法取值、样本分批、保留或替换一个密码冲突、6 条备份、9 条重启回读、还原 6 条、关闭启动检查、模拟闲置满一分钟清空会话。证据见 [创建](preview/compact-login/sessions/data-create.txt)、[重开](preview/compact-login/sessions/data-open.txt) 及 [恢复](preview/compact-login/sessions/data-verify.txt)。
- Node 9/9，合成演示 2 条可用、1 条缺账号。CSV 自测、合成样本校验、Go KDBX 测试以及单条、带引号、批量和管理离线回归通过。独立视觉树 18 组布局通过。
- 以 168 DPI 非激活 WPF 客户区渲染 [建库](preview/compact-login/sessions/display-gate.png)、[来源](preview/compact-login/sessions/display-sources.png)、[窄窗](preview/compact-login/sessions/display-narrow.png)、[偏好](preview/compact-login/sessions/display-preferences.png)。渲染时保持锁定、无账户、无命中测试，直接装载来源面板用于外观检查。

### 未通过或未执行

- 早期三进程测试遇到过前台句柄不属于当前窗口的阻断。基础流程复验及扩展测试结果见本页首节。
- 本人完成系统验证、取消实际系统弹窗、操作系统主题切换、物理多屏 DPI 切换、实际锁屏和读屏均未验收。Windows Hello 是可选的演示门禁，不能保护公开演示密钥。真实凭据、浏览器直连或后台导入、通用外部填充均未实现。未发布、签名或推送。

```powershell
pwsh -NoProfile -File .\verify-windows-sdk.ps1
dotnet restore Entryleaf.csproj --source .\obj\windows-sdk --packages .\obj\local-packages
dotnet build Entryleaf.csproj -c Release --no-restore -p:UseSharedCompilation=false
$dll = '.\bin\Release\Kdbx\net10.0-windows\Entryleaf.dll'
dotnet $dll --render-onboarding
dotnet $dll --test-import
dotnet $dll --render-preview
pwsh -NoProfile -File .\test\kdbx\check.ps1
pwsh -NoProfile -File .\check-lifecycle.ps1 -DataOnly
pwsh -NoProfile -File .\check-vault.ps1 -DataOnly
pwsh -NoProfile -File .\check-vault.ps1 -Quoted -DataOnly
pwsh -NoProfile -File .\check-vault.ps1 -Batch -DataOnly
pwsh -NoProfile -File .\check-vault.ps1 -Management -DataOnly
pwsh -NoProfile -File .\check-lifecycle.ps1
```

## 历史记录 · 紧凑账号目录与独立登录建议

本轮仅用原项目的合成样本和各自隔离的演示库。双击入口 `Entryleaf.cmd` 已从项目根目录启动，并通过 UI Automation 在此次新开的实例中进入「浏览 128 个示例账号」，核对搜索框与列表可见后正常关闭。没有操作既有窗口。画面为实际 WPF 窗口的客户区渲染，不含桌面或其他应用。用户对视觉效果的确认另行记录。

| 检查 | 结果与证据 |
| --- | --- |
| 离线 Release 构建、导入和基础样本 | 0 错误，0 警告。Node 9/9，演示 2 条可用、1 条缺账号。导入自测通过。Chrome、Edge 合成文件各 6 条，覆盖 3 个站点 |
| [账号目录](preview/compact/window.txt) | 46 条通过记录。128 个展示账号、32 个域名、同站 18 个，含搜索、星标、最近使用、键盘、空态、窄窗、锁定清理。设置页隐藏下层列表并在返回时恢复。浅色、深色和跟随系统选择均通过 |
| [登录建议](preview/compact-login/checks.txt) | 71 条通过记录。前台焦点、角色和可访问名称、一次触发、键盘选取、空匹配、丢失焦点、目标失效、同名假窗、切换目标、锁定通知处理、选择器取消和无效 CSV。未调用真实锁屏 |
| [布局](preview/compact-login/detached/layout.txt) | 实窗 168 DPI。另在隔离 WPF 视觉树下使用 96、144、192 DPI，分别覆盖宽窄两种尺寸和浅、深、高对比三种外观，共 18 组通过。首次发现建议行跟随了桌面 DPI，已在设置测试 DPI 前创建滚动模板并记录行与字段实际 DPI |
| [建库与重启](preview/compact-vault) | 三次独立启动，建库、Chrome 单条确认、锁定、错误口令拒绝、解锁、备份、Edge 追加、重启填入、取消恢复、恢复后重启 |
| [三站点批量](preview/compact-batch) | 先导入 6 条，再新增 3 条。2 条完全重复，1 条冲突默认保留。重启后逐站点核对遮蔽名、单次填入和跨站旧建议失效。恢复再重启回到 6 条 |
| [新版管理入口](preview/compact-management) | 新增预览取消不写入，经导入页选择合成文件。先修改一个演示密码，制造两条独立冲突，各保留、替换一条。合并 9 条，创建备份，编辑并删除后重启 8 条，恢复 9 条。再次重启后核对恢复和最终选择 |

浅色实窗的账号框、密码框和登录按钮顶部在浮层出现前后分别保持在 154.29、249.71 和 344 DIP。浮层与账号框左右对齐，垂直间距约 5.14 DIP。命中测试确认重合区域的输入交给建议层。表单位置保持不变。测试在主题重套模板和首次创建滚动区时须等待布局完成，然后检查焦点、目标、可见性和写入结果。此处没有增加运行时等待或绕过失焦保护。

### 复现本轮结果

在项目根目录的空闲本地桌面逐条执行，实窗测试不能并发。输出包含多个步骤记录，同一步有时会有多条断言。

```powershell
node --test
node src/demo.mjs
node browser-fixtures.mjs --batch --check
dotnet build Entryleaf.csproj -c Release --no-restore -p:UseSharedCompilation=false
$dll = '.\bin\Release\Kdbx\net10.0-windows\Entryleaf.dll'
dotnet $dll --test-import
dotnet $dll --render-preview
dotnet $dll --check-directory
dotnet $dll --check-ui garden.synthetic.csv
pwsh -NoProfile -File .\check-vault.ps1 -DataOnly
pwsh -NoProfile -File .\check-vault.ps1 -Management -DataOnly
pwsh -NoProfile -File .\check-vault.ps1
pwsh -NoProfile -File .\check-vault.ps1 -Batch
pwsh -NoProfile -File .\check-vault.ps1 -Management
```

未更改系统主题、缩放、锁屏或登录状态。需人工验证系统主题实际变化、跨不同 DPI 屏幕拖动、读屏器口播和真实会话锁定。当前浮层在自有窗口内绘制，仅支持三种内置演示站点。Windows Hello、浏览器直接导入、启动自动导入和真实凭据均未开放。真实安全性与发行仍受 [后端评审](BACKEND.md) 和 [威胁模型](SECURITY.md) 约束。

## 历史记录 · 上一版桌面账号目录

在原目录运行 `Entryleaf.cmd`，选择「浏览 128 个示例账号」。输入 `garden` 后可查看 18 个同站身份。仅使用本机内存示例，未接触个人数据。主稿见[同站列表](preview/fluent/same-site.png)与[窄窗](preview/fluent/narrow.png)。[主题选型与其余视图](FLUENT.md)。

```powershell
dotnet build Entryleaf.csproj -c Release --no-restore -p:UseSharedCompilation=false
$dll = '.\bin\Release\Kdbx\net10.0-windows\Entryleaf.dll'
dotnet $dll --render-directory
```

- 本次构建 0 警告、0 错误。新版在非激活 WPF 窗口中渲染了 5 份客户区图像。当前显示环境为 168 DPI，宽窗 1086 × 698 DIP，窄窗 406 × 667 DIP。全部账号 128 条，同站 18 条，截图中分别可见 14 行和 12 行同站账号。已目视核对列、选中行、常用星标与详情。
- [前台检查未通过](preview/fluent/window.txt)。`dotnet $dll --check-directory` 在交互之前发现 `ready=True foreground=False active=True`，停止运行，未再抢占前台。最新版入口、键盘、点击、缩放切换与登录建议联动仍待人在前台验证。截图不验证读屏、系统锁屏或其他 DPI 下的实际使用。
- 前一轮三栏版通过启动器进入预览并检索 128 条目录，当时 Garden 只有 4 个身份。该版的检查和下列合成流程结果不能代表当前版交互已通过。所有界面仍待本人确认。

### 布局调整前的合成流程记录

- `node --test` 9 项通过，`node src/demo.mjs`、`node browser-fixtures.mjs --batch --check` 完成。
- `dotnet $dll --check-ui garden.synthetic.csv` 的[旧版窗口记录](preview/fluent-login/checks.txt)共 59 条 PASS。包含单击建议、失焦与目标失效、系统选择器取消、无效文件与锁定拒绝。
- `pwsh -NoProfile -File .\check-vault.ps1 -Management -DataOnly` 39 条 PASS。同一命令去掉 `-DataOnly` 后的[导入管理](preview/fluent-management/create.txt)、[重启恢复](preview/fluent-management/reopen.txt)、[再次核对](preview/fluent-management/verify.txt)共 54 条 PASS。使用两份各 6 行的合成 CSV，逐条处理冲突，搜索、改名及删除后重开为 8 条，恢复备份回到 9 条。未进行浏览器实导。

## 更早的验收记录

Windows 原 Git 目录，.NET SDK 10.0.302。命令见 [README](README.md)。详细窗口结果见 [checks.txt](preview/checks.txt)。

## 逐条冲突与账号管理

复用下节两份合成 CSV，`node browser-fixtures.mjs --batch --check` 逐字节通过。原样导入这对文件有一条密码冲突。为了让两个选择同时出现在预览里，先在测试库中改一条 Atlas 记录。文件保持原样。未访问个人浏览器数据或日常演示库。

### 实窗验收

`pwsh -NoProfile -File .\check-vault.ps1 -Management` 退出 0。三个独立进程记录 54 项通过。自动化在自有窗口调用控件和系统文件选择器。六张 PNG 均来自实际显示的 WPF 客户区，按本机 175% 渲染为 1401 × 993，已逐张查看。登录框和密码框均为空，未捕获其他应用。

1. [建库与管理，31 项](preview/management/create.txt)。先导入 Chrome 六条，搜 Atlas 后将同名项切换为备用测试密码。再选 Edge，[预览](preview/management/conflicts.png)显示新增 3、完全重复 1、冲突 2。两条均能独立改选。取消后核对库版本未变，重新选择文件时两条都默认保留。Garden 选用新的，Atlas 保留原有的，确认并备份 9 条。
2. [搜索](preview/management/search.png)核对域名大小写、无结果、同名三站及旧行失效。[编辑](preview/management/edit.png)取消未改库，保存后只改变 Studio 一条的用户名和密码，能按新名称找到。[删除](preview/management/delete.png)先取消再确认，主库剩 8 条，[同名结果](preview/management/after-delete.png)从 3 变 2。锁定丢弃未保存的编辑和搜索词。
3. [重启，16 项](preview/management/reopen.txt)。解锁后核对 8 条及[深色搜索结果](preview/management/reopened.png)。在三个演示站点分别调用建议，核对填入的用户名和密码符合选择。已删账号没有建议。恢复备份后回到 9 条，原名称和删除项均恢复。重导 Edge 时无新增，只更新 Atlas 的一条冲突。再次导入全部相同，无待写入内容。
4. [再次重启，7 项](preview/management/verify.txt)。Atlas 建议填入更新后的值，三站同名项可搜索，清空筛选显示 9 条，锁定关闭管理。检查本轮六份文本记录，未检出检查范围内的合成账号、密码和完整网址标记。应用输出与编译时固定的组件摘要相符。

### 存储及回归

- `pwsh -NoProfile -File .\check-vault.ps1 -Management -DataOnly` 从 Edge 开始，三个进程共 [30](preview/management/data-create.txt) + [5](preview/management/data-reopen.txt) + [4](preview/management/data-verify.txt) 项通过。核对 60 个样本编号，验证重名、跨站修改、过期提交、批量删除和无关记录被移除时均拒绝。另测改名后重导原账号、单项删除、恢复和第二次重启。
- Release 构建 0 警告、0 错误。`pwsh -NoProfile -File .\test\kdbx\check.ps1` 的 [9 项顶层测试](preview/kdbx-checks.txt) 通过，含错误口令、篡改、备份恢复、双向导入、账号版本及变更限制。另通过 `--test-import`、`--render-preview` 的 12 项基线布局、三组原有 `-DataOnly`、`-Batch` 实窗 56 项及 [--check-ui](preview/last-attempt.txt) 的失焦、目标替换、选择器和无效文件等回归。`npm.cmd test` 9/9，`npm.cmd run demo` 返回 2 条，1 条缺用户名。
- 本轮记录覆盖软件自动化及固定样本，不包含真实浏览器导出、实际读屏、系统锁屏或其他桌面缩放下管理页的人工验收。真实凭据入口继续关闭。

## 多站点批量导入（默认保留原密码）

测试仅使用 `node browser-fixtures.mjs --batch` 生成的文件，经 `--batch --check` 逐字节核对。Chrome 的 `samples/batch/chrome.batch.csv` 为 459 字节、5 列，Edge 的 `samples/batch/edge.batch.csv` 为 453 字节、4 列。各 6 条，分布在 3 个本地演示站点。没有连接浏览器或处理个人导出文件。与浏览器实际导出格式的兼容性仍待独立验证。

### 实际 Windows 窗口

`pwsh -NoProfile -File .\check-vault.ps1 -Batch` 退出 0。三个独立进程共 56 项记录通过，含 5 张截图和对应的 5 次窗口内容高度检查。使用 UI Automation 调用本应用按钮和自有系统文件选择器。截图按本机 175% 缩放渲染已显示窗口的可见 WPF 内容，1401 × 993 像素，未捕获系统标题栏和桌面。下列 5 张输出均已目视核对。

- [建库与导入，19 项](preview/batch/create.txt) · [Chrome 预览](preview/batch/chrome-preview.png)显示新增 6。取消不改主库，确认后备份这 6 条。[Edge 预览](preview/batch/edge-conflicts.png)显示新增 3、完全重复 2、密码冲突 1。取消不改库版本。按默认选择确认，合计 9 条。两份重新选择均无新增，未选择更新时不改写库。锁定清空数据，错误口令拒绝，原口令重新解锁。
- [重开与站点匹配，28 项](preview/batch/reopen.txt) · 重启后 [Garden](preview/batch/garden.png)、[Atlas](preview/batch/atlas.png)、[Studio 深色](preview/batch/studio-dark.png) 各有 3 条建议。逐个比对本站遮蔽名称和位置。三个站点使用相同用户名但不同测试密码，分别单击验证实际填入的用户名和密码，未提交。Garden 保留 Chrome 的版本。切站清空两个字段，旧建议调用被拒绝。仅匹配 Garden 的前缀在 Atlas 无结果。取消恢复保留 9 条，确认恢复回到 6 条。
- [再次重启，9 项](preview/batch/verify.txt) · 核对恢复后的 6 条记录及每站 2 条建议，最后锁定。实窗测试使用独立的 flow 目录，未创建日常演示库。核查主库与备份均为 9317 字节，KDBX 4.1，恢复后密文一致。在这两个文件及批量验收的 6 份文本日志中没有找到检查的合成账号或口令标记。

### 反向导入与回归

`pwsh -NoProfile -File .\check-vault.ps1 -Batch -DataOnly` 从 Edge 开始，用离屏 WPF 控件和实际本地组件完成 [11](preview/batch/data-create.txt) + [6](preview/batch/data-reopen.txt) + [3](preview/batch/data-verify.txt) 项检查。Chrome 后导时同样新增 3、重复 2、密码冲突 1，这次保留 Edge 的版本。错误来源撤销预览，两版不可同时写入，重导幂等，恢复为原先 6 条。

Release 构建 0 警告、0 错误。`--test-import`、`--render-preview` 的 12 项基线布局和基线、带引号、批量三组 `-DataOnly` 均通过。`npm.cmd test` 9/9，`npm.cmd run demo` 返回 2 条，1 条缺用户名。[`pwsh -NoProfile -File .\test\kdbx\check.ps1`](preview/kdbx-checks.txt) 本轮共 9 项顶层测试通过，含两种导入顺序、互斥版本、异站同名、篡改拒绝和备份恢复。未开放任意凭据输入、跨应用填充或真实用户库支持。

[原实窗回归](preview/last-attempt.txt) `--check-ui garden.synthetic.csv` 再次退出 0，覆盖失焦、替换目标、同名假窗、选择器中的取消与无效文件、可访问名称和键盘路由。

## 带引号的合成 CSV 实窗回归（历史记录）

按用户选择，本轮在原目录生成两份新的 CSV，无需登录、打开或导出任何浏览器资料。预留的 browser-exports 目录未参与测试。测试口令和账号仍限公开假数据。浏览器官方实导兼容性仍待单独验证。

| 文件 | 生成器核验的形式 | 实际结果 |
| --- | --- | --- |
| `samples\quoted\chrome.demo.csv` | 123 字节，UTF-8，5 列全引号，CRLF，空备注 | [预览](preview/vault-quoted/preview.png)新增 1。取消保持空库，再选并确认后可单击填入。重复预览未写库 |
| `samples\quoted\edge.demo.csv` | 99 字节，UTF-8 BOM，4 列部分引号，LF，结尾无换行 | [预览](preview/vault-quoted/edge-preview.png)新增 1，确认前仍是 1 条，确认后 2 条。重复预览未写库 |

- `node browser-fixtures.mjs --quoted` 生成新文件，前后运行 `node browser-fixtures.mjs --quoted --check` 比对预设字节。基线样本保持原样。Release 构建 0 警告、0 错误，`--test-import` 通过，`npm.cmd test` 9/9，`npm.cmd run demo` 返回 2 条，其中 1 条缺账号。
- `pwsh -NoProfile -File .\check-vault.ps1 -Quoted` 实际 Windows 窗口自动化共 29 项断言通过。[进程一](preview/vault-quoted/create.txt) 17 项，含系统选择器、锁定清理、错误口令拒绝与正确解锁、备份和两次去重。修复空库误提示，新增断言核对待确认和取消后的提示。[进程二](preview/vault-quoted/reopen.txt) 7 项，含重启后[两张建议](preview/vault-quoted/reopened.png)、填入 Edge、取消恢复和确认恢复。[进程三](preview/vault-quoted/verify.txt) 5 项，含再次重启后只剩原来的 Chrome 账号。使用真实窗口内的 UI Automation，未模拟系统键鼠。
- `pwsh -NoProfile -File .\check-vault.ps1 -Quoted -DataOnly` 另有 [13](preview/vault-quoted/data-create.txt) + [4](preview/vault-quoted/data-reopen.txt) + [3](preview/vault-quoted/data-verify.txt) 项离屏检查通过，覆盖来源错配、版本冲突拒绝和恢复内容比对。基线的 `-DataOnly` 另行通过。
- 本轮实窗使用独立的 flow 目录，未创建常规演示库。恢复后的主库与备份各 3653 字节，KDBX 4.1 文件头正确，密文字节一致。6 份验收文本和两份库文件均未检出所查的假账号或密码标记。这只涉及指定输出。

## 新版 WPF 与本地 KDBX 演示库（基线）

本轮使用项目生成的两份合成 CSV。Chrome 五列和 Edge 四列代表测试样例。未在浏览器执行导出，未访问浏览器资料。执行顺序、入口和重跑命令见 [README](README.md)。项目的可见启动器已切到 `bin\Release\Kdbx\net10.0-windows\Entryleaf.exe`，与旧版输出分开，不关闭已运行的旧窗口。

| 检查 | 结果和证据 |
| --- | --- |
| 离线 Release | 0 警告，0 错误。程序、配置、依赖文件和配套组件均存在。组件摘要与编译使用的值相同 |
| [实窗进程一](preview/vault/create.txt) | 空库创建成功。系统文件选择器选中 Chrome 样本，取消预览后库仍为空。再次选择并确认，点击建议可填入。锁定后字段、建议及会话清空。错误测试口令 B 被拒绝，A 成功。备份 1 条，重复预览无写入，选择并确认 Edge 后有 2 条 |
| [实窗进程二](preview/vault/reopen.txt) | 退出重启后默认锁定，解锁读出两条。[聚焦账号框](preview/vault/reopened.png)显示两张遮蔽卡片，通过 UI Automation Invoke 单次填入 Edge 样本。取消恢复仍为 2 条，确认恢复后字段清空，仅剩 Chrome |
| [实窗进程三](preview/vault/verify.txt) | 再次退出、启动、解锁，核验恢复的 Chrome 条目和单张建议，再锁定成功 |
| 离屏三进程 | `check-vault.ps1 -DataOnly` 通过。[建库及导入](preview/vault/data-create.txt)还验证来源错配会清除预览、主库未改、拒绝陈旧版本。[重开恢复](preview/vault/data-reopen.txt)和[再启动](preview/vault/data-verify.txt)核对条目。离屏流程没有系统文件选择器和前台交互 |
| [Go 组件及独立测试](preview/kdbx-checks.txt) | 5/5。错误口令、损坏、截断、追加、超限、未知库、冲突、锁占用和硬链接被拒绝。坏备份未改变工作库，无主库时可从验证过的备份恢复。测试临时目录无残留 KDBX。WPF 测试另有独立的 flow 目录 |
| 本地文件核对 | 检查最近一次完整实窗测试的主库与备份。两份均为 3653 字节，头部版本为 4.1，恢复后内容逐字节相同。两份二进制及 preview 下 10 份文本日志未检出检查的账号和口令标记。未做全系统取证。常规启动的 demo-data 目录未创建 |
| [窗口回归](preview/last-attempt.txt) | `--check-ui garden.synthetic.csv` 最后退出 0。前台为本机 168 DPI。取消选择、失焦、有效行后跟无效行、切换目标、同名假窗、锁定通知处理、UI Automation 和本地键盘路由均通过。多次启动时 Windows 未分配前台，测试返回 3，均按跳过处理。未绕过前台门槛 |
| 导入和布局 | `--test-import` 退出 0，包含来源错配、非法字段、重复、混合行、编码和大小限制。[`--render-preview`](preview/layout.txt) 的临时示例 12 种离屏布局通过。新增[建库](preview/vault/create.png)、[预览](preview/vault/preview.png)、[窄窗](preview/vault/layout-narrow.png)和[恢复](preview/vault/layout-restore.png)也已目视检查 |
| Node | `npm.cmd test` 通过 9/9。`npm.cmd run demo` 仍返回 2 条，其中 1 条缺账号 |

实窗检查通过 Windows 已显示的 WPF 控件、UI Automation 和系统对话框执行。预览来自 WPF 自身的内容渲染，未截取桌面或其他应用。读屏实听、物理输入和实际系统缩放仍待单独验收。Go 单元测试中的故障用例没有全部在实窗重复。

### 单独保留的浏览器实导验收

按用户选择暂缓。仅允许使用独立、未同步、只含规定假账号的测试环境，由用户亲自通过官方界面导出。系统若要求身份验证，由用户自行完成。对照原始表头、编码、引号、行尾及空备注，核验当前样本门槛。浏览器无法生成匹配样本时记录差异并拒绝导入。禁止使用个人导出文件、访问配置数据库或绕过认证。此项通过前不得宣称 Chrome、Edge 实际导出兼容。

## 接入前的验证记录

- [KDBX 测试](preview/kdbx-checks.txt)使用 test/kdbx/check.ps1 离线执行，go mod verify 和 go test 均通过。锁定拒绝读取和备份，错误主口令撤销已有会话，底层解码器分别拒绝错误主口令、改动一位的合成副本和截断副本。两份损坏备份均未产生恢复文件。验证拒绝覆盖原文件后删除本轮生成的临时原库，仅从备份恢复到新文件，重新创建会话后比对字段并再次锁定。项目测试临时目录残留 KDBX 数量为 0。只验证同一实现，尚无独立审计或跨产品兼容结论。
- 界面按 [Anthropic frontend-design](https://github.com/anthropics/skills/blob/main/skills/frontend-design/SKILL.md) 的设计与复查流程改版。默认双栏，低于 688 DIP 时管理区上移。实际 WPF 窗口缩至 392 DIP 再恢复，主题菜单展开和收起、系统文件选择器与条件式导入确认栏均通过。中间几次运行未取得系统前台，未展示建议。保留前台判断，最后一次 Windows 确认为前台后完整交互检查退出 0。完整通过记录见 [checks.txt](preview/checks.txt)，最近一次尝试见 [last-attempt.txt](preview/last-attempt.txt)。
- [离屏测量记录](preview/layout.txt)覆盖 800 DIP 宽的三套主题和 376 DIP 宽的浅色模式，每种在 96/144/192 DPI 下核对字段和卡片的实际 DPI、宽度与相对位置，共 12 项通过。新版宽窗和窄窗的三列控件各自等宽，分别为 444 和 332 DIP。已目视检查四份 96 DPI 预览及真实窗口内容渲染。系统仍为 175%。
- Release 构建 0 警告、0 错误。--test-import 和 --render-preview 返回 0。npm.cmd test 仍为 9/9。聚合演示共 2 条，其中 1 条缺用户名。检查本次 KDBX 和窗口验收日志无预设合成凭据标记。

## 基线与功能检查

| 项目 | 观察 |
| --- | --- |
| 原 Node 基线与回归 | npm.cmd test 两次均通过 9/9。npm.cmd run demo 两次均返回 2 条、1 条缺账号 |
| Release | 离线源构建，0 警告、0 错误 |
| --test-import | 退出 0。覆盖缺表头、重复列、分号和制表符、UTF-8/BOM、坏字节、换行引号、NUL、字段/行/文件上限、冲突与已有列表不变 |
| --check-ui garden.synthetic.csv | 退出 0。本机前台 WPF，168 DPI 即 175%。真实控件焦点、可访问名称、单次 UI Automation Invoke 填入内置和导入账号，无匹配、切焦点、禁用字段、替换适配器、同进程同名假窗、手动锁定、锁定拒绝追加 |
| 导入 | 系统文件选择器由演示进程内 UI Automation 操作。选择、取消、同进程另一测试窗取得焦点后取消、有效行后跟公式形无效账号四项通过。失活时卡片收起，旧卡片调用无效，无效文件保留原列表且不能确认。窗口按钮取消、确认、重复导入、错误扩展名清除待确认项通过。检查 checks.txt 未检出合成账号、口令和来源标记 |
| 锁屏处理 | 直接调用会话通知处理函数，验证清空及拒绝旧按钮 |
| 主题 | 三主题各输出 96/144/192 DPI 的 RenderTargetBitmap，文件名 render-主题序号-DPI.png。1 浅、2 深、3 高对比。三张 96 DPI 预览已目视检查。窗口布局断言核对卡片宽度和相对位置，运行桌面为 175% |
| 图标 | Pillow 12.3 与 WPF IconBitmapDecoder 读取 16、24、32、48、256 像素。深浅底目视检查通过 |

## 改版前历史记录

- 运行 README 中的 dotnet build、--test-import、--check-ui garden.synthetic.csv。构建零警告、零错误，两次测试命令均退出 0。系统选择器按所有者、进程、窗口类和标题限定，控件按编号和角色定位。初次仅按编号误匹配，已修正并复测。无效文件由 node invalid-fixture.mjs 单独生成，仅限程序测试，不用表格软件打开。
- UI Automation 对等对象断言按钮角色、可调用模式、遮蔽名称、帮助文本、密码属性。WPF 本地路由事件验证方向键循环、Esc 收起、再次打开和 Enter 填入，焦点保留在账号框。未向系统发送键盘输入。
- LayoutChecks.cs 在隔离布局树中先加载模板、设置根 DPI，再递归请求重新测量。376 DIP 宽度下，账号框、建议卡和密码框分别在 96/144/192 DPI 等宽，实测宽度依次为 294、293.33、294 DIP。三档卡片及字段 DPI 断言通过。已目视检查 preview/narrow-*.png，重载按钮换行，无文字截断。单显示器实际桌面仍为 175%。
- 复看 art/review.png 的 16/24 像素深浅背景，门框和叶片轮廓仍可辨认，本轮未改图标。未验证系统任务栏缩放。
- [后端选型](BACKEND.md)对照 KeePass 和 KeePassXC，未安装或连接后端。

## 未完成或阻断

- 实际鼠标点击、实体键盘和读屏实听、系统高对比模式、实际 100%/150%/200% 桌面及跨屏移动未验收。离屏输出不能证明原生缩放通过。逐档在独立测试桌面打开窗口，核对建议不截断、上下键与焦点框可见、讲述人读出应用与遮蔽账号。
- 未实际锁屏或切换 Windows 用户，未执行独立进程替换、提权/UAC、远程会话负测。应在独立测试会话锁屏再解锁，验证列表和字段已清空，原卡片不可调用。不得在个人工作会话强制锁屏。
- 持久化仅在固定演示样本范围内通过。跨账户隔离、双向独立客户端互操作、断电恢复和真实环境篡改拒绝未验证。失败测试只验证应用状态，未做全系统磁盘取证。真实导出兼容性、独立审计及上述安全验收仍阻断真实凭据使用和发布。
