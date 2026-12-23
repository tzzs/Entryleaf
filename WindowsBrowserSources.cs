using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Entryleaf;

// Only machine-wide installation metadata. No per-user registry, profile discovery,
// browser launch or authentication. An installation never authorizes vault access.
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
        // Gated on a supported Windows transfer provider. The current build contains none.
        internal bool CanTransfer => false;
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
    static void BrowserAvailability(Panel body)
    {
        const string reason = "这里只显示安装版本。Windows Hello 可验证本机身份，但不会把浏览器密码交给 Entryleaf。";
        ToolHeading(body, "本机浏览器");
        foreach (var browser in Enum.GetValues<WindowsBrowserSources.Product>())
        {
            var source = WindowsBrowserSources.Inspect(browser);
            var blocked = ToolText("未接通直导", 13, false, "Muted");
            AutomationProperties.SetName(blocked, source.Title + "，" + source.Label + "，未接通密码直导");
            AutomationProperties.SetAutomationId(blocked, "Transfer" + browser);
            AutomationProperties.SetHelpText(blocked, reason);
            AddToolRow(body, source.Title, source.Label, blocked);
        }
        var note = ToolText(reason + " 此页不会请求 PIN。", 13, false, "Muted");
        AutomationProperties.SetAutomationId(note, "BrowserTransferBoundary");
        note.Margin = new Thickness(0, 9, 0, 0);
        body.Children.Add(note);
    }
}
