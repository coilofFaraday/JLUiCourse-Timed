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
        Assert.True(schedule.IsOnTime(target.AddSeconds(1).AddTicks(-1)));
        Assert.False(schedule.IsOnTime(target.AddSeconds(1)));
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
