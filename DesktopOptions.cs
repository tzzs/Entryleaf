using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Entryleaf;

public partial class Shell
{
    VideoSuggestionSession? desktopTest;
    void StopDesktopTest()
    {
        var pending = desktopTest;
        desktopTest = null;
        pending?.Dispose();
    }

    void DesktopOptions(Panel body)
    {
        ToolHeading(body, "桌面应用");
        var hint = ToolText("在爱奇艺「密码登录」页确认两栏为空，再开启测试。仅填入测试账号和临时密码，不提交登录。", 13, false, "Muted");
        AutomationProperties.SetLiveSetting(hint, AutomationLiveSetting.Polite);
        Button? toggle = null;
        toggle = ToolAction("空表单测试", "StartVideo", BeginVideo);
        AutomationProperties.SetName(toggle, "确认爱奇艺账号和密码为空，启用一次测试");
        void BeginVideo()
        {
            if (toggle == null) return;
            if (desktopTest != null) { StopDesktopTest(); return; }
            if (!ToolsOpen || !toggle.IsVisible || busy || CheckIdle(Environment.TickCount64) ||
                !Ready || !Session.Foreground(this)) return;
            if (!suggestionsEnabled || locked || browsing || disk == null)
            {
                hint.Text = "请先解锁本地演示库，并开启登录建议。";
                return;
            }
            var capture = disk;
            int epoch = sessionEpoch;
            bool Valid() => Ready && ToolsOpen && !locked && !busy && suggestionsEnabled && IsVisible &&
                WindowState != WindowState.Minimized && epoch == sessionEpoch && disk == capture &&
                Environment.TickCount64 - lastInteraction < settings.IdleMinutes * 60000L && storage.Current(capture);
            try
            {
                if (!storage.Current(capture)) { ClearVault("演示库已变更，请重新解锁。"); return; }
                desktopTest = new VideoSuggestionSession(Valid, result =>
                {
                    desktopTest = null;
                    toggle.Content = "空表单测试";
                    AutomationProperties.SetName(toggle, "确认爱奇艺账号和密码为空，启用一次测试");
                    hint.Text = result switch
                    {
                        VideoSuggestionSession.Result.RequestsReturned => "已发送两栏填写请求。请核对账号和密码圆点，不要提交，测试后请清空两栏。",
                        VideoSuggestionSession.Result.Cancelled => "已取消。没有后续填写操作。",
                        VideoSuggestionSession.Result.Expired => "本次测试已过期。需要时可重新开始。",
                        VideoSuggestionSession.Result.AccountOnly => "只确认了测试账号。请检查表单并清空测试值。",
                        VideoSuggestionSession.Result.Unconfirmed => "无法确认两栏结果。请检查表单并清空测试值，不会自动重试。",
                        _ => "目标或焦点已变化，本次测试已停止。"
                    };
                }, Resources);
                toggle.Content = "停止测试";
                AutomationProperties.SetName(toggle, "停止本次爱奇艺测试");
                hint.Text = "请在 30 秒内回到爱奇艺，聚焦空账号框并选择测试账号。切换窗口或失焦会停止测试。";
                desktopTest.Start();
            }
            catch
            {
                StopDesktopTest();
                hint.Text = "未找到受支持的爱奇艺空白密码登录页。请核对应用版本、登录方式和窗口状态。";
            }
        }
        AddToolRow(body,"爱奇艺","单次测试  ·  d•••@example.invalid",toggle);
        hint.Margin = new Thickness(0,8,0,6);
        body.Children.Add(hint);

        var state = ToolText("只检查已打开的客户端，不切换账号。",13,false,"Muted");
        AutomationProperties.SetLiveSetting(state, AutomationLiveSetting.Polite);
        var inspect = ToolAction("检查窗口","InspectDesktop", () =>
        {
            if (!Ready || !Session.Foreground(this) || desktopTest != null) return;
            string Inspect(DesktopTarget.App app)
            {
                try
                {
                    using var host = new DesktopTarget(app);
                    return host.Summary();
                }
                catch { return "未找到已验证的窗口"; }
            }
            state.Text = "微信  ·  " + Inspect(DesktopTarget.App.Weixin) + "\n网易云音乐  ·  " +
                Inspect(DesktopTarget.App.Music) + "\n爱奇艺  ·  " + Inspect(DesktopTarget.App.Video);
        });
        AddToolRow(body,"应用兼容性","微信、网易云音乐、爱奇艺",inspect);
        state.Margin = new Thickness(0,8,0,0);
        body.Children.Add(state);
    }
}
