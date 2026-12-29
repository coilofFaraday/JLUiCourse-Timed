// Modified for JLUiCourse-Timed, 2026-12-29. See CHANGELOG.md and LICENSE.txt.
using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using CommunityToolkit.Mvvm.Messaging;
using iCourse.Helpers;
using iCourse.Messages;
using iCourse.Models;
using iCourse.Services;
using iCourse.Tests.Fakes;

namespace iCourse.Tests.Helpers;

public sealed class JLUiCourseApiTests
{
    [Fact]
    public async Task McpCatalogLimitsFavoritesToLatestResultsAndHidesSecrets()
    {
        var handler = new StaticResponseHandler("""
            {"code":200,"data":{"rows":[{"KCM":"Sample","KXH":"01","SKJS":"teacher","XQ":"campus","YPSJDD":"time",
            "KCXZ":"选修","JXBID":"J1","secretVal":"hidden-value"}]}}
            """);
        using var fixture = CreateFixture(handler);
        var api = fixture.Api;
        var add = new McpRequest("add_favorite", "J1", true);
        Assert.False((await api.CatalogAsync(add, default)).Ok);
        var page = await api.CatalogAsync(new("search_courses", "Sam\"ple"), default);
        Assert.True(page.Ok);
        var payload = System.Text.Json.JsonSerializer.Serialize(page.Data);
        Assert.Contains("Sample", payload);
        Assert.DoesNotContain("hidden-value", payload);
        Assert.DoesNotContain("test-token", payload);
        Assert.False((await api.CatalogAsync(add with { Confirm = false }, default)).Ok);
        Assert.True((await api.CatalogAsync(add, default)).Ok);
        Assert.False((await api.CatalogAsync(add, default)).Ok);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task SetBatchIdAsync_BusinessFailurePreservesBatchAndDoesNotInitializeSelection()
    {
        var handler = new StaticResponseHandler("{\"code\":500,\"msg\":\"该批次尚未开放\"}");
        using var fixture = CreateFixture(handler);
        var previousBatch = typeof(JLUiCourseApi).GetField("batch", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(fixture.Api);

        await fixture.Api.SetBatchIdAsync(new BatchInfo { batchId = "rejected-batch" });

        var banner = Assert.Single(fixture.Banners);
        Assert.Equal("选课批次设置失败：该批次尚未开放", banner.Text);
        Assert.Equal(SystemBannerSeverity.Error, banner.Severity);
        Assert.Same(previousBatch, typeof(JLUiCourseApi).GetField("batch", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(fixture.Api));
        Assert.Equal("/xsxk/elective/user", Assert.Single(handler.Paths));
    }

    [Fact]
    public async Task StartSelectClassAsync_StopCancelsFavoritePrefetchAndCompletesOnce()
    {
        var handler = new ReleasableFavoriteHandler();
        using var fixture = CreateFixture(handler);

        var run = fixture.Api.StartSelectClassAsync();
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(1));
        fixture.Api.StopSelectClass();

        try
        {
            var completed = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(1)));
            Assert.Same(run, completed);
            await run;
        }
        finally
        {
            handler.Release.TrySetResult();
            await run.WaitAsync(TimeSpan.FromSeconds(1));
        }

        Assert.Equal(1, handler.CallCount);
        Assert.True(handler.SawCancellation);
        var completion = Assert.Single(fixture.Completed);
        Assert.True(completion.WasCancelled);
    }

    [Fact]
    public async Task StartSelectClassAsync_FavoriteBusinessFailureSendsSpecificError()
    {
        var handler = new StaticResponseHandler(
            "{\"code\":500,\"msg\":\"收藏服务不可用\"}");
        using var fixture = CreateFixture(handler);

        await fixture.Api.StartSelectClassAsync();

        var banner = Assert.Single(fixture.Banners);
        Assert.Equal("读取收藏失败：收藏服务不可用", banner.Text);
        Assert.Equal(SystemBannerSeverity.Error, banner.Severity);
        Assert.Single(fixture.Completed);
    }

    [Fact]
    public async Task StartSelectClassAsync_EmptyFavoritesClearsRowsBeforeWarningAndCompletion()
    {
        var handler = new StaticResponseHandler(
            "{\"code\":200,\"data\":[]}");
        using var fixture = CreateFixture(handler);

        await fixture.Api.StartSelectClassAsync();

        var started = Assert.Single(fixture.Started);
        Assert.Empty(started.Snapshots);
        var banner = Assert.Single(fixture.Banners);
        Assert.Equal("收藏中没有可选课程", banner.Text);
        Assert.Equal(SystemBannerSeverity.Warning, banner.Severity);
        var completed = Assert.Single(fixture.Completed);
        Assert.False(completed.WasCancelled);
        Assert.Equal(["started", "banner", "completed"], fixture.Events);
        Assert.Equal(1, handler.CallCount);
        Assert.Equal("/xsxk/sc/clazz/list", Assert.Single(handler.Paths));
    }


    private sealed class LocalHandler(int latency = 80) : HttpMessageHandler
    {
        public ConcurrentQueue<DateTimeOffset> Writes { get; } = new();
        public ConcurrentQueue<DateTimeOffset> Reads { get; } = new();
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken ct)
        {
            var now = DateTimeOffset.UtcNow;
            if (request.RequestUri!.AbsolutePath == "/xsxk/sc/clazz/list")
            {
                Reads.Enqueue(now);
                await Task.Delay(latency, ct);
                return Response("""
                    {"code":200,"data":[
                      {"KCM":"A","KXH":"01","SKJS":"","XQ":"","YPSJDD":"","secretVal":"test","JXBID":"A","KCXZ":"选修"},
                      {"KCM":"B","KXH":"01","SKJS":"","XQ":"","YPSJDD":"","secretVal":"test","JXBID":"B","KCXZ":"选修"}
                    ]}
                    """);
            }
            Assert.Equal("/xsxk/sc/clazz/addxk", request.RequestUri.AbsolutePath);
            Writes.Enqueue(now);
            await Task.Delay(20, ct);
            return Response("""{"code":200,"msg":"模拟成功"}""");
        }
    }

    [Fact]
    public async Task LocalLatency()
    {
        var samples = new List<double>();
        for (int i = 0; i < 10; i++)
        {
            var local = new LocalHandler();
            using var fixture = CreateFixture(local);
            var at = DateTimeOffset.UtcNow.AddMilliseconds(450);
            await fixture.Api.ScheduleAsync(at).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Single(local.Reads);
            Assert.NotEmpty(local.Writes);
            Assert.True(local.Reads.Single() < at);
            Assert.Equal(2, local.Writes.Count);
            Assert.All(local.Writes, t => Assert.True(t >= at && t < at.AddSeconds(1)));
            var ms = (local.Writes.Min() - at).TotalMilliseconds;
            Assert.InRange(ms, 0, 999);
            samples.Add(ms);
        }
        System.Console.WriteLine("FIRST_MS " + string.Join(", ",samples.Select(x => x.ToString("F3", System.Globalization.CultureInfo.InvariantCulture))));
    }


    [Fact]
    public async Task Schedule_PrefetchesInsideLeadAndRejectsAnotherStart()
    {
        var handler = new LocalHandler(60);
        using var fixture = CreateFixture(handler);
        var target = DateTimeOffset.UtcNow.AddMilliseconds(3480);
        var run = fixture.Api.ScheduleAsync(target);
        await fixture.Api.StartSelectClassAsync();
        await fixture.Api.ScheduleAsync(target);
        await run.WaitAsync(TimeSpan.FromSeconds(7));
        Assert.InRange((target - Assert.Single(handler.Reads)).TotalMilliseconds, 1, 3000);
        Assert.Equal(2, handler.Writes.Count);
        Assert.All(handler.Writes, at => Assert.InRange((at - target).TotalMilliseconds, 0, 999.999));
        Assert.Single(fixture.Completed);
        Assert.Equal(2, fixture.Banners.Count);
    }

    [Fact]
    public async Task Schedule_MissedTargetDoesNotTouchNetwork()
    {
        var handler = new LocalHandler();
        using var fixture = CreateFixture(handler);
        await fixture.Api.ScheduleAsync(DateTimeOffset.UtcNow.AddSeconds(-1));
        Assert.Empty(handler.Reads);
        Assert.Empty(handler.Writes);
        Assert.Contains("错过", Assert.Single(fixture.Banners).Text);
    }

    [Fact]
    public async Task Schedule_CancelWhileWaitingDoesNotReadOrWrite()
    {
        var handler = new LocalHandler();
        using var fixture = CreateFixture(handler);
        var run = fixture.Api.ScheduleAsync(DateTimeOffset.UtcNow.AddMinutes(10));
        fixture.Api.StopSelectClass();
        await run.WaitAsync(TimeSpan.FromSeconds(1));
        Assert.Empty(handler.Reads);
        Assert.Empty(handler.Writes);
        Assert.True(Assert.Single(fixture.Completed).WasCancelled);
    }

    [Fact]
    public async Task Schedule_CancelAfterStagingDoesNotSend()
    {
        var handler = new LocalHandler(10);
        using var fixture = CreateFixture(handler);
        var run = fixture.Api.ScheduleAsync(DateTimeOffset.UtcNow.AddSeconds(2));
        await Task.Delay(200);
        Assert.Single(fixture.Started);
        fixture.Api.StopSelectClass();
        await run.WaitAsync(TimeSpan.FromSeconds(1));
        Assert.Empty(handler.Writes);
        Assert.True(Assert.Single(fixture.Completed).WasCancelled);
    }

    [Fact]
    public async Task Schedule_DefaultAcceptsDelayedReadWithoutWaitingForDeadline()
    {
        var handler = new LocalHandler(1650);
        using var fixture = CreateFixture(handler);
        var target = DateTimeOffset.UtcNow.AddMilliseconds(300);
        await fixture.Api.ScheduleAsync(target).WaitAsync(TimeSpan.FromSeconds(6));
        Assert.Single(handler.Reads);
        Assert.Equal(2, handler.Writes.Count);
        Assert.All(handler.Writes, t => Assert.True(t >= target.AddSeconds(1)));
    }

    [Fact]
    public async Task Schedule_ZeroPrefetchWaitsUntilTargetToRead()
    {
        var handler = new LocalHandler(10);
        using var fixture = CreateFixture(handler);
        var target = DateTimeOffset.UtcNow.AddMilliseconds(350);
        await fixture.Api.ScheduleAsync(target, new ScheduleOptions { PrefetchSeconds = 0, NetworkSync = false });
        Assert.True(Assert.Single(handler.Reads) >= target);
        Assert.Equal(2, handler.Writes.Count);
    }

    [Fact]
    public async Task Schedule_OneSecondLimitStillCancelsSlowRead()
    {
        var handler = new LocalHandler(2300);
        using var fixture = CreateFixture(handler);
        await fixture.Api.ScheduleAsync(DateTimeOffset.UtcNow.AddMilliseconds(300), new ScheduleOptions { LateToleranceSeconds = 1 });
        Assert.Single(handler.Reads);
        Assert.Empty(handler.Writes);
        Assert.Contains("超时", Assert.Single(fixture.Banners).Text);
    }

    [Theory]
    [InlineData("<html>Login</html>")]
    [InlineData("""{"code":200,"data":[]}""")]
    [InlineData("""{"code":403,"msg":"请登录"}""")]
    public async Task Schedule_InvalidSessionOrEmptyListDoesNotSend(string response)
    {
        var handler = new StaticResponseHandler(response);
        using var fixture = CreateFixture(handler);
        await fixture.Api.ScheduleAsync(DateTimeOffset.UtcNow.AddSeconds(2));
        Assert.Equal("/xsxk/sc/clazz/list", Assert.Single(handler.Paths));
        Assert.Single(fixture.Banners);
    }

    [Fact]
    public void Beijing_IndependentOfWorkstationZone()
    {
        Assert.True(SelectionSchedule.TryParse("2026-12-30 08:59:40", out var at));
        Assert.Equal(new DateTimeOffset(2026,12,30,0,59,40,TimeSpan.Zero), at);
        var plan = new SelectionSchedule(at, TimeProvider.System);
        Assert.False(plan.IsOnTime(at.AddTicks(-1)));
        Assert.True(plan.IsOnTime(at));
        Assert.True(plan.IsOnTime(at.AddMilliseconds(999)));
        Assert.True(plan.IsOnTime(at.AddSeconds(1)));
        Assert.False(plan.IsOnTime(at.AddSeconds(180)));
        Assert.False(SelectionSchedule.TryParse("2026-02-30 08:59:40", out _));
    }

    private static ApiFixture CreateFixture(HttpMessageHandler handler)
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "Logs"));
        var paths = new FakeAppPaths(root);
        var logger = new Logger(paths);
        logger.Initialize();
        var messenger = new StrongReferenceMessenger();
        var api = new JLUiCourseApi(
            logger,
            new UserCredentials(paths),
            new FakeDialogService(),
            new CourseSelectionEngine(
                new CourseSelectionResponseClassifier(),
                new AggressiveCourseSelectionDelay(),
                new CourseSelectionOptions()),
            messenger);
        var http = new Http(TimeSpan.FromSeconds(5), logger, handler);
        SetPrivateField(api, "client", http);
        SetPrivateField(api, "token", "test-token");
        SetPrivateField(api, "batch", new BatchInfo { batchId = "batch" });
        return new ApiFixture(api, http, logger, messenger);
    }

    private static void SetPrivateField<T>(JLUiCourseApi api, string name, T value)
    {
        var field = typeof(JLUiCourseApi).GetField(
            name,
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Missing field {name}.");
        field.SetValue(api, value);
    }

    private sealed class ApiFixture : IDisposable
    {
        private readonly object recipient = new();
        private readonly Http http;
        private readonly Logger logger;
        private readonly IMessenger messenger;

        public ApiFixture(
            JLUiCourseApi api,
            Http http,
            Logger logger,
            IMessenger messenger)
        {
            Api = api;
            this.http = http;
            this.logger = logger;
            this.messenger = messenger;
            messenger.Register<SystemBannerMessage>(
                recipient,
                (_, message) =>
                {
                    Banners.Enqueue(message);
                    Events.Enqueue("banner");
                });
            messenger.Register<CourseSelectionRunStartedMessage>(
                recipient,
                (_, message) =>
                {
                    Started.Enqueue(message);
                    Events.Enqueue("started");
                });
            messenger.Register<CourseSelectionRunCompletedMessage>(
                recipient,
                (_, message) =>
                {
                    Completed.Enqueue(message);
                    Events.Enqueue("completed");
                });
        }

        public JLUiCourseApi Api { get; }

        public ConcurrentQueue<SystemBannerMessage> Banners { get; } = new();

        public ConcurrentQueue<CourseSelectionRunStartedMessage> Started { get; } = new();

        public ConcurrentQueue<CourseSelectionRunCompletedMessage> Completed { get; } = new();

        public ConcurrentQueue<string> Events { get; } = new();

        public void Dispose()
        {
            messenger.UnregisterAll(recipient);
            http.Dispose();
            logger.Dispose();
        }
    }

    private sealed class ReleasableFavoriteHandler : HttpMessageHandler
    {
        private int callCount;

        public int CallCount => Volatile.Read(ref callCount);

        public TaskCompletionSource Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool SawCancellation { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref callCount);
            Started.TrySetResult();
            var cancellation = Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            var completed = await Task.WhenAny(cancellation, Release.Task);
            if (completed == cancellation)
            {
                try
                {
                    await cancellation;
                }
                catch (OperationCanceledException)
                {
                    SawCancellation = true;
                    throw;
                }
            }

            return Response("{\"code\":200,\"data\":[]}");
        }
    }

    private sealed class StaticResponseHandler(string body) : HttpMessageHandler
    {
        private int callCount;

        public int CallCount => Volatile.Read(ref callCount);

        public ConcurrentQueue<string> Paths { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref callCount);
            Paths.Enqueue(request.RequestUri?.AbsolutePath ?? string.Empty);
            return Task.FromResult(Response(body));
        }
    }

    private static HttpResponseMessage Response(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private sealed class FakeDialogService : IDialogService
    {
        public Task ShowMessageAsync(string title, string message) => Task.CompletedTask;
        public Task<string?> ShowCaptchaAsync(string base64Image) => Task.FromResult<string?>(null);
        public Task<BatchInfo?> SelectBatchAsync(IReadOnlyList<BatchInfo> batches) => Task.FromResult<BatchInfo?>(null);
        public Task ShowQueryCoursesAsync() => Task.CompletedTask;
    }

    private sealed class FakeAppLifetime : IAppLifetime
    {
        public void Shutdown()
        {
        }

        public void Restart()
        {
        }
    }
}
