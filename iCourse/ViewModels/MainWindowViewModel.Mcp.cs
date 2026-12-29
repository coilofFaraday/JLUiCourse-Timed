// JLUiCourse-Timed, 2026-12-29. GPLv3, see LICENSE.txt.
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using iCourse.Services;
using iCourse.Helpers;
using CommunityToolkit.Mvvm.Input;

namespace iCourse.ViewModels;

public partial class MainWindowViewModel
{
    [ObservableProperty] private bool mcpEnabled;
    [ObservableProperty] private bool mcpControlEnabled;
    [ObservableProperty] private string mcpStatus = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStartSelection))]
    [NotifyCanExecuteChangedFor(nameof(StartSelectCourseCommand))]
    [NotifyCanExecuteChangedFor(nameof(ArmScheduleCommand))]
    private bool mcpBusy;
    public bool SupportsMcp => OperatingSystem.IsWindows();
    private McpBridge? bridge;
    internal string? McpPipeName { get; set; }
    private bool BatchReady => AreAfterLoginButtonsVisible &&
        (api is not JLUiCourseApi client || (client.HasBatch && !client.Offline));

    partial void OnMcpEnabledChanged(bool value)
    {
        McpControlEnabled = false;
        bridge?.Dispose();
        bridge = null;
        McpStatus = string.Empty;
        if (!value) return;
        try
        {
            bridge = new McpBridge(
                async (request, ct) =>
                {
                    var execution = await Dispatcher.UIThread.InvokeAsync(
                        () => HandleMcpAsync(request, ct), DispatcherPriority.Normal, ct);
                    return await execution;
                },
                () => Dispatcher.UIThread.Post(DisableMcp), McpPipeName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            DisableMcp();
        }
    }

    private void DisableMcp()
    {
        McpEnabled = false;
        McpStatus = "无法启用 MCP，请检查是否已有其他窗口启用。";
    }

    // All commands are validated again in the GUI, even for a direct local pipe client.
    internal async Task<McpReply> HandleMcpAsync(McpRequest request, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!McpEnabled) return new(false, "本机 MCP 未启用。");
        if (request.Tool == "get_status")
            return new(true, "客户端状态", new
            {
                batchReady = BatchReady,
                mode = IsScavengeMode ? "scavenge" : "rush",
                controlEnabled = McpControlEnabled,
                state = IsArmed ? "waiting" : IsSelectionRunning ? "running" : "idle",
                target = IsArmed ? ScheduleText : null,
                scheduleSettings = new
                {
                    lateToleranceSeconds = options.LateToleranceSeconds,
                    prefetchSeconds = options.PrefetchSeconds,
                    networkSync = options.NetworkSync,
                    syncLeadSeconds = options.SyncLeadSeconds,
                    minSyncSeconds = options.MinSyncSeconds
                },
                total = TotalCount, running = RunningCount, succeeded = SucceededCount, failed = FailedCount
            });

        if (request.Tool == "get_results")
            return new(true, "最近一轮结果", CourseStatuses.Select(c => new
                { id = c.CourseId, name = c.CourseName, state = c.StateText, attempts = c.AttemptCount,
                    elapsed = c.ElapsedText }).ToArray());
        var client = api as JLUiCourseApi;
        if (request.Tool == "list_batches" && client is not null) return client.Batches();
        bool read = request.Tool is "list_favorites" or "search_courses" or "test_clock";
        if (!read && (!McpControlEnabled || !request.Confirm))
            return new(false, "需在客户端允许 MCP 控制，并明确确认本次操作。");
        if (EditingSchedule) return new(false, "请先在窗口保存或取消定时设置。");
        if (McpBusy || client?.LoginInProgress == true) return new(false, "正在处理其他请求。");
        if (request.Tool == "stop_selection")
        {
            if (!IsSelectionRunning || IsArmed) return new(false, "当前没有进行中的选课。等待中的定时请用 cancel_schedule。");
            StopSelectCourse();
            return new(true, "已请求停止，不撤回已发出的请求。");
        }
        if (request.Tool != "cancel_schedule" && IsSelectionRunning)
            return new(false, "已有任务，不能重复启动或更改设置。");
        if (request.Tool == "request_login")
        {
            if (!CanLogin || string.IsNullOrWhiteSpace(Username)
                || string.IsNullOrWhiteSpace(Password))
                return new(false, "请检查登录状态，账号和密码仅在窗口中填写。");
            _ = Login();
            return new(true, "已请求登录，请在窗口完成验证码和批次选择。");
        }
        if (request.Tool == "set_mode" && request.Target is "rush" or "scavenge")
        {
            IsScavengeMode = request.Target == "scavenge";
            return new(true, "模式已设置。", new { mode = request.Target });
        }
        if (request.Tool == "test_clock")
        {
            var sample = await NetworkClock.ReadAsync(TimeProvider.System, ct);
            return new(true, sample.Status);
        }
        if (request.Tool is "select_batch" or "add_favorite" or "search_courses" or "list_favorites")
        {
            if (client is null) return new(false, "当前会话不支持课程操作。");
            McpBusy = true;
            try { return await client.CatalogAsync(request, ct); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return new(false, "无法确认操作结果，请检查登录状态和当前批次，不要直接重试。");
            }
            finally { McpBusy = false; }
        }
        if (request.Tool == "start_selection")
        {
            if (!CanStartSelection || client?.Offline == true || !StartSelectCourseCommand.CanExecute(null))
                return new(false, "请先登录并选择批次。");
            _ = ObserveScheduleAsync(StartSelectCourseCommand.ExecuteAsync(null));
            return new(true, "已调用开始选课，请查询状态及结果。");
        }
        if (!SelectionSchedule.TryParse(request.Target, out var target))
            return new(false, "时间格式错误。");
        if (request.Tool == "cancel_schedule")
        {
            if (!IsSelectionRunning || !IsArmed || !SelectionSchedule.TryParse(ScheduleText, out var current)
                || target != current)
                return new(false, "没有匹配的待执行计划。");
            StopSelectCourse();
            return new(true, "已请求取消，请查询状态确认。");
        }
        if (request.Tool != "arm_schedule" || !CanStartSelection || client?.Offline == true || !ArmScheduleCommand.CanExecute(null)
            || target <= DateTimeOffset.UtcNow)
            return new(false, "请确认已选择批次、当前空闲且所填时间在未来。");
        ScheduleText = request.Target!.Trim();
        _ = ObserveScheduleAsync(ArmScheduleCommand.ExecuteAsync(null));
        return IsArmed
            ? new(true, "定时已启用，尚未确认选课结果。", new { target = ScheduleText })
            : new(false, "未确认计划已启用，请检查主窗口。");
    }

    private async Task ObserveScheduleAsync(Task run)
    {
        try { await run; }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            McpStatus = "选课任务出现异常，请核对客户端与校方系统。";
        }
    }
}
