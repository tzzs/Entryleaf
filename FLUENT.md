# Entryleaf 桌面界面评审

这版采用 [微软 WPF Fluent](https://learn.microsoft.com/dotnet/desktop/wpf/whats-new/net90)。[.NET 10 的 WPF 更新](https://learn.microsoft.com/dotnet/desktop/wpf/whats-new/net100)继续改进了原生控件的主题覆盖。项目目标为 `net10.0-windows`，启用 `UseWPF`，使用原有 WindowsDesktop 共享运行时，未增加第三方控件包。

| 候选 | 许可与依赖 | 对本次的影响 |
| --- | --- | --- |
| [Microsoft WPF](https://github.com/dotnet/wpf/blob/v10.0.10/LICENSE.TXT) | MIT，官方共享框架 | 已安装，列表、滚动、搜索、键盘和主题均可用。 |
| [WPF UI](https://github.com/lepoco/wpfui) | MIT，[WPF-UI 4.3.0](https://www.nuget.org/packages/WPF-UI/4.3.0) 引用 WPF-UI.Abstractions | 独立导航与托盘扩展不是本轮需求，未安装。 |
| [Material Design in XAML](https://github.com/MaterialDesignInXAML/MaterialDesignInXamlToolkit) | MIT，[MaterialDesignThemes 5.4.0](https://www.nuget.org/packages/MaterialDesignThemes) 引用 MaterialDesignColors 和 Microsoft.Xaml.Behaviors.Wpf | 需要额外主题与依赖维护，未安装。 |

本机离线编译基线为 SDK 10.0.302，Microsoft.WindowsDesktop.App 10.0.10，已核对 `PresentationFramework.Fluent.dll` 产品版本。共享运行时沿用 .NET 10 服务补丁策略，不固定旧补丁。项目无新增 PackageReference，`obj/project.assets.json` 的 libraries 为空。未下载套件、字体、站点图标或引入网络客户端，未做系统抓包。启动器原有的演示存储组件保持不变。

入口采用 Window 的 ThemeMode。运行时手动切换使用[标为 WPF0001 的接口](https://learn.microsoft.com/dotnet/api/system.windows.window.thememode?view=windowsdesktop-10.0)，警告抑制限于切换语句。搜索、主题下拉框与滚动使用系统主题，账号行、焦点、导航与登录建议有应用自定义模板。

## 评审路径

打开 `Entryleaf.cmd` 后选择「浏览 128 个示例账号」。在[全部账号](preview/fluent/accounts.png)中搜索 `garden`，查看[同一网站的 18 个身份](preview/fluent/same-site.png)。同站结果只显示一次域名。点击账号打开[按需详情](preview/fluent/search-dark.png)，Esc 收回。小窗口在[列表](preview/fluent/narrow.png)与[详情](preview/fluent/narrow-detail.png)间切换。

这版等待视觉评审。目录图由 `--render-directory` 在独立非激活 WPF 窗口渲染，截图模式仅填充目录展示模型，不操作桌面、不使用输入自动化、不调用登录或建库。它不替代前台验收。
