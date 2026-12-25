# Entryleaf 本地验收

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

运行目录为 `E:\workspaces\local-vault-bridge`。前四条无需用户让出前台，最后一条仅在空闲本地桌面运行。两种三进程验收都使用独立项目内合成库，拒绝启动 Windows 验证提示。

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
