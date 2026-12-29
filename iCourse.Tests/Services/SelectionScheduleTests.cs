// Modified for JLUiCourse-Timed, 2026-12-29. See CHANGELOG.md and LICENSE.txt.
using iCourse.Services;

namespace iCourse.Tests.Services;

public sealed class SelectionScheduleTests
{
    [Fact]
    public void FirstDispatchWindowIsHalfOpen()
    {
        var target = new DateTimeOffset(2032, 4, 8, 9, 0, 0, SelectionSchedule.Beijing);
        var schedule = new SelectionSchedule(target, TimeProvider.System);
        Assert.False(schedule.IsOnTime(target.AddTicks(-1)));
        Assert.True(schedule.IsOnTime(target.ToUniversalTime()));
        Assert.True(schedule.IsOnTime(target.AddSeconds(180).AddTicks(-1)));
        Assert.False(schedule.IsOnTime(target.AddSeconds(180)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(45)]
    [InlineData(86400)]
    public void WindowUsesConfiguredDeadline(int seconds)
    {
        var target = DateTimeOffset.UtcNow;
        var schedule = new SelectionSchedule(target, TimeProvider.System,
            new ScheduleOptions { LateToleranceSeconds = seconds });
        Assert.False(schedule.IsOnTime(target.AddTicks(-1)));
        Assert.True(schedule.IsOnTime(target.AddSeconds(seconds).AddTicks(-1)));
        Assert.False(schedule.IsOnTime(target.AddSeconds(seconds)));
    }

    [Theory]
    [InlineData(0,3,30,12)]
    [InlineData(86401,3,30,12)]
    [InlineData(180,-1,30,12)]
    [InlineData(180,28,30,12)]
    [InlineData(180,3,30,31)]
    [InlineData(180,3,30,30)]
    [InlineData(180,27,30,10)]
    [InlineData(180,3,30,2)]
    public void InvalidDurationsCannotArm(int late,int prefetch,int lead,int min)
    {
        var value = new ScheduleOptions { LateToleranceSeconds=late, PrefetchSeconds=prefetch,
            SyncLeadSeconds=lead, MinSyncSeconds=min };
        Assert.Throws<ArgumentException>(() => new SelectionSchedule(DateTimeOffset.UtcNow, TimeProvider.System, value));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2032-04-08 09:00")]
    [InlineData("2032-04-08 09:00:00Z")]
    [InlineData("2032-04-08 24:00:00")]
    public void MissingOrAmbiguousTimeIsRejected(string? input)
    {
        Assert.False(SelectionSchedule.TryParse(input, out _));
    }
}
