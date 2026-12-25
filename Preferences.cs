using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Entryleaf;

// No usernames, origin strings, passwords, key selections or import paths belong here.
internal sealed record Preferences(int Version = 1, int Appearance = 0, bool Suggestions = true,
    bool StarsFirst = true, int ReviewSource = 0, int IdleMinutes = 5, bool MinimizeLock = false,
    bool PreferHello = false, bool OpenDirectory = true, int DirectorySort = 0)
{
    public bool Valid => Version == 1 && DirectorySort is >=0 and <=3 && Appearance is >= 0 and <= 3 && ReviewSource is >= 0 and <= 3 &&
        IdleMinutes is 1 or 5 or 15 or 30;
}

internal sealed class PreferenceStore(Guid? testId)
{
    readonly string path = Path.Combine(AppContext.BaseDirectory,
        testId is Guid id ? $"flow-{id:N}" : "demo-data", "appearance.v1.json");
    static readonly JsonSerializerOptions Options = new() {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 2,
        AllowDuplicateProperties = false, IgnoreReadOnlyProperties = true
    };

    internal Preferences Read()
    {
        if (!File.Exists(path)) return new();
        DemoStorage.CheckLocal(path);
        using var file = File.OpenRead(path);
        if (file.Length is 0 or > 1024) throw new InvalidDataException();
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        var value = JsonSerializer.Deserialize<Preferences>(bytes, Options);
        return value is {Valid:true} ? value : throw new InvalidDataException();
    }

    internal void Write(Preferences value)
    {
        if (!value.Valid) throw new InvalidDataException();
        var directory = Path.GetDirectoryName(path)!;
        DemoStorage.CheckLocal(AppContext.BaseDirectory);
        Directory.CreateDirectory(directory);
        DemoStorage.CheckLocal(directory);
        if (new FileInfo(path).LinkTarget != null) throw new IOException();
        if (File.Exists(path)) DemoStorage.CheckLocal(path);
        string temp = Path.Combine(directory, $"pref-{Guid.NewGuid():N}.tmp");
        bool created = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                JsonSerializer.Serialize(stream, value, Options);
                stream.Flush(true);
            }
            File.Move(temp, path, true);
            created = false;
        }
        finally { if (created) File.Delete(temp); }
    }
}

public partial class Shell
{
    Preferences settings = new();
    PreferenceStore? prefs;
    bool preferenceError;
    long lastInteraction = Environment.TickCount64;
    readonly DispatcherTimer idleWatch = new() { Interval = TimeSpan.FromSeconds(1) };

    void SetupPreferences(Guid? id, bool interactive)
    {
        if (interactive)
        {
            prefs = new PreferenceStore(id);
            try { settings = prefs.Read(); }
            catch (Exception) { preferenceError = true; }
        }
        Theme.SelectedIndex = settings.Appearance;
        suggestionsEnabled = settings.Suggestions;
        prioritizeFavorites = settings.StarsFirst;
        PreviewKeyDown += (_,_) => Activity();
        PreviewMouseDown += (_,_) => Activity();
        PreviewMouseWheel += (_,_) => Activity();
        PreviewTouchDown += (_,_) => Activity();
        StateChanged += (_,_) => {
            if (settings.MinimizeLock && WindowState == WindowState.Minimized && (!locked || browsing || busy || personal != null))
                ClearVault("窗口已最小化，已锁定。");
        };
        idleWatch.Tick += (_,_) => CheckIdle(Environment.TickCount64);
        Loaded += (_,_) => idleWatch.Start();
        Closed += (_,_) => idleWatch.Stop();
    }

    void Activity()
    {
        long now = Environment.TickCount64;
        if (!CheckIdle(now)) lastInteraction = now;
    }

    bool CheckIdle(long now)
    {
        if ((locked && !browsing && personal == null) || now - lastInteraction < settings.IdleMinutes * 60000L) return false;
        ClearVault("长时间未操作，已锁定。");
        return true;
    }

    void SavePreference(Preferences next)
    {
        if (!next.Valid) return;
        settings = next;
        suggestionsEnabled = settings.Suggestions;
        prioritizeFavorites = settings.StarsFirst;
        if (prefs == null) return;
        try { prefs.Write(settings); preferenceError = false; }
        catch (Exception) { preferenceError = true; }
        RefreshPrefWarning();
    }

    TextBlock? preferenceWarning;
    void RefreshPrefWarning()
    {
        if (preferenceWarning != null)
        {
            preferenceWarning.Visibility = Show(preferenceError);
            preferenceWarning.Text = preferenceError ? "外观与操作偏好未能读写。本次更改可能仅在本次运行中有效。" : "";
        }
    }

    void AddPreferenceNotice(Panel panel)
    {
        preferenceWarning = ToolText("",13,false,"Danger");
        RefreshPrefWarning();
        panel.Children.Add(preferenceWarning);
    }
}
