# Entryleaf 0.1.0 Preview 1 · Windows x64

**仅供合成数据体验。这个未签名的预览版不能保护个人密码。** 两组演示口令公开。请勿输入真实密码或选择个人浏览器导出文件。Chrome 和 Edge 直接迁移、后台同步以及通用桌面自动填充均未开放。

## 运行

1. 使用 Windows 11 x64、普通用户和 [Microsoft .NET 10 桌面运行时 x64](https://dotnet.microsoft.com/download/dotnet/10.0)。压缩包不含 .NET 运行时。
2. 下载 `Entryleaf-0.1.0-preview.1-win-x64.zip` 及其 `.sha256`。用 PowerShell 的 `Get-FileHash -Algorithm SHA256 .\Entryleaf-0.1.0-preview.1-win-x64.zip` 与摘要文件比较。摘要用于传输完整性校验，不能代替签名。
3. 将整个压缩包解压到本地固定磁盘的独立可写文件夹，双击 `Entryleaf\Entryleaf.exe`。不要在压缩包内直接启动，不要提权，不要覆盖既有演示库。演示库、备份和外观偏好保存在程序旁的 `demo-data`。
4. 选择「浏览 128 个示例账号」，搜 `garden` 查看同站账号。也可返回入口，使用公开口令 A 创建演示库。进入「导入账号 → 内置合成数据 → 两组合成样本」，预览并逐项选择密码冲突，随后可搜索、编辑、收藏和删除固定样本。试用「备份与恢复」，锁定或退出后重新解锁查看结果。
5. 在内置登录演示聚焦账号框，选择一次悬浮建议，核对两栏并保持未提交。建议不改变表单布局。支持跟随系统、浅色、深色、高对比，方向键或鼠标均可选择。

## 能力范围

- 浏览器区域只显示系统级安装记录。Windows Hello 可用于本地演示库的身份验证。程序不接收 PIN，不从浏览器取密码。内置样本可以离线使用。
- 经专门授权的爱奇艺 14.9.5.10283 实窗试验中，点击前的可见建议通过 UI Automation 调用一次，事后核对见无效账号和密码掩码。原自动验收因末尾焦点变化报未确认，修正后仅完成离线回归。没有读取密码值或提交。普通程序的设置页仅提供限版本、限时、空表单专用的假数据测试。已有内容可能被覆盖，请勿用于实际登录。
- QQ 的密码框、微信、网易云音乐未通过双栏填写验收。没有启用跨应用通用输入。没有包含一次性取证工具、用户配置、截图、日志、库文件或第三方登录信息。
- 216 条 WPF 流程和布局断言、实际 175% 缩放的独立非激活窗口检查、9 项基础测试和 13 项 KDBX 测试通过。官方 KeePass 2.62 独立读回生成的主库、备份和恢复结果，拒绝错误口令、截断和篡改。互操作为单向验证。未经独立安全审计。

## 版本与源码

[完整项目及构建说明](https://github.com/tzzs/Entryleaf/tree/v0.1.0-preview.1) · [免文件迁移的条件](https://github.com/tzzs/Entryleaf/blob/v0.1.0-preview.1/BROWSER-TRANSFER.md) · [验收与限制](https://github.com/tzzs/Entryleaf/blob/v0.1.0-preview.1/ACCEPTANCE.md) · [威胁模型](https://github.com/tzzs/Entryleaf/blob/v0.1.0-preview.1/SECURITY.md)

项目采用 GPL-3.0-only。原 MIT 声明和第三方条款随包附上。仅向原账户交付私有测试版本。详细本地验收记录中的 `preview/` 证据保留在原电脑。
