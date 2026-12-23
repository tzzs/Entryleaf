using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;

namespace Entryleaf;

// One explicit, short-lived session for the verified iQIYI desktop password form.
// It cannot take credentials, paths, application names or window handles from callers.
internal sealed class VideoSuggestionSession : IDisposable
{
    internal enum Result { Cancelled, Unavailable, Expired, TargetChanged, AccountOnly, RequestsReturned, Unconfirmed }
    internal enum Step { Waiting, Selected, SendingAccount, AccountConfirmed, SendingSample, Returned }

    // Cancellation cannot undo a request that may already have reached the other window.
    internal sealed class Attempt
    {
        public Step State { get; private set; }
        public bool Ended { get; private set; }
        public bool Advance(Step next)
        {
            if (Ended || State == Step.Returned || (int)next != (int)State + 1) return false;
            State = next;
            return true;
        }
        public Result? End(Result reason)
        {
            if (Ended) return null;
            Ended = true;
            return State switch
            {
                Step.SendingAccount or Step.SendingSample => Result.Unconfirmed,
                Step.AccountConfirmed => Result.AccountOnly,
                Step.Returned when reason == Result.RequestsReturned => reason,
                Step.Returned => Result.Unconfirmed,
                _ when reason == Result.RequestsReturned => Result.Unconfirmed,
                _ => reason
            };
        }
    }
    readonly Attempt attempt = new();
    internal const string Address = "demo@example.invalid";
    internal const int LifetimeMs = 30000, CardMs = 7000;
    readonly ResourceDictionary? palette;
    readonly DesktopTarget target;
    readonly DesktopTarget.Pair binding;
    readonly Func<bool> validSession;
    readonly Action<Result> completed;
    readonly Stopwatch elapsed = Stopwatch.StartNew();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    TrialNotice? notice;
    long shown = -1;
    bool reachedApp;
    bool done => attempt.Ended;
    bool selected => attempt.State != Step.Waiting;

    internal VideoSuggestionSession(Func<bool> validSession, Action<Result> completed, ResourceDictionary? palette = null)
    {
        this.palette = palette;
        this.validSession = validSession;
        this.completed = completed;
        target = new DesktopTarget(DesktopTarget.App.Video);
        try
        {
            binding = target.VideoForm() ?? throw new InvalidOperationException();
            timer.Tick += Tick;
        }
        catch { target.Dispose(); throw; }
    }
    internal void Start()
    {
        if (done || timer.IsEnabled || !validSession()) { Finish(Result.Cancelled); return; }
        timer.Start();
    }
    internal static bool TimeValid(long now, long cardSince) =>
        now >= 0 && now < LifetimeMs && (cardSince == -1 || cardSince >= 0 && now >= cardSince && now - cardSince < CardMs);
    bool Live() => !done && validSession() && TimeValid(elapsed.ElapsedMilliseconds, shown) && target.Foreground();
    // The provider itself may focus the protected field AFTER returning from the last SetValue.
    // That is a read-only outcome check. No further writer is reachable in Step.Returned.
    internal static bool FocusMatches(bool account, bool password, Step stage = Step.Waiting) =>
        account != password && (account || stage == Step.Returned);
    bool Current(bool fixture)
    {
        if (!Live()) return false;
        var form = target.VideoForm(fixture);
        return binding.Same(form) && Live() &&
            FocusMatches(form!.User.Current.HasKeyboardFocus, form.Secret.Current.HasKeyboardFocus, attempt.State) &&
            !form.User.Current.IsPassword && form.Secret.Current.IsPassword && target.Foreground();
    }

    void Tick(object? sender, EventArgs args)
    {
        timer.Stop();
        if (done || selected) return;
        try
        {
            if (!validSession()) { Finish(Result.Cancelled); return; }
            if (!TimeValid(elapsed.ElapsedMilliseconds,shown)) { Finish(Result.Expired); return; }
            if (!target.Foreground())
            {
                if (reachedApp) { Finish(Result.TargetChanged); return; }
            }
            else
            {
                reachedApp = true;
                var current = target.VideoForm();
                if (!binding.Same(current) || !Live()) { Finish(Result.TargetChanged); return; }
                if (current!.User.Current.HasKeyboardFocus)
                {
                    if (notice == null)
                    {
                        notice = new TrialNotice(() => Finish(Result.Cancelled), Select, video:true, palette:palette);
                        if (!Current(false)) { Finish(Result.TargetChanged); return; }
                        shown = elapsed.ElapsedMilliseconds;
                        notice.PlaceField(binding.Account);
                        if (!Current(false)) { Finish(Result.TargetChanged); return; }
                    }
                }
                else if (notice != null) { Finish(Result.TargetChanged); return; }
            }
            if (!selected && !done) timer.Start();
        }
        catch { Finish(Result.Unavailable); }
    }

    ValuePattern Writer(bool password)
    {
        // The originally focused, empty-at-selection account remains the anchor. Never move
        // keyboard focus between assigning the account and its already-bound protected sibling.
        var field = password ? binding.Secret : binding.User;
        if (attempt.State != (password ? Step.AccountConfirmed : Step.Selected) ||
            !Current(password) || field.Current.ControlType != ControlType.Edit || field.Current.IsPassword != password ||
            field.Current.IsOffscreen || !field.Current.IsEnabled || !field.Current.IsKeyboardFocusable ||
            !field.TryGetCurrentPattern(ValuePattern.Pattern, out var raw) || raw is not ValuePattern pattern ||
            pattern.Current.IsReadOnly) throw new InvalidOperationException();
        return pattern;
    }

    async void Select()
    {
        if (notice?.IsVisible != true || !attempt.Advance(Step.Selected)) return;
        timer.Stop();
        try
        {
            if (!Current(false)) { Finish(Result.TargetChanged); return; }
            notice.Hide();
            await Task.Delay(100);
            if (!Current(false)) { Finish(Result.TargetChanged); return; }
            var user = Writer(false);
            if (!Live() || !binding.User.Current.HasKeyboardFocus) { Finish(Result.TargetChanged); return; }
#if DESKTOP_PROOF
            BeforeAssignment?.Invoke();
#endif
            if (!Current(false) || !attempt.Advance(Step.SendingAccount)) { Finish(Result.TargetChanged); return; }
            user.SetValue(Address);
            await Task.Delay(280);
            if (!Current(true) || !attempt.Advance(Step.AccountConfirmed)) { Finish(Result.TargetChanged); return; }
            var password = Writer(true);
            var testValue = "T" + Guid.NewGuid().ToString("N")[..13] + "7!";
            if (!Current(true) || !attempt.Advance(Step.SendingSample)) { Finish(Result.TargetChanged); return; }
            password.SetValue(testValue);
            if (!attempt.Advance(Step.Returned)) return;
            await Task.Delay(350);
            // No reading the protected value. A return does not prove a populated field.
            Finish(Current(true) ? Result.RequestsReturned : Result.TargetChanged);
        }
        catch { Finish(Result.Unavailable); }
    }

#if DESKTOP_PROOF
    internal Action? BeforeAssignment;
    internal TrialNotice? Visible => notice?.IsVisible == true ? notice : null;
    internal DesktopTarget.Pair Bound => binding;
    internal Step Progress => attempt.State;
#endif

    void Finish(Result result)
    {
        if (attempt.End(result) is not Result outcome) return;
        timer.Stop();
        timer.Tick -= Tick;
        notice?.Close();
        notice = null;
        target.Dispose();
        completed(outcome);
    }
    public void Dispose() => Finish(Result.Cancelled);
}
