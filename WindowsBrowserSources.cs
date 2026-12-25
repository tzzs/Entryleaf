using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Entryleaf;

// Installation metadata is informational. Never execute paths from the registry or an export.
internal static class WindowsBrowserSources
{
    internal enum Product { Chrome, Edge }
    internal enum Discovery { NotFound, Recorded, Unknown }

    internal sealed record Status(Product Browser, Discovery State, Version? Version)
    {
        internal string Title => Browser switch {
            Product.Chrome => "Google Chrome", Product.Edge => "Microsoft Edge",
            _ => throw new ArgumentOutOfRangeException()
        };
        internal string Label => State switch {
            Discovery.Recorded when Version != null => "系统安装记录  ·  " + Version,
            Discovery.NotFound => "未找到系统级安装记录",
            _ => "无法确认安装版本"
        };
        internal string Instructions => Browser switch {
            Product.Chrome => "在 Google 密码管理工具的「设置」中找到「导出密码」，点「下载文件」。",
            Product.Edge => "在 Microsoft 密码管理器中，点「添加」旁的「…」（显示详细信息），选择「导出密码」并确认。",
            _ => throw new ArgumentOutOfRangeException()
        };
    }

    internal static string SettingsAddress(Product browser) => browser switch {
        Product.Chrome => "chrome://password-manager/settings",
        Product.Edge => "edge://settings/autofill/passwords",
        _ => throw new ArgumentOutOfRangeException(nameof(browser))
    };

    // The user selects the profile, authenticates and approves the export in the browser.
    internal static ProcessStartInfo? SettingsPage(Product browser)
    {
        var (relative, company) = browser switch {
            Product.Chrome => (@"Google\Chrome\Application\chrome.exe", "Google LLC"),
            Product.Edge => (@"Microsoft\Edge\Application\msedge.exe", "Microsoft Corporation"),
            _ => throw new ArgumentOutOfRangeException(nameof(browser))
        };
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            var root = Environment.GetFolderPath(folder);
            if (!Path.IsPathFullyQualified(root)) continue;
            var path = Path.Combine(root, relative);
            if (!File.Exists(path)) continue;
            DemoStorage.CheckLocal(path);
            if (FileVersionInfo.GetVersionInfo(path).CompanyName != company) continue;
            return new ProcessStartInfo(path) {
                UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path)!, ArgumentList = { SettingsAddress(browser) }
            };
        }
        return null;
    }

    internal static Version? Parse(Product product, object? publisher, object? displayVersion)
    {
        var expected = product switch {
            Product.Chrome => "Google LLC", Product.Edge => "Microsoft Corporation", _ => null
        };
        if (expected == null || publisher is not string p || p != expected ||
            displayVersion is not string s || s.Length is < 7 or > 23 ||
            !Version.TryParse(s, out var v) || v.Major < 1 || v.Revision < 0 || v.ToString() != s) return null;
        return v;
    }

    internal static Status Inspect(Product product)
    {
        var unknown = new Status(product, Discovery.Unknown, null);
        try
        {
            Version? found = null;
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var app = machine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + unknown.Title, writable:false);
                if (app == null) continue;
                object? Raw(string key) => app.GetValue(key, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                var v = Parse(product, Raw("Publisher"), Raw("DisplayVersion"));
                if (v == null || (found != null && v != found)) return unknown;
                found = v;
            }
            return new Status(product, found == null ? Discovery.NotFound : Discovery.Recorded, found);
        }
        catch (Exception) { return unknown; }
    }
}

public partial class Shell
{
    void BrowserAvailability(Panel body, Action<WindowsBrowserSources.Product> select)
    {
        ToolHeading(body, "从浏览器导入密码");
        foreach (var browser in Enum.GetValues<WindowsBrowserSources.Product>())
        {
            var source = WindowsBrowserSources.Inspect(browser);
            var start = ToolAction("导入密码…", "Transfer" + browser, () => select(browser));
            AutomationProperties.SetName(start, "从 " + source.Title + " 导入密码到个人库");
            AutomationProperties.SetHelpText(start, source.Instructions);
            AddToolRow(body, source.Title, source.Label, start);
        }
        var note = ToolText("在浏览器中确认导出，返回后核对并导入个人库。演示库和登录建议不会收到这些密码。", 13, false, "Muted");
        AutomationProperties.SetAutomationId(note, "BrowserTransferBoundary");
        note.Margin = new Thickness(0, 9, 0, 0);
        body.Children.Add(note);
    }
}
