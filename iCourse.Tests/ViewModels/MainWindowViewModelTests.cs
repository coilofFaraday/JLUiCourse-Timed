// Modified for JLUiCourse-Timed, 2026-12-29. See CHANGELOG.md and LICENSE.txt.
using CommunityToolkit.Mvvm.Messaging;
using iCourse.Messages;
using iCourse.Models;
using iCourse.Services;
using iCourse.Tests.Fakes;
using iCourse.ViewModels;

namespace iCourse.Tests.ViewModels;

[Collection("Headless UI")]
public sealed class MainWindowViewModelTests(HeadlessFixture app)
{
    [Fact]
    public void InitialState_HidesProgressAndOnlyAllowsLogin()
    {
        var (viewModel, _, _) = CreateViewModel();

        Assert.Empty(viewModel.ScheduleText);
        Assert.False(viewModel.IsProgressVisible);
        Assert.Equal(0, viewModel.ProgressValue);
        Assert.True(viewModel.CanLogin);
        Assert.False(viewModel.AreAfterLoginButtonsVisible);
        Assert.False(viewModel.CanStartSelection);
        Assert.Empty(viewModel.CourseStatuses);
    }

    [Fact]
    public void ScavengeModeToggle_WritesThroughToSharedSelectionMode()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var mode = new CourseSelectionModeState();
        var viewModel = new MainWindowViewModel(
            new FakeApi(),
            new UserCredentials(new FakeAppPaths(root)),
            new FakeDialogService(),
            new ImmediateUiDispatcher(),
            new WeakReferenceMessenger(),
            mode);

        Assert.False(viewModel.IsScavengeMode);
        Assert.Equal(CourseSelectionMode.Rush, mode.Mode);

        viewModel.IsScavengeMode = true;
        Assert.Equal(CourseSelectionMode.Scavenge, mode.Mode);

        viewModel.IsScavengeMode = false;
        Assert.Equal(CourseSelectionMode.Rush, mode.Mode);
    }

    [Fact]
    public void LoginWithoutConfirmedBatch_KeepsLoginAvailableAndSelectionDisabled()
    {
        var (viewModel, messenger, _) = CreateViewModel();

        messenger.Send(new LoginSuccessMessage());

        Assert.True(viewModel.CanLogin);
        Assert.False(viewModel.AreAfterLoginButtonsVisible);
        Assert.False(viewModel.CanStartSelection);
        Assert.False(viewModel.StartSelectCourseCommand.CanExecute(null));

        messenger.Send(new SystemBannerMessage("选课批次设置失败", SystemBannerSeverity.Error));

        Assert.True(viewModel.CanLogin);
        Assert.False(viewModel.CanStartSelection);
    }

    [Fact]
    public void BatchConfirmed_EnablesSelectionOnUiThread()
    {
        var dispatcher = new RecordingDispatcher();
        var (viewModel, messenger, _) = CreateViewModel(dispatcher: dispatcher);

        messenger.Send(new SetBatchFinishedMessage(new BatchInfo { batchId = "batch" }));

        Assert.Equal(1, dispatcher.PostCount);
        Assert.True(viewModel.CanLogin);
        Assert.False(viewModel.AreAfterLoginButtonsVisible);
        dispatcher.Drain();
        Assert.False(viewModel.CanLogin);
        Assert.True(viewModel.AreAfterLoginButtonsVisible);
        Assert.True(viewModel.CanStartSelection);
        Assert.True(viewModel.StartSelectCourseCommand.CanExecute(null));
    }

    [Fact]
    public void EditableCredentials_WriteThroughToInjectedCredentials()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var credentials = new UserCredentials(new FakeAppPaths(root));
        var viewModel = new MainWindowViewModel(
            new FakeApi(),
            credentials,
            new FakeDialogService(),
            new ImmediateUiDispatcher(),
            new WeakReferenceMessenger());

        viewModel.Username = "student";
        viewModel.Password = "secret";
        viewModel.AutoLogin = true;
        viewModel.AutoSelectBatch = true;

        Assert.Equal("student", credentials.Username);
        Assert.Equal("secret", credentials.Password);
        Assert.True(credentials.AutoLogin);
        Assert.True(credentials.AutoSelectBatch);
    }

    [Fact]
    public void RunStartedAndRepeatedStatusChanges_KeepOneStableRowPerCourse()
    {
        var (viewModel, messenger, _) = CreateViewModel();
        messenger.Send(new CourseSelectionRunStartedMessage(
            [Snapshot("course-1", CourseSelectionState.Waiting, version: 0)]));

        var originalRow = Assert.Single(viewModel.CourseStatuses);

        messenger.Send(new CourseSelectionStatusChangedMessage(
            Snapshot("course-1", CourseSelectionState.Racing, attemptCount: 1, version: 1)));
        messenger.Send(new CourseSelectionStatusChangedMessage(
            Snapshot("course-1", CourseSelectionState.BackingOff, attemptCount: 2, version: 2)));
        messenger.Send(new CourseSelectionStatusChangedMessage(
            Snapshot("unknown", CourseSelectionState.Racing, version: 1)));

        Assert.Same(originalRow, Assert.Single(viewModel.CourseStatuses));
        Assert.Equal(CourseSelectionState.BackingOff, originalRow.State);
        Assert.Equal("退避中", originalRow.StateText);
        Assert.Equal(2, originalRow.AttemptCount);
    }

    [Fact]
    public void RacingToSucceeded_UpdatesDetailsSummaryAndProgress()
    {
        var (viewModel, messenger, _) = CreateViewModel();
        messenger.Send(new CourseSelectionRunStartedMessage(
            [Snapshot("course-1", CourseSelectionState.Waiting, version: 0)]));
        messenger.Send(new CourseSelectionStatusChangedMessage(
            Snapshot("course-1", CourseSelectionState.Racing, attemptCount: 2, elapsedSeconds: 0.4, latestResult: "正在尝试", version: 1)));
        messenger.Send(new CourseSelectionStatusChangedMessage(
            Snapshot("course-1", CourseSelectionState.Succeeded, attemptCount: 3, elapsedSeconds: 1.24, latestResult: "选课成功", version: 2)));

        var row = Assert.Single(viewModel.CourseStatuses);
        Assert.Equal("成功", row.StateText);
        Assert.Equal(3, row.AttemptCount);
        Assert.Equal("1.2 秒", row.ElapsedText);
        Assert.Equal("选课成功", row.LatestResult);
        Assert.True(row.IsSucceeded);
        Assert.False(row.IsRacing);
        Assert.Equal(1, viewModel.TotalCount);
        Assert.Equal(0, viewModel.RunningCount);
        Assert.Equal(1, viewModel.SucceededCount);
        Assert.Equal(0, viewModel.FailedCount);
        Assert.Equal(100, viewModel.ProgressValue);
    }

    [Fact]
    public void MixedCourseStates_CalculateSummaryAndFinalProgress()
    {
        var (viewModel, messenger, _) = CreateViewModel();
        messenger.Send(new CourseSelectionRunStartedMessage(
        [
            Snapshot("success", CourseSelectionState.Waiting, version: 0),
            Snapshot("failure", CourseSelectionState.Waiting, version: 0),
            Snapshot("running", CourseSelectionState.Waiting, version: 0),
            Snapshot("cancelled", CourseSelectionState.Waiting, version: 0)
        ]));

        messenger.Send(new CourseSelectionStatusChangedMessage(Snapshot("success", CourseSelectionState.Succeeded, version: 1)));
        messenger.Send(new CourseSelectionStatusChangedMessage(Snapshot("failure", CourseSelectionState.Failed, version: 1)));
        messenger.Send(new CourseSelectionStatusChangedMessage(Snapshot("running", CourseSelectionState.Racing, version: 1)));
        messenger.Send(new CourseSelectionStatusChangedMessage(Snapshot("cancelled", CourseSelectionState.Cancelled, version: 1)));

        Assert.Equal(4, viewModel.TotalCount);
        Assert.Equal(1, viewModel.RunningCount);
        Assert.Equal(1, viewModel.SucceededCount);
        Assert.Equal(1, viewModel.FailedCount);
        Assert.Equal(75, viewModel.ProgressValue);
        Assert.True(viewModel.IsProgressVisible);
    }

    [Fact]
    public void StatusItem_IgnoresStaleAndPostFinalRegressionsButAcceptsSameFinalRefresh()
    {
        var item = new CourseSelectionStatusItem(
            Snapshot("course-1", CourseSelectionState.Waiting, latestResult: "等待开始", version: 0));
        var changedProperties = new List<string?>();
        item.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        item.Apply(Snapshot("course-1", CourseSelectionState.Racing, attemptCount: 2, version: 2));
        item.Apply(Snapshot("course-1", CourseSelectionState.BackingOff, attemptCount: 1, version: 1));

        Assert.Equal(CourseSelectionState.Racing, item.State);
        Assert.Equal(2, item.Version);

        item.Apply(Snapshot("course-1", CourseSelectionState.Succeeded, latestResult: "完成", version: 3));
        item.Apply(Snapshot("course-1", CourseSelectionState.Racing, latestResult: "不应回退", version: 4));

        Assert.Equal(CourseSelectionState.Succeeded, item.State);
        Assert.Equal("完成", item.LatestResult);
        Assert.Equal(3, item.Version);

        item.Apply(Snapshot("course-1", CourseSelectionState.Succeeded, attemptCount: 3, latestResult: "完成（已确认）", version: 4));

        Assert.Equal(4, item.Version);
        Assert.Equal("完成（已确认）", item.LatestResult);
        Assert.Contains(nameof(CourseSelectionStatusItem.StateText), changedProperties);
        Assert.Contains(nameof(CourseSelectionStatusItem.IsSucceeded), changedProperties);
    }

    [Fact]
    public async Task SelectionMessages_PostToDispatcherBeforeMutatingUiState()
    {
        var dispatcher = new RecordingDispatcher();
        var (viewModel, messenger, _) = CreateViewModel(dispatcher: dispatcher);
        var senderThreadId = -1;

        await Task.Run(() =>
        {
            senderThreadId = Environment.CurrentManagedThreadId;
            messenger.Send(new CourseSelectionRunStartedMessage(
                [Snapshot("course-1", CourseSelectionState.Waiting, version: 0)]));
        });

        Assert.Equal(1, dispatcher.PostCount);
        Assert.Equal(senderThreadId, Assert.Single(dispatcher.PostingThreadIds));
        Assert.Empty(viewModel.CourseStatuses);
        dispatcher.Drain();
        Assert.Single(viewModel.CourseStatuses);

        messenger.Send(new CourseSelectionStatusChangedMessage(
            Snapshot("course-1", CourseSelectionState.Racing, version: 1)));
        Assert.Equal(2, dispatcher.PostCount);
        Assert.Equal(CourseSelectionState.Waiting, viewModel.CourseStatuses[0].State);
        dispatcher.Drain();
        Assert.Equal(CourseSelectionState.Racing, viewModel.CourseStatuses[0].State);

        messenger.Send(new SystemBannerMessage("请稍候", SystemBannerSeverity.Warning));
        Assert.Equal(3, dispatcher.PostCount);
        Assert.False(viewModel.IsBannerVisible);
        dispatcher.Drain();
        Assert.True(viewModel.IsBannerVisible);

        messenger.Send(new CourseSelectionRunCompletedMessage(false));
        Assert.Equal(4, dispatcher.PostCount);
        Assert.True(viewModel.IsSelectionRunning);
        dispatcher.Drain();
        Assert.False(viewModel.IsSelectionRunning);
    }

    [Fact]
    public void BannerMessages_RunStartAndCancellation_UpdateBannerState()
    {
        var (viewModel, messenger, _) = CreateViewModel();

        messenger.Send(new SystemBannerMessage("网络拥堵", SystemBannerSeverity.Warning));
        Assert.True(viewModel.IsBannerVisible);
        Assert.Equal("网络拥堵", viewModel.BannerText);

        messenger.Send(new CourseSelectionRunStartedMessage(
            [Snapshot("course-1", CourseSelectionState.Waiting, version: 0)]));
        Assert.False(viewModel.IsBannerVisible);
        Assert.Equal(string.Empty, viewModel.BannerText);

        messenger.Send(new CourseSelectionRunCompletedMessage(true));
        Assert.True(viewModel.IsBannerVisible);
        Assert.Equal("选课任务已停止", viewModel.BannerText);

        messenger.Send(new SystemBannerMessage(string.Empty));
        Assert.False(viewModel.IsBannerVisible);
    }

    [Theory]
    [InlineData(SystemBannerSeverity.Info, true, false, false)]
    [InlineData(SystemBannerSeverity.Warning, false, true, false)]
    [InlineData(SystemBannerSeverity.Error, false, false, true)]
    public void BannerSeverity_ExposesExactlyOneSemanticFlag(
        SystemBannerSeverity severity,
        bool expectedInfo,
        bool expectedWarning,
        bool expectedError)
    {
        var (viewModel, messenger, _) = CreateViewModel();

        messenger.Send(new SystemBannerMessage("状态说明", severity));

        Assert.Equal(expectedInfo, viewModel.IsBannerInfo);
        Assert.Equal(expectedWarning, viewModel.IsBannerWarning);
        Assert.Equal(expectedError, viewModel.IsBannerError);
    }

    [Fact]
    public void BannerSeverityChanges_NotifyAllSemanticFlags()
    {
        var (viewModel, messenger, _) = CreateViewModel();
        var changedProperties = new List<string?>();
        viewModel.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        messenger.Send(new SystemBannerMessage("网络拥堵", SystemBannerSeverity.Warning));

        Assert.Contains("IsBannerInfo", changedProperties);
        Assert.Contains("IsBannerWarning", changedProperties);
        Assert.Contains("IsBannerError", changedProperties);
    }

    [Fact]
    public async Task StartWhileFavoritePrefetchIsPending_ShowsInfoAndRejectsDuplicate()
    {
        var api = new FakeApi();
        api.HoldStartOpen();
        var (viewModel, messenger, _) = CreateViewModel(api: api);
        messenger.Send(new SetBatchFinishedMessage(new BatchInfo { batchId = "batch" }));
        messenger.Send(new SystemBannerMessage("旧错误", SystemBannerSeverity.Error));

        var firstStart = viewModel.StartSelectCourseCommand.ExecuteAsync(null);

        try
        {
            Assert.True(viewModel.IsSelectionRunning);
            Assert.True(viewModel.IsBannerVisible);
            Assert.Equal("正在读取收藏课程…", viewModel.BannerText);
            Assert.Equal(SystemBannerSeverity.Info, viewModel.BannerSeverity);
            Assert.True(viewModel.IsBannerInfo);

            await viewModel.StartSelectCourseCommand.ExecuteAsync(null);
            Assert.Equal(1, api.StartCallCount);
        }
        finally
        {
            api.CompleteStart();
            await firstStart;
        }
    }

    [Fact]
    public async Task StartPreventsDuplicatesStopDelegatesAndCanStartTracksBatchAndRun()
    {
        var api = new FakeApi();
        api.HoldStartOpen();
        var (viewModel, messenger, _) = CreateViewModel(api: api);

        messenger.Send(new SetBatchFinishedMessage(new BatchInfo { batchId = "batch" }));
        Assert.False(viewModel.CanLogin);
        Assert.True(viewModel.AreAfterLoginButtonsVisible);
        Assert.True(viewModel.CanStartSelection);

        var firstStart = viewModel.StartSelectCourseCommand.ExecuteAsync(null);
        Assert.True(viewModel.IsSelectionRunning);
        Assert.False(viewModel.CanStartSelection);

        await viewModel.StartSelectCourseCommand.ExecuteAsync(null);
        Assert.Equal(1, api.StartCallCount);

        viewModel.StopSelectCourseCommand.Execute(null);
        Assert.Equal(1, api.StopCallCount);

        api.CompleteStart();
        await firstStart;

        Assert.False(viewModel.IsSelectionRunning);
        Assert.True(viewModel.CanStartSelection);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task McpEnforcesDesktopPermissionAndOwnsOneRun(bool scheduled)
    {
        var (vm, messenger, api) = CreateViewModel();
        vm.McpPipeName = "test-" + Guid.NewGuid().ToString("N");
        const string target = "2099-12-30 08:59:40";
        var request = scheduled ? new McpRequest("arm_schedule", target, true)
            : new McpRequest("start_selection", Confirm: true);
        Assert.False((await vm.HandleMcpAsync(request)).Ok);
        vm.McpEnabled = true;
        api.HoldStartOpen();
        try
        {
            Assert.False((await vm.HandleMcpAsync(request)).Ok);
            vm.McpControlEnabled = true;
            Assert.False((await vm.HandleMcpAsync(request)).Ok);
            messenger.Send(new SetBatchFinishedMessage(new BatchInfo { batchId = "batch" }));
            Assert.False((await vm.HandleMcpAsync(request with { Confirm = false })).Ok);
            Assert.True((await vm.HandleMcpAsync(new("set_mode", "scavenge", true))).Ok);
            Assert.True(vm.IsScavengeMode);
            Assert.True((await vm.HandleMcpAsync(request)).Ok);
            Assert.False((await vm.HandleMcpAsync(request)).Ok);
            Assert.False((await vm.HandleMcpAsync(new("set_mode", "rush", true))).Ok);
            Assert.True(vm.IsSelectionRunning);
            Assert.Equal(scheduled, vm.IsArmed);
            if (scheduled)
            {
                Assert.False((await vm.HandleMcpAsync(new("cancel_schedule", "2099-12-30 08:59:41", true))).Ok);
                Assert.False((await vm.HandleMcpAsync(new("stop_selection", Confirm: true))).Ok);
                Assert.True((await vm.HandleMcpAsync(new("cancel_schedule", target, true))).Ok);
            }
            else
            {
                Assert.Equal(1, api.StartCallCount);
                Assert.True((await vm.HandleMcpAsync(new("stop_selection", Confirm: true))).Ok);
            }
            Assert.Equal(1, api.StopCallCount);
        }
        finally
        {
            vm.McpEnabled = false;
            api.CompleteStart();
        }
        Assert.False(vm.McpControlEnabled);
    }

    [Fact]
    public Task McpPipeDispatchesToUiAndNeverReturnsCredentials() => app.Run(async () =>
    {
        var (vm, messenger, api) = CreateViewModel();
        vm.Username = "private-login";
        vm.Password = "private-password";
        vm.McpPipeName = "test-" + Guid.NewGuid().ToString("N");
        messenger.Send(new SetBatchFinishedMessage(new BatchInfo { batchId = "batch" }));
        api.HoldStartOpen();
        vm.McpEnabled = true;
        try
        {
            var server = new McpServer(req => McpBridge.SendAsync(req, vm.McpPipeName));
            await server.HandleAsync("""{"jsonrpc":"2.0","method":"initialize","id":1,"params":{"protocolVersion":"2025-11-25"}}""");
            await server.HandleAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
            const string status = """{"jsonrpc":"2.0","method":"tools/call","id":2,"params":{"name":"get_status"}}""";
            const string start = """{"jsonrpc":"2.0","method":"tools/call","id":3,"params":{"name":"start_selection","arguments":{"confirm":true}}}""";
            var reply = await server.HandleAsync(status);
            Assert.Contains("idle", reply);
            Assert.DoesNotContain("private-", reply);
            Assert.Contains("\"isError\":true", await server.HandleAsync(start));
            Assert.Equal(0, api.StartCallCount);
            vm.McpControlEnabled = true;
            Assert.Contains("\"isError\":false", await server.HandleAsync(start));
            Assert.Contains("running", await server.HandleAsync(status));
            Assert.Contains("\"isError\":true", await server.HandleAsync(start));
            Assert.Equal(1, api.StartCallCount);
        }
        finally
        {
            vm.McpEnabled = false;
            api.CompleteStart();
        }
    });

    [Fact]
    public void EmptyRun_HasZeroProgressAndHiddenProgressBar()
    {
        var (viewModel, messenger, _) = CreateViewModel();

        messenger.Send(new CourseSelectionRunStartedMessage([]));

        Assert.Equal(0, viewModel.TotalCount);
        Assert.Equal(0, viewModel.ProgressValue);
        Assert.False(viewModel.IsProgressVisible);
    }

    [Fact]
    public async Task Schedule_ValidatesInputLocksManualStartAndRearms()
    {
        var (vm, messenger, api) = CreateViewModel();
        Assert.False(vm.ArmScheduleCommand.CanExecute(null));
        messenger.Send(new SetBatchFinishedMessage(new BatchInfo { batchId = "batch" }));
        vm.ScheduleText = "2000-01-01 00:00:00";
        await vm.ArmScheduleCommand.ExecuteAsync(null);
        Assert.Null(api.ScheduledAt);
        Assert.True(vm.IsBannerWarning);
        vm.ScheduleText = "2099-12-30 08:59:40";
        api.HoldStartOpen();
        var run = vm.ArmScheduleCommand.ExecuteAsync(null);
        Assert.True(vm.IsArmed);
        Assert.False(vm.StartSelectCourseCommand.CanExecute(null));
        Assert.Equal(TimeSpan.FromHours(8), api.ScheduledAt!.Value.Offset);
        vm.StopSelectCourseCommand.Execute(null);
        Assert.Equal(1,api.StopCallCount);
        api.CompleteStart();
        await run;
        Assert.False(vm.IsArmed);
        Assert.True(vm.CanStartSelection);
    }

    [Fact]
    public async Task SettingsSaveRestoreAndFlowToMcp()
    {
        var root = Directory.CreateTempSubdirectory("schedule-");
        var store = new ScheduleSettingsStore(new FakeAppPaths(root.FullName));
        var (vm, _, _) = CreateViewModel(store: store);
        vm.OpenScheduleSettingsCommand.Execute(null);
        Assert.Equal("180", vm.ToleranceInput);
        vm.ToleranceInput = "0";
        vm.SaveScheduleSettingsCommand.Execute(null);
        Assert.True(vm.EditingSchedule);
        Assert.NotEmpty(vm.SettingsError);
        Assert.Equal(180, store.Load().LateToleranceSeconds);
        vm.ToleranceInput = "45";
        vm.PrefetchInput = "6";
        vm.SyncLeadInput = "50";
        vm.MinSyncInput = "15";
        vm.SaveScheduleSettingsCommand.Execute(null);
        Assert.False(vm.EditingSchedule);

        var (next, messenger, api) = CreateViewModel(store: store);
        Assert.Contains("45 秒", next.TimingSummary);
        Assert.False(next.IsArmed);
        Assert.Empty(next.ScheduleText);
        next.OpenScheduleSettingsCommand.Execute(null);
        Assert.Equal("15", next.MinSyncInput);
        next.ResetScheduleSettingsCommand.Execute(null);
        Assert.Equal("180", next.ToleranceInput);
        next.CloseScheduleSettingsCommand.Execute(null);
        Assert.Equal(45, store.Load().LateToleranceSeconds);
        var expected = new ScheduleOptions { LateToleranceSeconds=45, PrefetchSeconds=6,
            SyncLeadSeconds=50, MinSyncSeconds=15 };
        Assert.Equal(expected, store.Load());
        next.McpPipeName = "test-" + Guid.NewGuid().ToString("N");
        next.McpEnabled = true;
        next.McpControlEnabled = true;
        messenger.Send(new SetBatchFinishedMessage(new BatchInfo { batchId = "batch" }));
        api.HoldStartOpen();
        try
        {
            var status = await next.HandleMcpAsync(new("get_status"));
            Assert.Contains("\"lateToleranceSeconds\":45", System.Text.Json.JsonSerializer.Serialize(status.Data));
            Assert.True((await next.HandleMcpAsync(new("arm_schedule", "2099-11-30 08:00:00", true))).Ok);
            Assert.Equal(expected, api.ScheduledOptions);
            next.OpenScheduleSettingsCommand.Execute(null);
            Assert.False(next.EditingSchedule);
            Assert.True((await next.HandleMcpAsync(new("cancel_schedule", "2099-11-30 08:00:00", true))).Ok);
        }
        finally
        {
            next.McpEnabled = false;
            api.CompleteStart();
            File.Delete(Path.Combine(root.FullName, "schedule.json"));
            root.Delete();
        }
    }

    [Fact]
    public void Settings_CorruptFileFallsBackWithoutArming()
    {
        var root = Directory.CreateTempSubdirectory("schedule-");
        var file = Path.Combine(root.FullName, "schedule.json");
        File.WriteAllText(file, "{");
        var (vm, _, _) = CreateViewModel(store: new ScheduleSettingsStore(new FakeAppPaths(root.FullName)));
        Assert.True(vm.IsBannerWarning);
        Assert.Contains("180 秒", vm.TimingSummary);
        Assert.False(vm.IsArmed);
        File.Delete(file);
        root.Delete();
    }

    [Fact]
    public Task Schedule_ButtonsReachableInSmallWindow() => app.Run(() =>
    {
        var (vm, messenger, api) = CreateViewModel();
        var main = new iCourse.Views.MainWindow();
        var panel = main.Content;
        main.Content = null;
        var window = new Avalonia.Controls.Window { Width = 900, Height = 480, DataContext = vm, Content = panel };
        try
        {
            window.Show();
            window.UpdateLayout();
            var buttons = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window)
                .OfType<Avalonia.Controls.Button>().ToArray();
            var arm = Assert.Single(buttons, b => b.Content as string == "启用定时");
            var cancel = Assert.Single(buttons, b => b.Content as string == "取消定时");
            var settings = Assert.Single(buttons, b => b.Content as string == "定时设置");
            Assert.True(settings.IsEffectivelyEnabled);
            settings.Command!.Execute(null);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var save = Assert.Single(buttons, b => b.Content as string == "保存设置");
            Assert.True(save.IsEffectivelyVisible);
            Assert.True(save.Bounds.Width > 30);
            var field = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window)
                .OfType<Avalonia.Controls.TextBox>().Single(b => b.Name == "ToleranceField");
            Assert.Equal("180", field.Text);
            field.Text = "64";
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Equal("64", vm.ToleranceInput);
            save.Command!.Execute(null);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.False(vm.EditingSchedule);
            Assert.Contains("64 秒", vm.TimingSummary);
            Assert.True(arm.IsEffectivelyVisible);
            Assert.False(arm.IsEffectivelyEnabled);
            messenger.Send(new SetBatchFinishedMessage(new BatchInfo { batchId = "b" }));
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.True(arm.IsEffectivelyEnabled);
            Assert.True(arm.Bounds.Width > 30 && cancel.Bounds.Width > 30);
            Assert.False(cancel.IsEffectivelyEnabled);
            vm.ScheduleText = "2099-12-30 08:59:40";
            api.HoldStartOpen();
            arm.Command!.Execute(null);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.True(cancel.IsEffectivelyEnabled);
            Assert.False(settings.IsEffectivelyEnabled);
            Assert.Equal(64, api.ScheduledOptions?.LateToleranceSeconds);
            Assert.False(arm.IsEffectivelyEnabled);
            cancel.Command!.Execute(null);
            Assert.Equal(1, api.StopCallCount);
            api.CompleteStart();
        }
        finally { window.Close(); main.Close(); }
    });

    private static (MainWindowViewModel ViewModel, WeakReferenceMessenger Messenger, FakeApi Api) CreateViewModel(
        FakeApi? api = null,
        IUiDispatcher? dispatcher = null,
        ScheduleSettingsStore? store = null)
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        api ??= new FakeApi();
        dispatcher ??= new ImmediateUiDispatcher();
        var messenger = new WeakReferenceMessenger();
        var credentials = new UserCredentials(new FakeAppPaths(root));
        var viewModel = new MainWindowViewModel(
            api,
            credentials,
            new FakeDialogService(),
            dispatcher,
            messenger,
            settingsStore: store ?? new ScheduleSettingsStore(new FakeAppPaths(root)));

        return (viewModel, messenger, api);
    }

    private static CourseSelectionSnapshot Snapshot(
        string courseId,
        CourseSelectionState state,
        int attemptCount = 0,
        double elapsedSeconds = 0,
        string latestResult = "状态更新",
        long version = 0) =>
        new(
            courseId,
            $"课程 {courseId}",
            state,
            attemptCount,
            TimeSpan.FromSeconds(elapsedSeconds),
            latestResult,
            version);

    private sealed class RecordingDispatcher : IUiDispatcher
    {
        private readonly Queue<Action> actions = new();

        public int PostCount { get; private set; }
        public List<int> PostingThreadIds { get; } = [];

        public void Post(Action action)
        {
            PostCount++;
            PostingThreadIds.Add(Environment.CurrentManagedThreadId);
            actions.Enqueue(action);
        }

        public void Drain()
        {
            while (actions.TryDequeue(out var action))
            {
                action();
            }
        }
    }

    private sealed class FakeApi : IJLUiCourseApi
    {
        private TaskCompletionSource<bool>? startCompletion;

        public int StartCallCount { get; private set; }
        public int StopCallCount { get; private set; }

        public Task AddToFavoritesAsync(Course course) => Task.CompletedTask;
        public Task LoginAsync(string username, string password) => Task.CompletedTask;
        public Task<List<Course>> QueryCoursesAsync(int index, int pageMaxSize) => Task.FromResult(new List<Course>());
        public Task<List<Course>> QueryCoursesAsync(int index, int pageMaxSize, string key) => Task.FromResult(new List<Course>());
        public Task SetBatchIdAsync(BatchInfo batch) => Task.CompletedTask;

        public DateTimeOffset? ScheduledAt { get; private set; }
        public ScheduleOptions? ScheduledOptions { get; private set; }
        public Task ScheduleAsync(DateTimeOffset target, ScheduleOptions? options = null)
        {
            ScheduledOptions = options;
            ScheduledAt = target;
            return StartSelectClassAsync();
        }

        public Task StartSelectClassAsync()
        {
            StartCallCount++;
            return startCompletion?.Task ?? Task.CompletedTask;
        }

        public void StopSelectClass()
        {
            StopCallCount++;
        }

        public void HoldStartOpen()
        {
            startCompletion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public void CompleteStart()
        {
            startCompletion?.SetResult(true);
        }
    }

    private sealed class FakeDialogService : IDialogService
    {
        public Task<BatchInfo?> SelectBatchAsync(IReadOnlyList<BatchInfo> batches) => Task.FromResult<BatchInfo?>(null);
        public Task<string?> ShowCaptchaAsync(string base64Image) => Task.FromResult<string?>(null);
        public Task ShowMessageAsync(string title, string message) => Task.CompletedTask;
        public Task ShowQueryCoursesAsync() => Task.CompletedTask;
    }
}
