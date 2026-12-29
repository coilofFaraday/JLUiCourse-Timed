// Modified for JLUiCourse-Timed, 2026-12-29. See CHANGELOG.md and LICENSE.txt.
using iCourse.Services;
using System.Net.Sockets;

namespace iCourse.Tests.Services;

public sealed class NetworkClockTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 30, 0, 59, 10, TimeSpan.Zero);

    private sealed class AdjustableClock : TimeProvider
    {
        public DateTimeOffset Wall = Start;
        public long Stamp;
        public bool BlockWall;
        public override DateTimeOffset GetUtcNow() =>
            !BlockWall ? Wall : throw new InvalidOperationException("Unexpected wall-clock read");
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Stamp;
    }

    [Theory]
    [InlineData(2026)]
    [InlineData(2037)]
    public void FourStampsRemoveServerProcessingAndMeasureOffset(int year)
    {
        var start = Start.AddYears(year - 2026);
        var request = new byte[48];
        var reply = new byte[48];
        reply[0] = 0x24;
        reply[1] = 2;
        NetworkClock.WriteTimestamp(request.AsSpan(40), start);
        request.AsSpan(40).CopyTo(reply.AsSpan(24));
        // Symmetric 25 ms network legs, server clock 490 ms behind, 10 ms processing.
        NetworkClock.WriteTimestamp(reply.AsSpan(32), start.AddMilliseconds(-465));
        NetworkClock.WriteTimestamp(reply.AsSpan(40), start.AddMilliseconds(-455));
        var sample = NetworkClock.Parse("local", request, reply, start, start.AddMilliseconds(60));
        Assert.NotNull(sample);
        Assert.Equal(-490, sample.Value.Offset.TotalMilliseconds, 3);
        Assert.Equal(50, sample.Value.RoundTrip.TotalMilliseconds, 3);
        reply[24] ^= 1;
        Assert.Null(NetworkClock.Parse("local", request, reply, start, start.AddMilliseconds(60)));
        reply[24] ^= 1;
        reply[0] = 0xE4;
        Assert.Null(NetworkClock.Parse("local", request, reply, start, start.AddMilliseconds(60)));
        reply[0] = 0x24;
        reply[1] = 0;
        Assert.Null(NetworkClock.Parse("local", request, reply, start, start.AddMilliseconds(60)));
        Assert.Null(NetworkClock.Parse("local", request, reply.AsSpan(0,16), start, start.AddMilliseconds(60)));
    }

    [Fact]
    public void RequiresAgreementAndSkipsFastOutlier()
    {
        static NtpSample S(string name, int offset, int rtt) =>
            new(name, TimeSpan.FromMilliseconds(offset), TimeSpan.FromMilliseconds(rtt));
        var anchor = new ClockAnchor(Start, 123, "");
        var normal = S("a",-490,50);
        var other = S("b",-480,75);
        var outlier = S("c",500,5);
        var chosen = NetworkClock.Choose(anchor,[outlier,other,normal]);
        Assert.Equal(Start.AddMilliseconds(-490),chosen.Utc);
        Assert.Equal(123,chosen.Stamp);
        Assert.Equal(Start,NetworkClock.Choose(anchor,[normal,outlier]).Utc);
        Assert.Equal(Start,NetworkClock.Choose(anchor,[normal,normal]).Utc);
        Assert.Equal(Start,NetworkClock.Choose(anchor,[normal,S("b",-490,500)]).Utc);
        Assert.Equal(Start,NetworkClock.Choose(anchor,[]).Utc);
    }

    [Fact]
    public async Task LockedCountdownIgnoresClockJumpsAndNeverQueriesAgain()
    {
        var clock = new AdjustableClock();
        var plan = new SelectionSchedule(Start.AddSeconds(30), clock);
        int calls = 0;
        Task<ClockAnchor> Read(TimeProvider time, CancellationToken ct)
        {
            calls++;
            return Task.FromResult(new ClockAnchor(Start.AddMilliseconds(-490), 0, "synced"));
        }
        await plan.LockClockAsync(default, Read);
        clock.BlockWall = true;
        clock.Wall = Start.AddDays(-2);
        clock.Stamp = TimeSpan.FromSeconds(30).Ticks;
        Assert.Equal(TimeSpan.FromMilliseconds(490), plan.Remaining);
        Assert.False(plan.InWindow);
        clock.Wall = Start.AddHours(1);
        clock.Stamp += TimeSpan.FromMilliseconds(490).Ticks;
        Assert.True(plan.InWindow);
        await plan.ReleaseAsync(default);
        await plan.LockClockAsync(default, Read);
        Assert.Equal(1,calls);
        clock.Stamp += TimeSpan.FromSeconds(180).Ticks;
        Assert.False(plan.InWindow);
    }

    [Fact]
    public async Task SuspendPastWindowDoesNotReleaseLate()
    {
        var clock = new AdjustableClock();
        var plan = new SelectionSchedule(Start.AddSeconds(30),clock);
        await plan.LockClockAsync(default, (_,_) => Task.FromResult(new ClockAnchor(Start,0,"ok")));
        clock.BlockWall = true;
        clock.Stamp = TimeSpan.FromSeconds(210).Ticks;
        await Assert.ThrowsAsync<MissedStartException>(()=>plan.ReleaseAsync(default));
    }

    [Theory]
    [InlineData(89,true)]
    [InlineData(179,true)]
    [InlineData(180,false)]
    public async Task LateWakeBeforeClockSyncUsesTheSameDeadline(int late,bool allowed)
    {
        var clock = new AdjustableClock();
        var plan = new SelectionSchedule(Start.AddSeconds(30),clock);
        clock.Wall = Start.AddSeconds(30 + late);
        int calls = 0;
        Task<ClockAnchor> Read(TimeProvider _, CancellationToken ct) { calls++; throw new SocketException(); }
        if (allowed)
        {
            await plan.LockClockAsync(default, Read);
            await plan.ReleaseAsync(default);
            Assert.True(plan.InWindow);
        }
        else await Assert.ThrowsAsync<MissedStartException>(() => plan.LockClockAsync(default, Read));
        Assert.Equal(0,calls);
    }

    [Theory]
    [InlineData(90, true)]
    [InlineData(180, false)]
    public async Task LateWakeAfterClockLockUsesCustomTolerance(int delay, bool allowed)
    {
        var clock = new AdjustableClock();
        var plan = new SelectionSchedule(Start.AddSeconds(30), clock,
            new ScheduleOptions { LateToleranceSeconds = 100 });
        await plan.LockClockAsync(default, (_,_) => Task.FromResult(new ClockAnchor(Start,0,"ok")));
        clock.BlockWall = true;
        clock.Stamp = TimeSpan.FromSeconds(delay + 30).Ticks;
        if (allowed) await plan.ReleaseAsync(default);
        else await Assert.ThrowsAsync<MissedStartException>(() => plan.ReleaseAsync(default));
    }

    [Fact]
    public async Task DisabledSyncDoesNotCallTimeServers()
    {
        var clock = new AdjustableClock();
        var plan = new SelectionSchedule(Start.AddSeconds(80), clock,
            new ScheduleOptions { NetworkSync = false, PrefetchSeconds = 8 });
        int calls = 0;
        var message = await plan.LockClockAsync(default, (_,_) => { calls++; throw new SocketException(); });
        Assert.Equal(0, calls);
        Assert.Equal(TimeSpan.FromSeconds(8), plan.SyncLead);
        Assert.Contains("已关闭", message);
    }

    [Theory]
    [InlineData(30,1)]
    [InlineData(8,0)]
    public async Task NoNetworkOrVeryShortLeadUsesLocalAnchor(int seconds,int expected)
    {
        var clock = new AdjustableClock();
        var plan = new SelectionSchedule(Start.AddSeconds(seconds),clock);
        int calls = 0;
        var status = await plan.LockClockAsync(default, (_,_) => {calls++;throw new SocketException();});
        Assert.Equal(expected,calls);
        Assert.Contains("本机", status);
        clock.BlockWall = true;
        clock.Stamp = TimeSpan.FromSeconds(seconds).Ticks;
        Assert.Equal(TimeSpan.Zero,plan.Remaining);
    }

    [Fact]
    public async Task CancellationDuringSyncDoesNotProceed()
    {
        using var cts = new CancellationTokenSource();
        var plan = new SelectionSchedule(Start.AddSeconds(30),new AdjustableClock());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            plan.LockClockAsync(cts.Token, (_,ct) =>
            {
                cts.Cancel();
                return Task.FromCanceled<ClockAnchor>(ct);
            }));
    }
}
