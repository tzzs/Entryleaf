using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Entryleaf;

internal static class QqTrial
{
    [STAThread]
    public static int Main(string[] args)
    {
        bool verify = args is ["--verify"];
        bool inspect = args is ["--accessibility"];
#if QQ_ONE_SHOT && QQ_PROOF
        bool trial = args is ["--one-qq-trial"];
#else
        const bool trial = false;
#endif
        if (!verify && !inspect && !trial && args.Length != 0) return 2;
        var report = Path.Combine(AppContext.BaseDirectory, inspect ? "accessibility.txt" : trial ? "trial.txt" : "status.txt");
        if (File.Exists(report) && new FileInfo(report).LinkTarget != null) return 2;
        using var output = new StreamWriter(report, false) { AutoFlush = true };
        void Note(string line) => output.WriteLine(line);
        try
        {
            using var login = new QqLogin();
            Note("QQ 9.9.36.53722 | binary + session + token OK");
            if (inspect) return QqAccessibility.Check(login, Note);
#if QQ_ONE_SHOT && QQ_PROOF
            if (trial) return QqOneTrial.Run(login, Note);
#endif
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
            var clock = Stopwatch.StartNew();
            var suppressed = false;
            var stage = 0;
            long after = 0;
            long shownAt = 0;
            string last = "";
            QqLogin.Form? bound = null;
            string? testKey = null;
            QqNotice? notice = null;
            void Dismiss()
            {
                suppressed = true;
                notice?.Hide();
            }
            void End(int code)
            {
                timer.Stop();
                notice?.Close();
                app.Shutdown(code);
            }
            timer.Tick += (_,_) =>
            {
                timer.Stop();
                try
                {
                    var now = clock.ElapsedMilliseconds;
                    if (now > (verify ? 30000 : 60000)) { Note("expired"); End(verify ? 3 : 0); return; }
                    var form = login.Read();
                    var state = form == null ? login.State : form.Focused ? "account-focused" : "account-blurred";
                    if (state != last) { Note(state); last = state; }
                    if (form == null || !form.Focused || (bound != null &&
                        (form.Key != bound.Key || form.Bounds != bound.Bounds || form.Field != bound.Field)))
                    {
                        notice?.Hide();
                        suppressed = form?.Focused == true;
                        bound = null;
                    }
                    else if (!suppressed && bound == null)
                    {
                        notice ??= new QqNotice(Dismiss);
                        if (login.Active() && form.Account.Current.HasKeyboardFocus)
                        {
                            bound = form;
                            notice.Place(form);
                            shownAt = now;
                            Note("notice shown | disabled | no writes");
                        }
                    }
                    if (bound != null && (now - shownAt > 7500 || !login.Active())) Dismiss();
                    if (verify && form != null && now >= after)
                    {
                        // Test-only focus transitions between the two verified empty QQ controls.
                        if (stage == 0)
                        {
                            testKey = form.Key;
                            if (!login.Active()) throw new InvalidOperationException();
                            form.ProtectedGroup.SetFocus();
                            stage = 1;
                            after = now + 650;
                        }
                        else if (testKey != form.Key || !login.Active()) throw new InvalidOperationException();
                        else if (stage == 1 && !form.Focused && form.ProtectedGroup.Current.HasKeyboardFocus &&
                            notice?.IsVisible != true)
                        {
                            Note("before | password group | no ValuePattern | no notice");
                            #if QQ_PROOF
                            Note(QqProof.Save(login, form, null));
                            if (!login.Active()) throw new InvalidOperationException();
#endif
                            form.Account.SetFocus();
                            stage = 2;
                            after = now + 1100;
                        }
                        else if (stage == 2 && form.Focused && notice?.IsVisible == true && bound != null)
                        {
                            Note("account still focused | notice visible | foreground QQ");
                            #if QQ_PROOF
                            Note(QqProof.Save(login, form, notice));
                            if (!login.Active()) throw new InvalidOperationException();
#endif
                            form.ProtectedGroup.SetFocus();
                            stage = 3;
                            after = now + 600;
                        }
                        else if (stage == 3 && !form.Focused && notice?.IsVisible != true && form.ProtectedGroup.Current.HasKeyboardFocus)
                        {
                            Note("blur dismissed | no submit | filling unavailable");
                            End(0);
                            return;
                        }
                    }
                    else if (verify && form == null && stage != 0)
                    {
                        Note("aborted on changed target");
                        End(4);
                        return;
                    }
                    timer.Start();
                }
                catch (Exception ex) { Note("stopped | " + ex.GetType().Name + " | " + login.State); End(5); }
            };
            timer.Start();
            return app.Run();
        }
        catch (Exception ex)
        {
            Note("not available | " + ex.GetType().Name);
            return 1;
        }
    }
}
