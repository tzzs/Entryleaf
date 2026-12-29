# Entryleaf

**本地优先的 Windows 桌面密码库与账号管理器（.NET 10 WPF）**

[![CI](https://github.com/tzzs/Entryleaf/actions/workflows/ci.yml/badge.svg)](https://github.com/tzzs/Entryleaf/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-0D6E59.svg)](LICENSE)
[![Platform: Windows x64](https://img.shields.io/badge/Platform-Windows%20x64-141F1C.svg)](#快速开始)
[![.NET 10 WPF](https://img.shields.io/badge/.NET-10%20WPF-3DD1AE.svg)](#快速开始)

[Releases 下载安装包](https://github.com/tzzs/Entryleaf/releases) · [Chrome / Edge 迁移说明](BROWSER-TRANSFER.md) · [安全与威胁模型](SECURITY.md) · [本地验收记录](ACCEPTANCE.md) · [许可说明](NOTICE.md)

> **当前仅供合成数据测试，请勿存放真实凭据。** 个人库已在[离线 Windows 11 虚拟机](ACCEPTANCE.md)验证跨账户恢复、系统锁屏、磁盘满、意外重启和安装中断。仍需[独立安全评审与复现构建](.github/release/REVIEW.md)。个人从源码构建无需购买签名证书。公开发行另须通过[签名和下载验收](.github/release/README.md)。已发布的 `v0.1.0-preview.1` 压缩包仅包含合成数据演示。

---

## 核心特性

- **全新原生桌面 UI（浅色 / 深色 / 高对比 / 窄屏自适应）**
  - 基于 `.NET 10` WPF 打造的自定义控件体系（自定义滚动条、下拉框、复选框、右键菜单、圆角分组卡片、悬浮建议层），零第三方 UI NuGet 依赖。
  - 暖石纸白 + 深松石青（浅色）与黑曜石板 + 柔青玉（深色）双主题，并完整支持 Windows 高对比度模式、全键盘操作（`Ctrl+F` / 方向键 / `Enter` / `Esc`）与窄窗响应式切换。
- **Chrome / Edge 合规引导迁移**
  - **自动接收** 在交出一次性路径前启用 Windows EFS 加密，读取后尝试删除 CSV。首次使用可能创建个人 EFS 证书。系统不支持或策略禁用 EFS 时，自动接收不可用。异常中断后会按受保护的接收记录重试清理。
  - **手动导入** 可选择或拖入已导出的 `.csv`。确认导入后，可主动覆盖并删除仍与本次读取相符的原文件。旧数据块仍可能保留明文，见[虚拟盘实测](ACCEPTANCE.md)。
  - **逐条/批量冲突决策**：按站点来源 + 区分大小写用户名去重，同批歧义项整组跳过，密码冲突默认保留原记录，支持单条勾选或「全部使用导入值 / 全部保留原记录」批量切换。
- **纵深防窃取安全设计**（详见 [ProcessHardening.cs](src/Windows/ProcessHardening.cs) 与 [PersonalVault.cs](src/Personal/PersonalVault.cs)）
  - **磁盘加密**：个人库（`%LOCALAPPDATA%\Entryleaf\personal.vault`）采用 **12–256 位独立主密码 + 32 字节随机盐 + 600,000 次 PBKDF2-SHA256** 与当前 Windows 账户 DPAPI 组合保护，原子写入并解密回读校验。
  - **内存按需解密** 每条记录和待确认预览均用会话密钥与 AES-256-GCM 加密。单条查看会在 15 秒后收起。会话密钥和显示用字符数组在使用期间锁页，释放前清零。搜索、导入、写入校验和恢复期间仍需临时解密，不能保证所有明文都不会进入分页文件。
  - **系统防护** 启动时尝试限制进程访问、堆转储和映像加载。个人库和接收目录使用 NTFS 权限控制。程序请求 Windows 限制截屏、在 UI Automation 中隐藏明文，并请求剪贴板历史与云同步排除接收路径。这些措施仍受系统和其他软件行为影响。
- **内置合成目录、KDBX 4.1 演示库与登录建议演示**
  - 无需建库即可浏览 128 条无密码示例账号（32 个域名、同站多身份、常用星标与最近使用）。
  - 隔离的 KDBX 4.1 演示库（Go 子进程 [test/kdbx](test/kdbx/cmd/demovault/main.go) + SHA-256 启动校验）支持增删改、冲突处理、差异对比备份与恢复。
  - 新建演示库和偏好设置保存在当前用户的 `%LOCALAPPDATA%\Entryleaf-Demo`。程序位于本人的 Windows 用户目录且旁边已有 `demo-data` 时继续使用旧目录。其他位置的旧演示数据会保留在原处，不自动导入。个人库路径不变。

---

## 安全边界说明

Entryleaf 严格遵守透明的安全边界（详见 [SECURITY.md](SECURITY.md) 与 [BROWSER-TRANSFER.md](BROWSER-TRANSFER.md)）：

- **不直接读取浏览器私有数据库**：不访问 Chrome / Edge 的 `Login Data`、`Local State` 或用户配置目录，不绕过 App-Bound Encryption，不后台扫描下载目录，不向第三方登录框自动提交。
- **严格隔离**：个人密码库与演示 KDBX、内置登录建议、偏好设置及第三方桌面窗口实验完全隔离。
- **默认锁定**：每次启动默认锁定，支持闲置自动锁定（1 / 5 / 15 / 30 分钟）、可选最小化锁定以及 Windows 系统会话变更自动锁定。

---

## 快速开始

### 环境要求

- Windows 10 / 11（x64）
- [.NET 10 SDK](https://dotnet.microsoft.com/)（含 WindowsDesktop 共享框架）
- PowerShell 7（`pwsh`）
- Node.js 22+（用于样本生成、解析器测试和加密备份互操作验证）

### 核对候选版本

审核新版本时请先按[个人构建与独立评审](.github/release/REVIEW.md)在干净副本中复现。`reproduce.ps1` 会校验依赖，并用合成数据验证保存、恢复、导入和发布目录。审核记录应标注完整提交 ID 和未签名目录摘要。

### 安装已签名的发行版

正式签名版发布后，请从 [GitHub Releases](https://github.com/tzzs/Entryleaf/releases) 下载同一版本的五份文件，执行[下载后复核](.github/release/README.md#下载后复核)再使用。Windows x64 自包含版无需另装 .NET 10 运行时。

- `Entryleaf-<version>-win-x64-setup.exe`：Windows 安装程序（Inno Setup，默认安装到受保护的 `Program Files\Entryleaf`，安装完成后自动以非管理员标准用户身份启动）
- `Entryleaf-<version>-win-x64-portable.zip`：绿色免安装便携压缩包
- `SHA256SUMS.txt`：发布产物 SHA-256 校验摘要
- `Entryleaf.cdx.json` 包含来源提交、依赖及文件清单
- `Entryleaf.cat` 是覆盖上述四个文件的签名目录

> Release Please 管理版本和源码标签。Windows 安装包与便携包须另行通过[受保护的发布流程](.github/release/README.md)。请核验发布者、时间戳及签名目录 `Entryleaf.cat`，并检查软件物料清单 `Entryleaf.cdx.json`。旧预览版可能没有这些文件。

### 从源码构建与运行

```powershell
# 1. 首次在新环境拉取并校验本地 Windows SDK 与 Go 工具链缓存
pwsh -NoProfile -File .\verify-windows-sdk.ps1 -Prepare
pwsh -NoProfile -File .\test\kdbx\check.ps1 -Prepare

# 2. 还原并构建 Release 版本（输出至 bin\Release\Kdbx\net10.0-windows\）
dotnet restore Entryleaf.csproj --source .\obj\windows-sdk --packages .\obj\local-packages
dotnet build Entryleaf.csproj -c Release --no-restore -p:UseSharedCompilation=false

# 3. 启动桌面应用（请以普通非管理员用户运行）
.\Entryleaf.cmd
```

### 从 Chrome / Edge 导入体验步骤

1. 启动 `Entryleaf.cmd`，点击主卡片**「打开个人密码库」**，首次设置 12–256 位独立主密码。
2. 在 **Google Chrome** 或 **Microsoft Edge** 旁点「导入密码…」。已打开密码管理器时点「只复制接收路径」。也可以点「复制路径并打开」尝试启动浏览器。如果只出现新标签页，按[迁移说明](BROWSER-TRANSFER.md)打开设置地址，再点「重新复制路径」。
3. 在浏览器中确认导出并按提示完成系统身份验证。在「另存为」的**文件名**栏粘贴完整接收路径，直接保存到本次加密目录。不要先保存到其他目录再移动。
4. 切回 Entryleaf 核对新增、冲突、跳过项和清理提示，再确认导入。若另选或拖入 CSV，原文件会保留。核对记录后可点「覆盖并删除 CSV」。即使覆盖成功，旧数据块仍可能留有明文。取消导入、文件被更换或无法删除时请自行检查原件。

### 更改个人库主密码

在个人库首页选择「更改主密码…」，输入当前主密码并两次输入不同的新主密码。确认后程序会生成新盐，重新加密并回读核对，成功后锁定个人库。用新密码重新解锁并核对账号。

只会更改本机当前库。旧备份不会自动更新。其他已解锁的会话可能继续显示原记录，请一并关闭。如果怀疑网站密码已经泄露，还需到对应网站修改密码。

### 个人库备份与恢复演练

1. 解锁有记录的个人库，选择「创建加密备份…」。在本机固定磁盘选一个新文件，重新输入当前主密码，设置并确认与主密码不同的 16–256 字符备份口令。程序重新解密并逐条比对后才保存 `.elbackup`。
2. 将加密文件复制到离线介质，分开保管口令。备份是手动快照，导入新记录或替换密码后请重新创建。不要用演示库的 `backup.kdbx` 或单独复制 `personal.vault` 来迁移个人数据。
3. 在没有个人库的另一个 Windows 测试账户，将备份复制回本机固定磁盘。打开个人密码库，选择「从加密备份恢复…」，输入备份口令和新的独立主密码。恢复只创建新库。已有个人库时请换到空白测试账户，保留原库。
4. 逐条核对合成记录，关闭并重新解锁。若失去原 Windows 账户且没有可用的备份和备份口令，将无法通过应用恢复。应用不提供口令找回。

---

## 验证与测试

```powershell
$dll = '.\bin\Release\Kdbx\net10.0-windows\Entryleaf.dll'

# CI 和发布前均运行。个人库测试只在独立临时目录中使用合成数据，无需桌面窗口。
dotnet $dll --test-import
dotnet $dll --check-personal-vault
pwsh -NoProfile -File .\test\release\check-storage.ps1

# 完整离屏导入验收还需要可用的本地 Windows 桌面会话
dotnet $dll --check-browser-import

# 离屏布局、桌面工作流与界面渲染
dotnet $dll --check-desktop-workflow
dotnet $dll --check-desktop-window
dotnet $dll --render-preview
dotnet $dll --render-directory
dotnet $dll --render-onboarding

# KDBX 演示组件与多进程离屏生命周期/管理验证
pwsh -NoProfile -File .\test\kdbx\check.ps1
pwsh -NoProfile -File .\check-lifecycle.ps1 -DataOnly
pwsh -NoProfile -File .\check-vault.ps1 -Management -DataOnly

# Node 解析器回归
npm test
```

CI 和 Release 固定使用 .NET SDK 10.0.405，通过 `pwsh -NoProfile -File .\restore-publish.ps1` 联网还原并审计 Windows x64 自包含包。脚本按解析出的版本单独检查 SDK 和运行时包。出现安全公告或无法获取审计数据时停止打包。审计通过后用 `dotnet publish Entryleaf.csproj -c Release -r win-x64 --self-contained true --no-restore` 复用已审计的依赖。日常离线构建仍使用上面的本地 SDK 源。

> 若在空闲桌面进行前台实窗交互验收，可运行 `dotnet $dll --check-directory`、`dotnet $dll --check-ui garden.synthetic.csv`、`pwsh -NoProfile -File .\check-lifecycle.ps1` 与 `pwsh -NoProfile -File .\check-vault.ps1 -Management`。详细验收记录见 [ACCEPTANCE.md](ACCEPTANCE.md)。

---

## 项目结构

| 文件 / 目录 | 说明 |
| --- | --- |
| [Shell.xaml](Shell.xaml) / [Shell.xaml.cs](Shell.xaml.cs) / [DirectoryStyles.xaml](DirectoryStyles.xaml) | 主窗口架构、主题令牌系统与全套自定义 WPF 控件样式 |
| [src/Personal/](src/Personal/) | [个人库读写](src/Personal/PersonalVault.cs)、[字段编码](src/Personal/VaultFields.cs)、[浏览器导入](src/Personal/BrowserImport.cs)、[冲突确认](src/Personal/PersonalReviewPage.cs)和[账号查找](src/Personal/PersonalDirectory.cs) |
| [src/Csv.cs](src/Csv.cs) | 两种导入共用的文件读取、CSV 语法与容量限制。个人库和演示库分别校验表头、记录与冲突规则 |
| [src/Demo/](src/Demo/) | 合成账号目录、登录建议、[KDBX 子进程桥接](src/Demo/DemoStorage.cs)和备份预览 |
| [src/UI/](src/UI/) | 通用工具页、偏好设置、站点标记和桌面测试选项 |
| [src/Windows/](src/Windows/) | 进程加固、路径检查、系统会话和 Windows Hello 验证 |
| [test/checks/](test/checks/) | 与主程序一起编译的诊断命令和回归检查，入口见 [CheckRunner.cs](test/checks/CheckRunner.cs) |
| [src/preview.mjs](src/preview.mjs) | 只返回合成 CSV 统计信息的 Node 原型，使用 [Node 测试](test/preview.test.mjs)单独验证 |
| [test/kdbx/](test/kdbx/cmd/demovault/main.go) | KDBX 4.1 演示读写组件与 Go 单元测试 |

---

## 相关文档

- [BROWSER-TRANSFER.md](BROWSER-TRANSFER.md) — Chrome / Edge 迁移流程、字段规则与免文件移交路线
- [SECURITY.md](SECURITY.md) — 威胁模型与信任边界
- [BACKEND.md](BACKEND.md) — 存储后端选型与 KeePass 互操作核对
- [DESKTOP-CHECKS.md](DESKTOP-CHECKS.md) / [QQ.md](QQ.md) / [PARTNER.md](PARTNER.md) — 受限桌面客户端只读/试验记录
- [ACCEPTANCE.md](ACCEPTANCE.md) — 历次本地验收与回归记录
- [NOTICE.md](NOTICE.md) / [THIRD_PARTY_NOTICES.md](test/kdbx/THIRD_PARTY_NOTICES.md) — 许可与第三方组件声明

## 许可证

本项目采用 [MIT License](LICENSE) 开源。
