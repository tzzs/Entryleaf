# Entryleaf 许可说明

Entryleaf 本版本整体采用 GNU General Public License version 3 only（GPL-3.0-only）。你可以按该许可证的条件使用、修改和再分发本程序。完整英文条款见同目录的 [LICENSE](LICENSE)，其中第 15 和第 16 条说明无担保及责任限制。

## 原有授权

Copyright (c) 2026 Local Vault Bridge contributors

本版本包含先前以 MIT 许可提供的代码。原版权、许可和免责条款完整保存在 [NOTICE-MIT.txt](NOTICE-MIT.txt)。先前已按 MIT 授予的权利继续有效。该声明仅适用于原有 MIT 材料。本版本整体未提供 MIT 双重许可。

## 第三方组件与再分发

各第三方组件保留各自的许可。KDBX 演示组件使用的 Go 与外部模块声明在源码目录 test/kdbx/THIRD_PARTY_NOTICES.md 中，构建时作为 THIRD_PARTY_NOTICES.md 随附。微软 Windows SDK 引用包 Microsoft.Windows.SDK.NET.Ref 10.0.22000.57 的条款见 [Windows SDK 许可](https://aka.ms/WinSDKLicenseURL)。本版本未包含 Bitwarden 导入组件。

Windows x64 预览包仅为调用 Windows Runtime 的本机身份验证功能附带该 NuGet 包中的原版 Microsoft.Windows.SDK.NET.dll 和 WinRT.Runtime.dll。微软的 [Windows SDK 可再分发清单](https://learn.microsoft.com/en-us/legal/windows-sdk/redist#microsoftwindowssdknetref) 单列了这一用途。打包时逐字节核对原版程序集，保留原有权利声明。两个文件继续适用其原有条款，不能因此将微软组件本身重新许可为 GPL。此预览仅供原账户在 Windows 上使用。若要对外提供构建，须另行核查接收者条款与相应源码义务。

另有可选的本地互操作测试，按[官方说明](https://keepass.info/help/v2/license.html)使用 KeePass 2.62 便携包中的托管程序集（GPL-2.0-or-later，所含组件各自的条款仍适用）。仅测试代码引用该程序集，缓存和测试程序不随 Entryleaf 主应用分发。详见[对应版本的后端文档](https://github.com/tzzs/Entryleaf/blob/v0.1.0-preview.1/BACKEND.md)。

对外分发时须遵守所含组件的许可和版权告知要求。分发本程序的二进制版本时，须按 GPL 第 6 条规定的方式提供相应版本的完整对应源码，包括构建和安装所需的脚本。仅附上本说明与许可文本不足以满足这些要求。
