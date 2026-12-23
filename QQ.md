# Entryleaf 在 Windows QQ 的实窗检查

**QQ 9.9.36.53722 上，单击后账号出现，密码填入未通过，没有提交。** 双击入口只运行短时只读检查。一次性试验只对本次已核验的空白窗口授权，未接入密码库。当前常规构建不包含测试时的自动键入或取证功能。

## 单次试验与截图

[单击前的真实建议](preview/qq/focused-6688.png) · [单击后](preview/qq/result-6688.png) · [88 秒后](preview/qq/result-4424.png)

| 步骤 | 结果 |
| --- | --- |
| 接口复核 | [只读记录](preview/qq/accessibility-6688.txt)显示账号为可写 Edit，密码区域为 Group，未提供 ValuePattern。另用 MSAA 核对，两个返回对象的范围都与字段不符，结果不确定，也不能据此写入 |
| 焦点保护 | 外部无障碍调用使 QQ 暂时失去前台，判定为不可填，未落入写入分支。无写入预检复现。随后用 Entryleaf 自有 WPF 按钮的 Invoke 提供程序测试，QQ 保持前台。未测试真人物理鼠标点击 |
| 一次授权操作 | [单次日志](preview/qq/trial-6688.txt)记录了对可见建议的一次选择。固定无效测试号 00000000 在 QQ 内得到等值确认。递交一批公开测试数字，Windows 接收了 16 个按下和释放事件。没有发送回车，没有点登录，没有选择协议、自动登录或记住密码 |
| 用户可见结果 | 点击后约一秒的截图及[延时检查](preview/qq/delayed-4424.txt)均显示相同测试号和密码区域光标，未见任何密码掩码。登录按钮仍禁用。没有回读密码，不把操作系统接收事件算作填入成功。无法区分控件拒收、输入焦点语义不符或其他原因 |
| 安全收尾 | 仅作了一次前台键入，未重试。保留已使用标记。原试验将取证完成记为返回 0，已将这种未确认状态改为非零返回值 10 并编译验证。没有再键入。已恢复只读版本并核对普通程序不含取证与键入类型 |

### 为什么选择这条路径

- [CyberFOX Windows Helper](https://support.cyberfox.com/115000423587-Apps/password-boss-windows-helper-app-install-deploy-via-rmm-and-fix-common-autofill-issues) 依赖 Windows 暴露的表单信息，官方说明自绘或非标准控件可能无法填入。选对应用无法保证字段可写。
- [1Password 8 Windows](https://support.1password.com/windows-auto-type/) 支持在当前活动窗口自动键入并独立设置自动提交。官方提醒焦点错误会导致误填。[KeePass](https://keepass.info/help/base/autotype.html) 明确说明 Auto-Type 模拟按键，默认动作包含提交步骤。本次不提交。
- 官网说明没有验证 QQ 兼容性。本次使用的是 Entryleaf 的限定实验，未安装或调用上述厂商程序。未使用剪贴板、后台键盘监听、提权、进程内修改或输入保护绕行。

## 在同一台电脑复现

1. 用标准权限打开 Windows QQ 9.9.36.53722。只在空白的「账密登录」页进行。已登录或有个人资料时请跳过，无需退出已登录的账号或修改设置。
2. 双击原目录的 `Entryleaf-QQ.cmd`。在 60 秒内回到 QQ 并点空账号框。浮层会显示 Entryleaf、遮蔽的固定测试号和密码框不可填的原因，不包含密码，也没有密码输入区域。点 ×、移开焦点或等约 7.5 秒即可收起。重新聚焦可再次查看。
3. 结果可在 `bin\QQ\status.txt` 查看，下一次启动会更新此文件。关闭提示不等于填充。默认入口没有给 QQ 写入任何字段的代码。检查退出时不关闭或退出 QQ。

## 第一轮只读实机证据

[账号框聚焦前](preview/qq/before-14440.png) · [账号框聚焦后](preview/qq/focused-14440.png) · [验收记录](preview/qq/run-14440.txt)

| 检查 | 实际结果 |
| --- | --- |
| 安装文件与版本 | Windows 上 `C:\Program Files\Tencent\QQNT\QQ.exe`。本次用 Get-AuthenticodeSignature 验证腾讯签名有效。运行时检查固定路径、版本与本次核验的 SHA-256 |
| 登录方式 | 在真实 QQ 扫码页通过控件「账密登录」进入。未勾选自动登录、记住密码或协议 |
| 账号控件 | Windows UI Automation 提供 Edit、ValuePattern，IsReadOnly 为 False。以空字符串相等条件判断空白，未取回字段内容 |
| 密码控件 | 点击前可见「输入QQ密码」提示。控件获得焦点并经 Invoke 激活后仍是可聚焦的 Group，未提供 ValuePattern。检查原始子树也未发现密码编辑框 |
| 焦点和布局 | 实窗焦点由 UI Automation 切换。QQ 保持前台。浮层与账号框左右边界一致，宽 448 物理像素，距账号框下边缘 9 像素。密码区域与账号框顶部间距前后均为 91 像素。切到密码区域后提示收起 |
| 用户入口 | 从 Entryleaf-QQ.cmd 启动，实测账号框聚焦、提示、失焦与 60 秒到期。常规检查构建无截图代码 |
| 单击填写及提交 | **未通过填写**。无法用已验证的接口给密码区域赋值，整组操作禁用。没有写入测试号或密码，没有点登录。填入后的不提交行为未能验收 |

两张图为同一登录窗的 532 × 544 像素原始局部截图，排除头像及桌面。屏幕缩放为该次实测尺寸，未变更系统设置。未验证其他 QQ 版本、不同缩放、真实锁屏、同名伪窗、窗口替换、用户实际点击填充或真实读屏。

## 构建和验证

在原工作目录用 PowerShell 执行。只需已安装的 .NET 10 SDK 和本地项目来源。常规检查不触发自动切焦点或截屏。

```powershell
dotnet build test\qq\Entryleaf.QQ.csproj -c Release -p:UseSharedCompilation=false -v:minimal
.\Entryleaf-QQ.cmd
```

仅在空白 QQ 测试窗口可用且用户同意切焦点时，才运行下面的自动验收。测试会切换两个焦点，不点击登录。`--verify` 返回 0 只表示显示和收起检查通过。

```powershell
$check = Start-Process -FilePath .\bin\QQ\Entryleaf.QQ.exe -ArgumentList '--verify' -PassThru -Wait -WindowStyle Hidden
Get-Content -LiteralPath .\bin\QQ\status.txt
$check.ExitCode
```

第一轮取证额外使用编译常量 `QQ_PROOF`，只在显式验收时根据已核验的空白表单位置、像素尺寸、前台与遮挡抽样截取指定区域。抽样检查不能保证排除瞬时遮挡。不要在有私人信息的环境中捕获。截图后已重建不含该代码的普通测试版本。主项目使用 `dotnet build Entryleaf.csproj -c Release --no-restore -p:UseSharedCompilation=false -v:minimal` 构建。

## 适用范围

参考 [Password Boss 的桌面应用说明](https://support.cyberfox.com/en_US/360031121652-Logging-in-to-Windows-apps-with-Password-Boss) 采用指定应用、独立浮层。此次只认可一份已核验的本地 QQ 安装文件。窗口与登录表单均需匹配，且要求非提权、同账户、本地活动会话。只有独立图形面板允许来自经核对的同程序渲染进程。只在短时会话内轮询该 QQ 窗口的控件结构，未安装全局钩子。提示是非激活窗口，会暂时覆盖密码区域，支持关闭。焦点与会话检查存在采样延迟，不提供写入授权。普通构建可运行 `--accessibility`，只记录已验证前台 QQ 空表单控件类型与状态，失焦就跳过。

不访问 QQ 用户目录、密码库、浏览器数据或剪贴板。没有键盘模拟、输入注入、密码回读或自动提交。控件结构、文件版本变化时停止识别。将来如有可信的密码写入能力，需重新验收授权、空字段判断、失焦、锁屏、目标替换、错误窗口、提交行为和单击全过程。
