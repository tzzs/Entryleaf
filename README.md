# Entryleaf

**本地优先的 Windows 桌面密码库与账号管理器（.NET 10 WPF）**

[![CI](https://github.com/tzzs/Entryleaf/actions/workflows/ci.yml/badge.svg)](https://github.com/tzzs/Entryleaf/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-0D6E59.svg)](LICENSE)
[![Platform: Windows x64](https://img.shields.io/badge/Platform-Windows%20x64-141F1C.svg)](#快速开始)
[![.NET 10 WPF](https://img.shields.io/badge/.NET-10%20WPF-3DD1AE.svg)](#快速开始)

[Releases 下载安装包](https://github.com/tzzs/Entryleaf/releases) · [Chrome / Edge 迁移说明](BROWSER-TRANSFER.md) · [安全与威胁模型](SECURITY.md) · [本地验收记录](ACCEPTANCE.md) · [许可说明](NOTICE.md)

> **开发状态提示**：个人密码库与 Chrome/Edge 迁移功能已在当前主干源码实现并通过自动化测试，但**尚无个人库备份恢复功能，也未经过第三方独立安全审计**。请先用测试账号体验，勿将其作为真实密码的唯一存储。已发布的 `v0.1.0-preview.1` 压缩包仅包含合成数据演示。

---

## 核心特性

- **全新原生桌面 UI（浅色 / 深色 / 高对比 / 窄屏自适应）**
  - 基于 `.NET 10` WPF 打造的自定义控件体系（自定义滚动条、下拉框、复选框、右键菜单、圆角分组卡片、悬浮建议层），零第三方 UI NuGet 依赖。
  - 暖石纸白 + 深松石青（浅色）与黑曜石板 + 柔青玉（深色）双主题，并完整支持 Windows 高对比度模式、全键盘操作（`Ctrl+F` / 方向键 / `Enter` / `Esc`）与窄窗响应式切换。
- **Chrome / Edge 合规引导迁移**
  - **三步可视化向导**：一键复制一次性随机接收路径并尝试拉起 Chrome / Edge 密码设置页；浏览器导出保存后自动接管、**读取完毕立即删除临时明文 CSV**，后台接收时仅温和闪烁任务栏提醒，绝不抢占前台。
  - **双轨零迷路接管**：支持直接将已导出的 `.csv` **拖拽进窗口**解析；导入后提供显式「删除明文 CSV」按钮与 Chrome ↔ Edge 连续迁移引导。
  - **逐条/批量冲突决策**：按站点来源 + 区分大小写用户名去重，同批歧义项整组跳过，密码冲突默认保留原记录，支持单条勾选或「全部使用导入值 / 全部保留原记录」批量切换。
- **纵深防窃取安全设计**（详见 [ProcessHardening.cs](ProcessHardening.cs) 与 [PersonalVault.cs](PersonalVault.cs)）
  - **磁盘加密**：个人库（`%LOCALAPPDATA%\Entryleaf\personal.vault`）采用 **12–256 位独立主密码 + 32 字节随机盐 + 600,000 次 PBKDF2-SHA256** 与当前 Windows 账户 DPAPI 组合保护，原子写入并解密回读校验。
  - **内存按需解密**：解锁后内存中仅保留站点与脱敏名；用户名、密码与备注使用每会话随机 32 字节密钥的 **AES-256-GCM** 密封存放，仅在点击单条「显示 15 秒」时按需解密该条，锁定或超时立刻擦除密钥与缓冲区。
  - **进程与系统级加固**：启动即禁用 WER 堆崩溃转储、启用映像加载与扩展点进程缓解策略、收紧当前进程内核对象 DACL（阻断同用户非提权进程 `OpenProcess(PROCESS_VM_READ)` 与注入）、收紧数据与临时目录 NTFS ACL。
  - **防截屏与防 UIA 抓取**：交互会话与个人库窗口启用 `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)`；明文显示使用 `ProtectedTextBlock` 屏蔽 Windows UI Automation 树读取；剪贴板复制路径时排除剪贴板历史、云同步与监听程序。
- **内置合成目录、KDBX 4.1 演示库与登录建议演示**
  - 无需建库即可浏览 128 条无密码示例账号（32 个域名、同站多身份、常用星标与最近使用）。
  - 隔离的 KDBX 4.1 演示库（Go 子进程 [test/kdbx](test/kdbx/cmd/demovault/main.go) + SHA-256 启动校验）支持增删改、冲突处理、差异对比备份与恢复。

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
- Node.js 22+（仅用于运行样本生成器与早期解析器单测）

### 直接安装（推荐）

前往 [GitHub Releases](https://github.com/tzzs/Entryleaf/releases) 下载对应版本的 Windows x64 自包含安装包或便携包（无需额外安装 .NET 10 运行时）：

- `Entryleaf-<version>-win-x64-setup.exe`：Windows 安装程序（Inno Setup，默认安装到受保护的 `Program Files\Entryleaf`，安装完成后自动以非管理员标准用户身份启动）
- `Entryleaf-<version>-win-x64-portable.zip`：绿色免安装便携压缩包
- `SHA256SUMS.txt`：发布产物 SHA-256 校验摘要

> 本项目使用 **Release Please** 自动管理版本与 `CHANGELOG.md`：按 Conventional Commits（`feat:` / `fix:`）推送到 `main` 后会自动维护 Release PR，合并该 PR 即自动打标并构建上传上述 Windows 安装包与便携包；也支持直接推送 `v*` 标签或手动运行 `Release` 工作流触发发版。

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
2. 选择 **Google Chrome** 或 **Microsoft Edge** → 点击**「导入密码…」** → **「复制路径并打开 Chrome / Edge」**。
3. 在浏览器密码管理设置中点击导出并通过系统身份验证，在「另存为」文件名栏按 `Ctrl+V` 粘贴接收路径并保存（或直接把已导出的 CSV 拖入 Entryleaf 窗口）。
4. 切回 Entryleaf 核对新增与冲突项，确认后加密写入个人库；可按站点/用户名搜索并点击「显示 15 秒」查看单条凭据。

---

## 验证与测试

```powershell
$dll = '.\bin\Release\Kdbx\net10.0-windows\Entryleaf.dll'

# 浏览器导入与安全加固全套验证（个人库加密、内存按需解密、DACL/WER/ACL/防截屏/防 UIA、拖拽与清理等 61 项断言）
dotnet $dll --test-import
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

> 若在空闲桌面进行前台实窗交互验收，可运行 `dotnet $dll --check-directory`、`dotnet $dll --check-ui garden.synthetic.csv`、`pwsh -NoProfile -File .\check-lifecycle.ps1` 与 `pwsh -NoProfile -File .\check-vault.ps1 -Management`。详细验收记录见 [ACCEPTANCE.md](ACCEPTANCE.md)。

---

## 项目结构

| 文件 / 目录 | 说明 |
| --- | --- |
| [Shell.xaml](Shell.xaml) / [Shell.xaml.cs](Shell.xaml.cs) / [DirectoryStyles.xaml](DirectoryStyles.xaml) | 主窗口架构、主题令牌系统与全套自定义 WPF 控件样式 |
| [PersonalVault.cs](PersonalVault.cs) / [PersonalPage.cs](PersonalPage.cs) / [PersonalImportPage.cs](PersonalImportPage.cs) | 个人密码库（PBKDF2 + DPAPI 持久化、AES-GCM 内存按需解密）与三步导入向导 |
| [BrowserTransfer.cs](BrowserTransfer.cs) / [BrowserImport.cs](BrowserImport.cs) / [WindowsBrowserSources.cs](WindowsBrowserSources.cs) | 一次性路径接管、CSV 严格解析与冲突合并、Chrome/Edge 安装检测 |
| [ProcessHardening.cs](ProcessHardening.cs) / [WindowsSession.cs](WindowsSession.cs) / [WindowsVerification.cs](WindowsVerification.cs) | 进程 DACL/缓解策略/WER 禁转储、防截屏、防 UIA、`FlashWindowEx` 与 Windows Hello 验证 |
| [AccountDirectory.cs](AccountDirectory.cs) / [AccountManagement.cs](AccountManagement.cs) / [ToolScreens.cs](ToolScreens.cs) / [BackupReview.cs](BackupReview.cs) | 账号目录、详情/编辑、分组设置页与备份差异对比 |
| [FloatingSuggestions.cs](FloatingSuggestions.cs) / [DemoSites.cs](DemoSites.cs) / [DemoStorage.cs](DemoStorage.cs) | 应用内登录演示、悬浮建议卡片与 KDBX 演示子进程桥接 |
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
