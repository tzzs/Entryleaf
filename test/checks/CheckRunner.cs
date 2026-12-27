using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;

namespace Entryleaf;

public partial class Shell
{
    // Keep the diagnostic command allowlist separate from normal interactive startup.
    static int RunChecks(string[] args)
    {
        switch (args)
        {
            case ["--test-import"]:
                Import.Test();
                BrowserImportChecks.Run();
                return 0;
            case ["--check-personal-vault"]: return PersonalVaultChecks.RunIsolated();
            case ["--check-release-files"]:
                using (var helper = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Entryleaf.Vault.exe")))
                    return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(helper)) == BuiltVault.SHA256 ? 0 : 1;
            case ["--check-browser-import"]: return CheckBrowserImport();
            case ["--check-desktop-workflow"]: return CheckDesktopWorkflow();
            case ["--check-desktop-window"]: return CheckDesktopWindow();
            case ["--render-directory"]: return RenderDirectory();
            case ["--render-onboarding"]: return RenderOnboarding();
            case ["--render-preview"]: return RenderPreviews();
            case ["--check-directory"]: return RunWindow(Guid.NewGuid(), view => view.CheckDirectory());
            case ["--check-ui", "garden.synthetic.csv"]:
                var app = new Application();
                var window = new Shell(true, null);
                window.ContentRendered += window.CheckOnce;
                return app.Run(window);
        }

        if (args is not [var mode, var phase, var token] || !Guid.TryParseExact(token, "N", out var id))
            return 2;
        if (mode is "--check-lifecycle" or "--check-lifecycle-data")
        {
            if (phase is not ("create" or "open" or "verify")) return 2;
            return mode == "--check-lifecycle-data"
                ? RunDetached(id, view => view.VerifySampleData(phase), preferences: true)
                : RunWindow(id, view => view.Lifecycle(phase), preferences: true);
        }
        if (phase is not ("create" or "reopen" or "verify")) return 2;
        switch (mode)
        {
            case "--check-management": return RunWindow(id, view => view.CheckManagerWindow(phase));
            case "--check-management-data": return RunDetached(id, view => view.CheckManagementData(phase));
            case "--check-batch": return RunWindow(id, view => view.CheckBatch(phase, false));
            case "--check-batch-data": return RunDetached(id, view => view.CheckBatch(phase, true));
            case "--check-data" or "--check-quoted-data":
                return RunDetached(id, view => view.CheckData(phase, mode == "--check-quoted-data"));
            case "--check-vault" or "--check-quoted":
                var app = new Application();
                var window = new Shell(false, id);
                window.StartVaultChecks(phase, mode == "--check-quoted");
                return app.Run(window);
            default: return 2;
        }
    }

    // Detached checks never show a window or request foreground access.
    static int RunDetached(Guid id, Func<Shell, Task<int>> check, bool preferences = false)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) => {
            var view = new Shell(false, id, preferences);
            int result = await check(view);
            view.Close();
            app.Shutdown(result);
        };
        return app.Run();
    }

    static int RunWindow(Guid id, Func<Shell, Task<int>> check, bool preferences = false)
    {
        var app = new Application();
        var view = new Shell(false, id, preferences);
        async void Begin(object? sender, EventArgs args)
        {
            view.ContentRendered -= Begin;
            app.Shutdown(await check(view));
        }
        view.ContentRendered += Begin;
        return app.Run(view);
    }

    async Task<bool> AcquireCheckForeground(string log)
    {
        Activate();
        await Task.Delay(420);
        for (int i = 0; i < 40 && !Session.Foreground(this); i++) await Task.Delay(100);
        if (Session.Foreground(this)) return true;
        File.AppendAllText(log, "SKIP foreground unavailable\n");
        return false;
    }
}
