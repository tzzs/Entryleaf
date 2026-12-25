using System;
using System.Threading.Tasks;
using System.Windows.Threading;
using Windows.Security.Credentials.UI;

namespace Entryleaf;
public partial class Shell
{
    // Only an explicit press on the normal gate can request the OS-owned dialog.
    bool allowWindowsPrompt;

    static async Task<UserConsentVerifierAvailability?> CheckWindowsVerifier()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10,0,22000)) return null;
        try { return await UserConsentVerifier.CheckAvailabilityAsync(); }
        catch (Exception) { return null; }
    }

    static bool AcceptConsent(UserConsentVerificationResult result, int request, int current,
        bool live, bool foreground, long elapsedMs=0) =>
        result == UserConsentVerificationResult.Verified && request == current && live && foreground &&
        elapsedMs is >=0 and <60000;

    async Task<bool> VerifyWindowsUser(int epoch)
    {
        long started=Environment.TickCount64;
        bool Current() => sessionEpoch == epoch && IsLoaded && IsVisible && Gate.IsVisible && locked &&
            !browsing && Ready && hwnd != IntPtr.Zero && HelloChoice.IsChecked == true;
        bool Refuse(string reason)
        {
            if (IsLoaded && sessionEpoch == epoch) ClearVault(reason);
            return false;
        }

        if (!allowWindowsPrompt || !OperatingSystem.IsWindowsVersionAtLeast(10,0,22000) ||
            !Current() || !Session.Foreground(this))
            return Refuse("当前窗口无法使用 Windows Hello，演示库保持锁定。");
        try
        {
            Status.Text = GateMessage.Text = "正在检查 Windows Hello…";
            var availability = await CheckWindowsVerifier();
            if (availability != UserConsentVerifierAvailability.Available)
                return Refuse(availability switch {
                    UserConsentVerifierAvailability.DeviceBusy => "验证设备正忙，请稍后重试。",
                    UserConsentVerifierAvailability.DisabledByPolicy => "系统策略不允许使用 Windows Hello。",
                    UserConsentVerifierAvailability.NotConfiguredForUser => "当前 Windows 用户尚未配置 Windows Hello。",
                    _ => "设备不支持或无法确认 Windows Hello，演示库保持锁定。"
                });
            if (!Current() || !Session.Foreground(this)) return Refuse("窗口已变化，已取消验证。");
            if (Environment.TickCount64-started>=60000) return Refuse("系统验证已超时，请重新操作。");
            GateMessage.Text = "请在 Windows 系统窗口完成验证。本次请求 60 秒内有效。";
            var result = await UserConsentVerifierInterop.RequestVerificationForWindowAsync(hwnd,
                "Entryleaf · 验证本机用户以访问合成演示库");
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.ContextIdle);
            long elapsed=Environment.TickCount64-started;
            if (elapsed>=60000) return Refuse("系统验证已超时，请重新操作。");
            if (!AcceptConsent(result,epoch,sessionEpoch,Current(),IsActive && Session.Foreground(this),elapsed))
                return Refuse(result == UserConsentVerificationResult.Canceled
                    ? "已取消系统验证，演示库保持锁定。" : "未通过验证或窗口失效，演示库保持锁定。");
            return true;
        }
        catch (Exception) { return Refuse("系统验证未完成，演示库保持锁定。"); }
    }
}
