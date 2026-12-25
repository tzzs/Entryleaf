# Entryleaf 桌面应用验收

2026-12-23 UTC，Windows 原测试机。本文的 `preview/` 证据只保存在原机。所有步骤在 `E:\workspaces\local-vault-bridge` 完成。公开演示库只接受固定样本，桌面测试不调用库内账号。不输入真实凭据，不登录，不切换已有账号。

## 从主程序体验

1. 双击 `Entryleaf.cmd`，创建或解锁本地演示库，进入账号目录。只浏览 128 个示例时不能开启外部填写。普通用户运行，不要提权。
2. 在受测版本的爱奇艺打开「密码登录」。先自行确认两栏均为空，包括密码框。Entryleaf 不读取密码框内容。若登录页或客户端不同，应停止测试。
3. 进入 Entryleaf「设置 → 桌面应用」，保持「聚焦账号框时显示建议」开启。点「空表单测试」。30 秒内切回爱奇艺原窗口，聚焦空账号框。建议独立悬浮，点击一次即可发送两栏填写请求。只使用无效地址和临时测试串。切勿按回车、登录或保存，核对后清空两栏。
4. 浮层最多显示 7 秒。关闭、失焦、锁定、窗口或控件失效时停止后续操作。若已填写部分字段，程序不会擅自清空，也不会自动重试。独立的 `Entryleaf-DesktopCheck.cmd` 仅在 45 秒内预览，不能填写。

普通程序不提供全局监听，不会在后台扫描或自动启用。支持面限定在 [DesktopTarget.cs](test/desktop/DesktopTarget.cs) 所列安装路径、摘要、进程和表单结构。版本改变时先重新核对身份和功能。窗口标题、应用名和控件文字不能证明嵌入页面来源。

## 爱奇艺 14.9.5.10283

WebView2 159.0.4402.78。客户端和渲染程序在本次环境的签名检查均为 Valid。表单 3 个编辑框中，排除搜索框，只匹配「请输入手机号/邮箱」和同表单唯一受保护框。两者均公开可写的 ValuePattern。

| 步骤 | 证据 | 结果 |
| --- | --- | --- |
| 前台焦点与撤销 | [焦点日志](preview/desktop/check-13268.txt) · [真实提示层](preview/desktop/notice-13268.png) · [预览入口](preview/desktop/check-32528.txt) | 聚焦账号出现，移到密码框收起。贴合账号框左右边缘，宽 491 物理像素，间距 10 像素。两框顶部相距 108 像素，原布局不移动。初次邮箱截断已修正。 |
| 前台保护 | [拒绝](preview/desktop/check-52760.txt) · [预检](preview/desktop/check-52236.txt) | 原进程匹配但不在前台时拒绝，无字段写入。 |
| 首次授权 | [选择前](preview/desktop/video-choice-53768.png) · [选择后](preview/desktop/video-result-55628.png) · [运行](preview/desktop/check-53768.txt) · [只读核对](preview/desktop/check-55628.txt) | 切换字段期间前台校验中断。仅见无效测试账号，密码框仍显示占位符，双栏未通过。没有提交。 |
| 第二次单独授权 | [预检](preview/desktop/check-10304.txt) · [选择前](preview/desktop/video-choice-37052.png) · [选择后](preview/desktop/video-result-42704.png) · [运行](preview/desktop/check-37052.txt) · [只读核对](preview/desktop/check-42704.txt) | 清除精确匹配的上一次测试账号，重新确认空账号。新版不主动切换到密码框。一次 UIA Invoke 后两次赋值均已返回。截图显示无效账号及密码圆点，仍是同一密码页，未提交。 |

第二次运行的退出码为 6。写入后焦点到了密码框，旧的完成判断给出 Unconfirmed。随后独立的只读核对退出 0，复查同一实例、控件、固定测试号、保护属性与几何，局部图显示双栏有值。确认的是可见状态，未读取或校验密码明文。没有验证账号认证、真人物理鼠标、辅助读屏或长期运行。两次授权各用一次，保留一次性标记。不要重放独立取证程序。

最终源码仅在所有请求均已返回、后续已不可写的阶段接受同一受保护字段获焦。其他阶段要求原账号框独占焦点。[离线回归](preview/desktop/ui-c3b8fa74cac94e81a8c39f8fb9b6b3d4/checks.txt)已验此变化。没有再次向第三方窗口写入。外部实测使用共享的 [VideoSuggestionSession](test/desktop/VideoSuggestionSession.cs) 和可见 [TrialNotice](test/qq/QqNotice.cs) 按钮。取证构建额外限制到这次进程实例和字段编号。主程序从设置到实际选中的完整人工路径尚未验收。

## 其他客户端

- [三窗基线](preview/desktop/check-16136.txt)中的微信 4.2.0.53 显示「进入微信」「切换账号」和「仅传输文件」。未发现编辑框，未进入、切换或退出账号，不保存账号选择页图片。
- [网易云音乐 3.1.41.205564](preview/desktop/check-51396.txt) 在当前 OrpheusBrowserHost 主窗口提供 6 个 UIA 节点，包含 4 个面板、2 个文档。限定范围检查 MSAA 共 19 个节点。两种检查均未发现可用编辑框或受保护字段。登录状态未知，不猜测位置，不推断其他页面。没有操作账号。
- 用户打开空白密码登录后，[第一次只读检查](preview/desktop/check-44664.txt)与[内层渲染窗口复查](preview/desktop/check-23708.txt)结果一致。主窗 UIA 有 6 个节点，主窗 MSAA 有 19 个节点，唯一可见且同进程的内层窗口 MSAA 仅有 1 个节点。均无可编辑、受保护字段。仅核对了标准接口暴露的控件，不能由此判断屏幕上是否有绘制出来的表单。未改变焦点、输入或截图。
- [QQ 9.9.36.53722](QQ.md) 沿用早先的独立记录。账号曾填入，密码框未见掩码，双栏未通过，本轮没有重测。

## 浏览器导入

**2026-12-24 开发构建**　在[窄窗导入页](preview/desktop/window-4d4de474e75c4b4cb5b038d424ac0818/sources-narrow.png)中，Chrome 与 Edge 各有「导入密码…」按钮。非前台请求被拒绝。独立浏览器配置已核对两个密码管理器的导出入口。另以合成 CSV 完成[接收和入库测试](preview/compact-login/browser-236656f8a12b4d8fbb0d89137944fcf5/checks.txt)，未执行真实导出或系统认证。详见[使用与限制](BROWSER-TRANSFER.md)。

### 已发布预览版的历史结果

[当前发布包的窄窗](preview/desktop/window-93be274e861144c586c9f209ee09b98a/sources-narrow.png)在浏览器状态和内置样本之间说明 Windows 验证的用途。两个浏览器状态都不能操作。辅助技术可获取相同提示。厂商资料、未来移交流程与分浏览器验收条件见[浏览器迁移设计](BROWSER-TRANSFER.md)。

导入页的系统级卸载记录识别到 Google Chrome 159.0.8154.113、Microsoft Edge 159.0.4402.78。只读固定安装项的发行商与版本，不扫描个人配置。[Chrome 电脑端文档](https://support.google.com/chrome/answer/13068232?co=GENIE.Platform%3DDesktop&hl=en)和 [Edge 桌面文档](https://support.microsoft.com/en-us/edge/export-passwords-in-microsoft-edge)描述用户启动的导出。[Bitwarden 官方说明](https://bitwarden.com/help/import-from-chrome/)记录了它自己的桌面辅助进程。本轮未确认 Windows 上两款浏览器向 Entryleaf 授权批量移交保存密码的第三方接口。Windows Hello 的本机身份验证不会提供这种授权。GPL 授权也不改变浏览器的数据访问权限。

没有接通密码直导、自动同步或个人账户测试。未用 CSV 代替本轮浏览器直导验收，未打开个人配置、密钥或浏览器数据库。导入页合成样本、启动预览与本机安装记录分开显示。

## 验收入口与复核

[主程序验收](preview/desktop/window-c54791e9247c429eb2699e3e9725b127/checks.txt)在非激活的独立 WPF 窗口使用新建测试库。175% 实际 DPI 下通过侧栏打开[设置](preview/desktop/window-c54791e9247c429eb2699e3e9725b127/settings.png)，后台触发测试被拒绝。返回原列表后通过侧栏打开[导入](preview/desktop/window-c54791e9247c429eb2699e3e9725b127/sources.png)并检查[窄窗](preview/desktop/window-c54791e9247c429eb2699e3e9725b127/sources-narrow.png)。锁定后工具关闭且加密版本不变。图片是自有窗口客户区渲染，不包含桌面。未测试物理切屏或锁屏。

[204 条离线断言](preview/desktop/ui-c3b8fa74cac94e81a8c39f8fb9b6b3d4/checks.txt)包括顺序与重复选择、部分写入、失焦、过期、浏览器元数据、功能入口和按钮区域。浅深及高对比三种模板在 96、144、192 DPI 离屏布局，未改系统。可查看[浅色](preview/desktop/ui-c3b8fa74cac94e81a8c39f8fb9b6b3d4/notice-1-96.png)、[深色](preview/desktop/ui-c3b8fa74cac94e81a8c39f8fb9b6b3d4/notice-2-144.png)、[高对比](preview/desktop/ui-c3b8fa74cac94e81a8c39f8fb9b6b3d4/notice-3-192.png)。

在原目录的 PowerShell 7 和已有离线依赖下运行以下检查。独立检查工具的 `--music-roles` 只统计已打开的受测网易云音乐窗口，不启动第三方进程。

```powershell
dotnet build Entryleaf.csproj --no-restore -c Release -p:UseSharedCompilation=false
dotnet .\bin\Release\Kdbx\net10.0-windows\Entryleaf.dll --check-desktop-workflow
$app = '.\bin\Release\Kdbx\net10.0-windows\Entryleaf.exe'
$window = Start-Process -FilePath $app -ArgumentList '--check-desktop-window' -WindowStyle Hidden -Wait -PassThru
$window.ExitCode
dotnet build test\desktop\Entryleaf.DesktopCheck.csproj -c Release -p:UseSharedCompilation=false
$probe = '.\bin\DesktopCheck\Entryleaf.DesktopCheck.exe'
$music = Start-Process -FilePath $probe -ArgumentList '--music-roles' -WindowStyle Hidden -Wait -PassThru
Get-Content -LiteralPath ("preview\desktop\check-" + $music.Id + ".txt")
```

只读报告模式还支持 `--report`。原 `--focus-check` 会在指定爱奇艺空白测试页上移动字段焦点，只导出提示层。未获得新的明确许可时不在他人的桌面执行。
