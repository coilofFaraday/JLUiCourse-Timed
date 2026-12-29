// Modified for JLUiCourse-Timed, 2026-12-29. See CHANGELOG.md and LICENSE.txt.
using CommunityToolkit.Mvvm.Messaging;
using iCourse.Messages;
using iCourse.Models;
using iCourse.Services;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace iCourse.Helpers;

public partial class JLUiCourseApi(
    Logger logger,
    UserCredentials credentials,
    IDialogService dialogs,
    CourseSelectionEngine selectionEngine,
    IMessenger messenger) : IJLUiCourseApi
{
    private Http client = null!;
    private string username = string.Empty;
    private string password = string.Empty;
    private string uuid = string.Empty;
    private string token = string.Empty;
    private BatchInfo batch = null!;
    private readonly CourseSelectionRunGuard runGuard = new();

    private async Task<string> FetchCaptchaAsync()
    {
        client.SetOrigin("https://icourses.jlu.edu.cn");
        client.SetReferer("https://icourses.jlu.edu.cn/xsxk/profile/index.html");

        const string captchaEndpoint = "xsxk/auth/captcha";

        var result = await client.HttpPostAsync(captchaEndpoint, null);
        var json = JObject.Parse(result);
        uuid = json["data"]?["uuid"]?.ToString() ?? string.Empty;
        var captchaImage = json["data"]?["captcha"]?.ToString() ?? string.Empty;
        return captchaImage[(captchaImage.IndexOf(',') + 1)..];
    }

    public async Task LoginAsync(string username_, string password_)
    {
        if (LoginInProgress) return;
        LoginInProgress = true;
        try { await LoginCoreAsync(username_, password_); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            messenger.Send(new SystemBannerMessage("登录失败，请检查网络后重试。", SystemBannerSeverity.Error));
        }
        finally { LoginInProgress = false; }
    }

    private async Task LoginCoreAsync(string username_, string password_)
    {
        lastPage = [];
        availableBatches = [];
        batch = null!;
        token = string.Empty;
        client = new Http(TimeSpan.FromSeconds(5), logger);
        username = username_;
        password = password_;

        var captchaImage = await FetchCaptchaAsync();
        var captcha = await dialogs.ShowCaptchaAsync(captchaImage);
        if (!string.IsNullOrWhiteSpace(captcha))
        {
            await AttemptLoginAsync(captcha);
        }
    }

    public async Task<List<Course>> QueryCoursesAsync(int index, int pageMaxSize)
    {
        var content = new StringContent(
            $"{{\"teachingClassType\":\"ALLKC\",\"pageNumber\":{index},\"pageSize\":{pageMaxSize},\"orderBy\":\"\",\"teachingClassType\": \"XGKC\"}}",
            Encoding.UTF8, "application/json");
        var response = await client.HttpPostAsync("xsxk/elective/jlu/clazz/list", content);
        return ParseCourseListResponse(response);
    }

    public async Task<List<Course>> QueryCoursesAsync(int index, int pageMaxSize, string key)
    {
        var content = new StringContent(
            $"{{\"teachingClassType\":\"ALLKC\",\"pageNumber\":{index},\"pageSize\":{pageMaxSize},\"orderBy\":\"\",\"teachingClassType\": \"XGKC\",\"KEY\":\"{key}\"}}",
            Encoding.UTF8, "application/json");
        var response = await client.HttpPostAsync("xsxk/elective/jlu/clazz/list", content);
        return ParseCourseListResponse(response);
    }

    public async Task AddToFavoritesAsync(Course course)
    {
        client.SetReferer("https://icourses.jlu.edu.cn/xsxk/elective/grablessons?batchId=" + batch.batchId);
        client.SetOrigin("https://icourses.jlu.edu.cn");

        var response = await client.HttpPostAsync("xsxk/sc/clazz/add", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            {"clazzId", course.CourseId},
            {"secretVal", course.SecretVal},
            {"clazzType", "XGKC"}
        }));

        if (response.StartsWith('<'))
        {
            logger.WriteLine("添加失败!");
            return;
        }

        var json = JObject.Parse(response);
        if (json["code"]?.ToObject<int>() == 200)
        {
            logger.WriteLine("已添加课程到收藏");
        }
    }

    public Task SetBatchIdAsync(BatchInfo batch) => ApplyBatchAsync(batch, CancellationToken.None, singleAttempt: false);

    private async Task ApplyBatchAsync(BatchInfo batch, CancellationToken ct, bool singleAttempt = true)
    {
        client.SetOrigin("https://icourses.jlu.edu.cn");
        client.SetReferer("https://icourses.jlu.edu.cn/xsxk/profile/index.html");
        client.AddHeader("Authorization", token);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            {"batchId", batch.batchId}
        });
        var previous = this.batch;
        this.batch = null!;
        lastPage = [];
        var response = singleAttempt
            ? await client.PostOnceAsync("xsxk/elective/user", form, ct)
            : await client.HttpPostAsync("xsxk/elective/user", form);
        var json = JObject.Parse(response);
        if (json["code"]?.ToObject<int>() != 200)
        {
            this.batch = previous;
            var message = json["msg"]?.ToString() ?? "服务器未返回原因";
            logger.WriteLine("设置选课批次失败");
            messenger.Send(new SystemBannerMessage(
                $"选课批次设置失败：{message}",
                SystemBannerSeverity.Error));
            return;
        }

        client.SetReferer("https://icourses.jlu.edu.cn/xsxk/profile/index.html");
        var path = "xsxk/elective/grablessons?batchId=" + Uri.EscapeDataString(batch.batchId);
        if (singleAttempt) await client.GetOnceAsync(path, ct);
        else await client.HttpGetAsync(path);
        this.batch = batch;
        credentials.LastBatchId = batch.batchId;
        logger.WriteLine("选课批次设置成功");
        messenger.Send(new SetBatchFinishedMessage(batch));
        if (Interlocked.Exchange(ref keepAliveStarted, 1) == 0) KeepOnline();
    }

    private volatile SelectionSchedule? activeSchedule;
    private int selecting;
    private int offline;

    public Task StartSelectClassAsync() => RunAsync(null);

    public Task ScheduleAsync(DateTimeOffset target, ScheduleOptions? options = null) =>
        RunAsync(new SelectionSchedule(target.ToOffset(SelectionSchedule.Beijing), TimeProvider.System, options));

    private void Notify(string text, bool waiting = true) =>
        messenger.Send(new ScheduleNotice(text, waiting));

    private async Task RunAsync(SelectionSchedule? schedule)
    {
        if (!runGuard.TryBegin(out var runToken))
        {
            messenger.Send(new SystemBannerMessage(
                "选课任务正在进行中",
                SystemBannerSeverity.Warning));
            return;
        }

        var wasCancelled = false;
        try
        {
            if (Volatile.Read(ref offline) != 0)
                throw new FavoriteCoursesException("登录已失效，请重新登录");
            activeSchedule = schedule;
            if (schedule is not null)
            {
                if (schedule.Remaining <= TimeSpan.Zero) throw new MissedStartException();
                void Countdown(TimeSpan left) =>
                    Notify($"已设定 {schedule.Target:MM-dd HH:mm:ss}  ·  剩余 {Math.Ceiling(left.TotalSeconds):N0} 秒");
                messenger.Send(new ClockStatusMessage(schedule.Options.NetworkSync
                    ? $"计划在目标前 {schedule.Options.SyncLeadSeconds} 秒校时"
                    : "自动校时已关闭，按本机时间计时"));
                await schedule.WaitUntilAsync(schedule.SyncLead, Countdown, runToken).ConfigureAwait(false);
                if (schedule.Options.NetworkSync)
                    messenger.Send(new ClockStatusMessage("正在核对时间源…"));
                var syncStatus = await schedule.LockClockAsync(runToken).ConfigureAwait(false);
                messenger.Send(new ClockStatusMessage(syncStatus));
                logger.WriteLine(syncStatus);
                await schedule.WaitUntilAsync(schedule.Lead, Countdown, runToken).ConfigureAwait(false);
                if (schedule.UntilExpiry <= TimeSpan.Zero) throw new MissedStartException();
                Notify("正在读取收藏并检查登录状态…");
            }

            Interlocked.Exchange(ref selecting, 1);
            var stamp = System.Diagnostics.Stopwatch.GetTimestamp();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(runToken);
            if (schedule is not null)
            {
                var budget = schedule.UntilExpiry;
                if (budget <= TimeSpan.Zero) throw new MissedStartException();
                deadline.CancelAfter(budget);
            }
            var courses = await GetFavoriteCoursesAsync(deadline.Token, schedule is not null).ConfigureAwait(false);
            deadline.CancelAfter(Timeout.InfiniteTimeSpan);
            var readMs = System.Diagnostics.Stopwatch.GetElapsedTime(stamp).TotalMilliseconds;
            runToken.ThrowIfCancellationRequested();

            if (courses.Count == 0)
            {
                messenger.Send(new CourseSelectionRunStartedMessage(
                    Array.Empty<CourseSelectionSnapshot>()));
                messenger.Send(new SystemBannerMessage(
                    "收藏中没有可选课程",
                    SystemBannerSeverity.Warning));
                return;
            }

            if (schedule is not null)
            {
                if (schedule.UntilExpiry <= TimeSpan.Zero)
                    throw new MissedStartException();
                Notify($"已就绪  ·  {courses.Count} 门收藏  ·  读取耗时 {readMs:F0} ms  ·  等待 {schedule.Target:HH:mm:ss}");
            }
            var transport = new CourseSelectionHttpTransport(client, batch.batchId)
            {
                Schedule = schedule,
                Release = schedule?.ReleaseAsync(runToken),
                Dispatched = at => Notify($"首发 {at:HH:mm:ss.fff}  ·  等待响应", false),
                FirstResponse = (at, elapsed) =>
                {
                    var timing = $"首发 {at:HH:mm:ss.fff}  ·  首次响应 {elapsed.TotalMilliseconds:F0} ms  ·  读取收藏 {readMs:F0} ms";
                    Notify(timing, false);
                    logger.WriteLine(timing);
                }
            };
            var snapshot = new CourseSelectionRunStartedMessage(
                courses.Select(CourseSelectionSnapshot.Waiting).ToList());
            messenger.Send(snapshot);
            var results = await selectionEngine.RunAsync(
                courses,
                transport,
                update =>
                {
                    if (update.State == CourseSelectionState.Racing && schedule?.Remaining > TimeSpan.Zero)
                        return;
                    messenger.Send(new CourseSelectionStatusChangedMessage(update));
                },
                runToken);

            wasCancelled = runToken.IsCancellationRequested;
            LogSelectionResults(results, wasCancelled);
        }
        catch (MissedStartException)
        {
            messenger.Send(new CourseSelectionRunStartedMessage([]));
            messenger.Send(new SystemBannerMessage("已错过允许的启动时间，未提交选课。", SystemBannerSeverity.Warning));
        }
        catch (OperationCanceledException) when (!runToken.IsCancellationRequested && schedule is not null)
        {
            messenger.Send(new SystemBannerMessage("读取收藏超时，定时任务未提交。", SystemBannerSeverity.Error));
        }
        catch (OperationCanceledException) when (runToken.IsCancellationRequested)
        {
            wasCancelled = true;
            logger.WriteLine("选课任务已取消");
        }
        catch (FavoriteCoursesException exception)
        {
            logger.WriteLine($"读取收藏失败: {exception.GetType().Name}");
            messenger.Send(new SystemBannerMessage(
                $"读取收藏失败：{exception.Message}",
                SystemBannerSeverity.Error));
        }
        catch (Exception exception)
        {
            logger.WriteLine($"选课任务异常: {exception.GetType().Name}");
            messenger.Send(new SystemBannerMessage(
                "选课任务发生异常，请查看日志",
                SystemBannerSeverity.Error));
        }
        finally
        {
            wasCancelled |= runToken.IsCancellationRequested;
            activeSchedule = null;
            Interlocked.Exchange(ref selecting, 0);
            runGuard.Complete();
            messenger.Send(new CourseSelectionRunCompletedMessage(wasCancelled));
        }
    }

    public void StopSelectClass() => runGuard.Cancel();

    private void LogSelectionResults(
        IReadOnlyList<CourseSelectionSnapshot> results,
        bool wasCancelled)
    {
        foreach (var result in results)
        {
            logger.WriteLine(
                $"课程状态: {result.State}, 尝试 {result.AttemptCount} 次");
        }

        logger.WriteLine(
            $"选课{(wasCancelled ? "已取消" : "完成")}：" +
            $"成功 {results.Count(result => result.State == CourseSelectionState.Succeeded)}，" +
            $"失败 {results.Count(result => result.State == CourseSelectionState.Failed)}，" +
            $"取消 {results.Count(result => result.State == CourseSelectionState.Cancelled)}");
    }

    private List<Course> ParseCourseListResponse(string response)
    {
        if (response.StartsWith('<'))
        {
            logger.WriteLine("查询失败!");
            return [];
        }

        var json = JObject.Parse(response);

        if (json["code"]?.ToObject<int>() != 200)
        {
            logger.WriteLine("查询失败!");
            return [];
        }

        var courses = json["data"]?["rows"]?.ToList() ?? [];
        return courses.Select(course => new Course(course)).ToList();
    }

    private async Task AttemptLoginAsync(string captcha)
    {
        var response = await PostLoginAsync(captcha);
        var json = JObject.Parse(response);

        var code = json["code"]?.ToObject<int>() ?? 0;
        var msg = json["msg"]?.ToString() ?? string.Empty;

        if (msg == "验证码错误")
        {
            logger.WriteLine($"登录响应码: {code}");
            messenger.Send(new SystemBannerMessage(
                "验证码错误，请重新输入",
                SystemBannerSeverity.Warning));
            await LoginCoreAsync(username, password);
            return;
        }

        if (code == 200 && json.ContainsKey("data"))
        {
            logger.WriteLine($"登录响应码: {code}");

            token = json["data"]?["token"]?.ToString() ?? string.Empty;

            messenger.Send(new LoginSuccessMessage());

            var batchInfos = GetBatchInfo(json);
            availableBatches = batchInfos;
            if (credentials.AutoSelectBatch && !string.IsNullOrEmpty(credentials.LastBatchId))
            {
                var matchedBatch = batchInfos.FirstOrDefault(batchInfo => batchInfo.batchId == credentials.LastBatchId);
                if (matchedBatch is not null)
                {
                    await SetBatchIdAsync(matchedBatch);
                    return;
                }
            }

            var selectedBatch = await dialogs.SelectBatchAsync(batchInfos);
            if (selectedBatch is not null)
            {
                await SetBatchIdAsync(selectedBatch);
            }

            return;
        }

        logger.WriteLine($"登录错误码: {code}");
        messenger.Send(new SystemBannerMessage(
            string.IsNullOrWhiteSpace(msg) ? "登录失败" : $"登录失败：{msg}",
            SystemBannerSeverity.Error));
    }

    private async Task<string> PostLoginAsync(string captcha)
    {
        var encryptedPassword = await new EncryptHelper(client).EncryptWithAesAsync(password);
        return await client.HttpPostAsync("xsxk/auth/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            {"loginname", username},
            {"password", encryptedPassword},
            {"captcha", captcha},
            {"uuid", uuid}
        }));
    }

    private static List<BatchInfo> GetBatchInfo(JObject loginResponse)
    {
        var batchInfos = new List<BatchInfo>();
        loginResponse["data"]?["student"]?["electiveBatchList"]?.ToList().ForEach(batch =>
        {
            var batchInfo = new BatchInfo
            {
                batchId = batch["code"]?.ToString() ?? string.Empty,
                batchName = batch["name"]?.ToString() ?? string.Empty,
                beginTime = batch["beginTime"]?.ToString() ?? string.Empty,
                endTime = batch["endTime"]?.ToString() ?? string.Empty,
                tacticName = batch["tacticName"]?.ToString() ?? string.Empty,
                noSelectReason = batch["noSelectReason"]?.ToString() ?? string.Empty,
                typeName = batch["typeName"]?.ToString() ?? string.Empty,
                canSelect = batch["canSelect"]?.ToString() != "0"
            };
            batchInfos.Add(batchInfo);
        });
        return batchInfos;
    }

    private async Task<List<Course>> GetFavoriteCoursesAsync(CancellationToken token, bool once)
    {
        var coursesList = new List<Course>();

        client.SetReferer("https://icourses.jlu.edu.cn/xsxk/elective/grablessons?batchId=" + batch.batchId);
        var response = once
            ? await client.ReadFavoritesOnceAsync(token).ConfigureAwait(false)
            : await client.HttpPostAsync("xsxk/sc/clazz/list", null, token).ConfigureAwait(false);
        if (response.TrimStart().StartsWith('<'))
            throw new FavoriteCoursesException("登录可能已失效，请重新登录");
        var json = JObject.Parse(response);

        if (json["code"]?.ToObject<int>() != 200)
        {
            var message = json["msg"]?.ToString() ?? "服务器未返回原因";
            throw new FavoriteCoursesException(message);
        }

        var courses = json["data"];
        if (courses is not null)
        {
            foreach (var course in courses)
            {
                coursesList.Add(new Course(course));
            }
        }

        logger.WriteLine($"收藏课程数: {coursesList.Count}");
        return coursesList;
    }

    private sealed class FavoriteCoursesException(string message) : Exception(message);

    private void KeepOnline()
    {
        // Leave the shared connection available during prefetch and selection.
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
            while (await timer.WaitForNextTickAsync())
            {
                if (Volatile.Read(ref selecting) != 0 ||
                    (activeSchedule is { } plan && plan.Remaining <= TimeSpan.FromSeconds(10)))
                    continue;

                try
                {
                    var body = await client.ReadFavoritesOnceAsync(CancellationToken.None);
                    if (!body.TrimStart().StartsWith('<') &&
                        JObject.Parse(body)["code"]?.ToString() is not ("401" or "403"))
                        continue;
                }
                catch (HttpRequestException e) when (e.StatusCode is
                    System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden) { }
                catch (Exception e)
                {
                    logger.WriteLine($"保活检查失败 {e.GetType().Name}");
                    continue;
                }
                Interlocked.Exchange(ref offline, 1);
                StopSelectClass();
                messenger.Send(new SystemBannerMessage("登录已失效，请重新打开客户端并登录。", SystemBannerSeverity.Error));
                await dialogs.ShowMessageAsync("掉线提醒", "登录失效，定时已取消。请重新打开客户端并登录。");
                return;
            }
        });
    }
}
