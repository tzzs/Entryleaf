# 个人构建与独立评审

**当前候选版只使用合成数据。** 自己检查源码并在自己的机器上构建，可以不购买代码签名证书。下载别人打好的二进制文件，需要额外确认发布者和文件来源。[Windows 代码签名](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/authenticode)用于核验发布者身份及签署后的文件完整性，不参与密码库加密。有效签名无法证明程序没有缺陷。

## 如何找审核人

找一位没有参与本次实现、熟悉 Windows 桌面安全和 .NET 存储的工程师。可请可信的同行复核，也可以委托做过密码管理器或 Windows 客户端评审的安全团队。先约定范围、保密沟通渠道和修复后复验方式。无须提供真实账号、库文件、导出文件、备份、密钥、口令、令牌或电脑远程控制权限。

可以把下列文字连同公开 PR 链接和完整提交 ID 发给对方。

> 请独立评阅这个 Windows 本地密码管理器的候选提交。在隔离机器上只用合成数据，检查个人库、恢复、明文清理、锁定和安装更新边界。请从干净源码复现构建，记录提交 ID、文件数、SHA-256、已测和未测范围以及是否仍有阻断问题。敏感细节请先私下报告，修复后按新提交复测。

[有读取权限的 GitHub 用户](https://docs.github.com/en/pull-requests/collaborating-with-pull-requests/reviewing-changes-in-pull-requests/about-pull-request-reviews)可直接在公开 PR 的 **Files changed → Review changes** 提交意见。不必为阅读代码授予写权限。公开评审只记录可公开的结论。私下记录具体问题，约定修复和披露时间。代码评审、受保护分支所需的批准和发布环境的部署审批是三项独立操作。

## 独立复现

1. 在干净 Windows x64 测试机上使用普通账户，准备 Git、PowerShell 7.4 以上、.NET SDK 10.0.405、Node.js 22 或 24。需要联网校验 Microsoft 包、Go 模块和安全公告。先从可信渠道取得要审核的完整提交 ID。不要把 PR 临时合并提交当作分支头。
2. 在 PowerShell 7 的空工作目录执行第一段。先检查差异、构建目标和下载脚本，再运行后面的命令。不要在保存日常密码的账户中运行尚未信任的代码。

```powershell
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$commit = (Read-Host '输入要复核的 40 位提交 ID').Trim().ToLowerInvariant()
if ($commit -cnotmatch '\A[0-9a-f]{40}\z') { throw '提交 ID 格式错误' }
if (Test-Path -LiteralPath .\entryleaf-review) { throw '请改用空工作目录' }
git clone --no-checkout --config core.autocrlf=false https://github.com/tzzs/Entryleaf.git entryleaf-review
Set-Location -LiteralPath .\entryleaf-review
git checkout --detach $commit
if ((git rev-parse HEAD) -cne $commit) { throw '检出提交不一致' }
$baseline = (Read-Host '输入上次已独立审阅的 40 位提交 ID，首次评审请留空').Trim().ToLowerInvariant()
if ($baseline) {
    if ($baseline -cnotmatch '\A[0-9a-f]{40}\z' -or $baseline -ceq $commit -or
        (git rev-parse --verify "$baseline^{commit}") -cne $baseline) { throw '评审基线无效或与候选相同' }
    git diff --stat $baseline $commit --
    git diff --no-ext-diff --no-textconv $baseline $commit --
} else {
    git ls-files
}
```

首次评审请逐项检查列出的源码、构建输入和工作流。增量评审以独立确认过的版本为起点，记录两个完整提交 ID。分支可能已合并或移动，仅比较当前主分支可能得到空结果。遇到空差异请核实版本和文件树，不能据此认定已完成评审。

3. 在同一窗口复现。脚本拒绝已有构建缓存和本地改动。它只在空副本中准备依赖，执行存储中断、合成恢复、导入、依赖检查和打包校验。不签名、不部署、不修改发布审批。

```powershell
pwsh -NoProfile -File .\.github\release\reproduce.ps1 -Commit $commit
Get-Content -LiteralPath .\dist\local-build.json
```

4. 将本机生成的提交、版本、文件数和摘要交给另一方独立比对。可在另一个新副本给复现命令加上 `-ExpectedSha256` 和预先取得的摘要。比较已有应用目录时，使用以下只读命令。摘要应来自可信复现结果，别把下载包自己附带的值当作独立证明。

```powershell
$expected = (Read-Host '输入独立复现的 64 位未签名目录 SHA-256').Trim()
.\.github\release\check-publish.ps1 -Directory .\bin\publish\win-x64 -ExpectedSha256 $expected
```

目录摘要覆盖文件名、相对路径和内容。相对路径用 `/` 分隔，按序号排序，每行是大写 SHA-256、两个空格和相对路径。用 LF 连接，不加末尾换行，再计算 UTF-8 字节的 SHA-256。签名会改变文件，已签名的正式发行版另按[下载后复核](README.md#下载后复核)处理。

## 审核记录

| 记录项 | 需要核实的结果 |
| --- | --- |
| 身份和范围 | 审核人、日期、独立性说明、完整提交 ID、版本、系统和工具版本、未测部分 |
| 本机构建 | `dist/local-build.json` 与另一套环境比对，`dist/Entryleaf.cdx.json` 中的提交、组件和授权已复核 |
| 个人库 | Windows 账户隔离、文件权限、主密码验证、改密、原子保存、锁定和退出后的访问状态 |
| 备份 | 用独立口令导出加密备份，在另一台机器或另一账户恢复到空目录，重启后逐字段核对。错误口令、无效文件及已有目标均应安全失败 |
| 明文 | 仅测试账号。核对 Chrome 和 Edge 官方导出、手选原件、临时目录、取消、异常中断、剪贴板及可读诊断记录。记录扫描范围和读取失败 |
| 系统恢复 | 真实锁屏、磁盘满、断电重启、安装中断、修复、升级与回退。保留原库、备份和无关文件 |
| 结论 | 逐项写明通过、失败或未测，列出阻断项、修复提交及复测证据。明确区分个人源码构建与对外发行 |

个人自用前，仍建议完成独立复核，并在自己的目标设备用合成数据演练备份与恢复。保留原密码管理器和一份能在其他设备恢复的离线加密备份，备份口令另行保管。换电脑、重装系统或失去原 Windows 账户时，不要依赖直接复制本地库。仅靠两个自动化作业成功不能证明已有独立人工评审。
