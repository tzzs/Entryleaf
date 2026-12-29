# Entryleaf 许可说明

Entryleaf 当前采用 **MIT License**（SPDX 标识：`MIT`）。你可以按该许可证的条件自由使用、修改、合并、发布和再分发本程序。完整条款见根目录 [LICENSE](LICENSE)。

## 历史许可记录

- 早期提交与 `NOTICE-MIT.txt` 原始代码均采用 MIT License（`Copyright (c) 2026 Local Vault Bridge contributors`）。
- 预览标签 `v0.1.0-preview.1` 曾短暂使用 `GPL-3.0-only`；当前主干已恢复统一采用 MIT License。原有 MIT 版权与免责声明继续保存在 [NOTICE-MIT.txt](NOTICE-MIT.txt)。

## 第三方组件与再分发

各第三方组件保留各自的许可：

- Windows x64 自包含包的 `licenses/` 目录随附本次发布使用的 .NET 和 Windows Desktop 运行时许可原文，以及 .NET 运行时提供的第三方声明。版本、归档摘要和许可类型见同版的 `Entryleaf.cdx.json`。

- **KDBX 演示组件**：Go 运行时与依赖模块声明见 [test/kdbx/THIRD_PARTY_NOTICES.md](test/kdbx/THIRD_PARTY_NOTICES.md)（`gokeepasslib` 为 MIT，`argon2`、`golang.org/x/*` 与 Go 标准库为 BSD-3-Clause），构建时作为 `THIRD_PARTY_NOTICES.md` 随附输出。
- **Microsoft Windows SDK**：引用包 `Microsoft.Windows.SDK.NET.Ref 10.0.22000.57` 遵循 [Windows SDK 许可](https://aka.ms/WinSDKLicenseURL)。Windows x64 预览包仅为调用 Windows Runtime 本机身份验证附带原版 `Microsoft.Windows.SDK.NET.dll` 和 `WinRT.Runtime.dll`（见 [Windows SDK 可再分发清单](https://learn.microsoft.com/en-us/legal/windows-sdk/redist#microsoftwindowssdknetref)），两文件继续适用微软原有条款。
- **可选本地互操作测试**：`test/kdbx/` 下可选的 KeePass 2.62 单向读取测试引用便携包托管程序集（GPL-2.0-or-later），仅用于离线测试验证，不随 Entryleaf 主程序编译或分发。
