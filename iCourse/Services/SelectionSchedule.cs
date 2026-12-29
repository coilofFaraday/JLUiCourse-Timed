// Modified for JLUiCourse-Timed, 2026-12-29. See CHANGELOG.md and LICENSE.txt.
using System.Globalization;

namespace iCourse.Services;

internal sealed class SelectionSchedule(DateTimeOffset target, TimeProvider clock, ScheduleOptions? settings = null)
{
    public static readonly TimeSpan Beijing = TimeSpan.FromHours(8);
    public ScheduleOptions Options { get; } = (settings ?? new ScheduleOptions()).Validated();
    public TimeSpan Lead => TimeSpan.FromSeconds(Options.PrefetchSeconds);
    public TimeSpan SyncLead => Options.NetworkSync ? TimeSpan.FromSeconds(Options.SyncLeadSeconds) : Lead;
    private TimeSpan Tolerance => TimeSpan.FromSeconds(Options.LateToleranceSeconds);
    public TimeSpan UntilExpiry => Remaining + Tolerance;
    public const string Format = "yyyy-MM-dd HH:mm:ss";

    public static bool TryParse(string? value, out DateTimeOffset result)
    {
        result = default;
        if (!DateTime.TryParseExact(value?.Trim(), Format, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date) || date.Year < 2000)
            return false;
        result = new DateTimeOffset(date, Beijing);
        return true;
    }

    public DateTimeOffset Target => target;
    private volatile ClockAnchor? anchor;
    public DateTimeOffset Now => (anchor?.Read(clock) ?? clock.GetUtcNow()).ToOffset(Beijing);

    public async Task<string> LockClockAsync(CancellationToken token,
        Func<TimeProvider, CancellationToken, Task<ClockAnchor>>? read = null)
    {
        token.ThrowIfCancellationRequested();
        if (anchor is { } locked) return locked.Status;
        var local = ClockAnchor.Capture(clock, Options.NetworkSync
            ? "已接近或到达目标，跳过网络校时，按本机时间计时"
            : "自动校时已关闭，按本机时间计时");
        var left = target - local.Utc;
        if (left <= -Tolerance) throw new MissedStartException();
        if (!Options.NetworkSync || left < TimeSpan.FromSeconds(Options.MinSyncSeconds) ||
            left < Lead + TimeSpan.FromSeconds(3))
            anchor = local;
        else
        {
            var sync = read ?? NetworkClock.ReadAsync;
            try
            {
                anchor = await sync(clock, token).ConfigureAwait(false);
            }
            catch (Exception e) when (!token.IsCancellationRequested && e is not OutOfMemoryException)
            {
                anchor = local with { Status = "网络校时失败，按本机时间计时" };
            }
        }
        token.ThrowIfCancellationRequested();
        return anchor.Status;
    }
    public TimeSpan Remaining => target - Now;
    public bool InWindow => IsOnTime(Now);
    public bool IsOnTime(DateTimeOffset time) => time >= target && time - target < Tolerance;

    // Shared by the prepared requests. Only the final few milliseconds use a CPU.
    public Task ReleaseAsync(CancellationToken token) => Task.Run(async () =>
    {
        var margin = TimeSpan.FromMilliseconds(18);
        await WaitUntilAsync(margin, null, token).ConfigureAwait(false);
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        while (Remaining > TimeSpan.Zero)
        {
            token.ThrowIfCancellationRequested();
            if (System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds > 60)
            {
                // A long deschedule is not itself a missed deadline.
                await WaitUntilAsync(TimeSpan.Zero, null, token).ConfigureAwait(false);
                break;
            }
            Thread.SpinWait(64);
        }
        token.ThrowIfCancellationRequested();
        if (!InWindow) throw new MissedStartException();
    }, token);

    public async Task WaitUntilAsync(TimeSpan lead, Action<TimeSpan>? tick, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var remaining = Remaining;
            if (remaining <= lead) return;
            tick?.Invoke(remaining);
            var wait = Remaining - lead;
            if (wait <= TimeSpan.Zero) continue;
            // Re-evaluate after each wake. Once locked, only the performance counter advances time.
            if (wait > TimeSpan.FromMilliseconds(1050)) wait = TimeSpan.FromSeconds(1);
            else if (wait.TotalMilliseconds > 24) wait -= TimeSpan.FromMilliseconds(16);
            else wait = TimeSpan.FromMilliseconds(1);
            await Task.Delay(wait, clock, token).ConfigureAwait(false);
        }
    }
}

public sealed record ScheduleNotice(string Text, bool Waiting = true);
