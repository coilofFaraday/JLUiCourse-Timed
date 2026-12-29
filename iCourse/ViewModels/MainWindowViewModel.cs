// Modified for JLUiCourse-Timed, 2026-12-29. See CHANGELOG.md and LICENSE.txt.
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using iCourse.Messages;
using iCourse.Models;
using iCourse.Services;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;

namespace iCourse.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    private readonly IJLUiCourseApi api;
    private readonly UserCredentials credentials;
    private readonly IDialogService dialogs;
    private readonly IUiDispatcher dispatcher;
    private readonly CourseSelectionModeState selectionMode;
    private readonly Dictionary<string, CourseSelectionStatusItem> statusByCourseId = [];
    private int startInProgress;

    [ObservableProperty]
    private string scheduleText = string.Empty;

    [ObservableProperty]
    private string scheduleStatus = "尚未启用定时";

    [ObservableProperty]
    private bool isArmed;

    [ObservableProperty]
    private string clockStatus = "可手动测试网络时间源";

    [RelayCommand]
    private async Task CheckClock()
    {
        if (IsSelectionRunning) return;
        ClockStatus = "正在测试时间源…";
        try
        {
            var sample = await NetworkClock.ReadAsync(TimeProvider.System, CancellationToken.None);
            if (!IsSelectionRunning) ClockStatus = "测试  ·  " + sample.Status;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (!IsSelectionRunning) ClockStatus = "校时测试失败，请检查网络";
        }
    }

    [ObservableProperty]
    private bool canLogin = true;

    [ObservableProperty]
    private double progressValue;

    [ObservableProperty]
    private bool isProgressVisible;

    [ObservableProperty]
    private string username = string.Empty;

    [ObservableProperty]
    private string password = string.Empty;

    [ObservableProperty]
    private bool autoLogin;

    [ObservableProperty]
    private bool autoSelectBatch;

    [ObservableProperty]
    private bool isScavengeMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStartSelection))]
    [NotifyCanExecuteChangedFor(nameof(StartSelectCourseCommand))]
    [NotifyCanExecuteChangedFor(nameof(ArmScheduleCommand))]
    private bool areAfterLoginButtonsVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStartSelection))]
    [NotifyCanExecuteChangedFor(nameof(StartSelectCourseCommand))]
    [NotifyCanExecuteChangedFor(nameof(ArmScheduleCommand))]
    private bool isSelectionRunning;

    [ObservableProperty]
    private int totalCount;

    [ObservableProperty]
    private int runningCount;

    [ObservableProperty]
    private int succeededCount;

    [ObservableProperty]
    private int failedCount;

    [ObservableProperty]
    private string bannerText = string.Empty;

    [ObservableProperty]
    private bool isBannerVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBannerInfo))]
    [NotifyPropertyChangedFor(nameof(IsBannerWarning))]
    [NotifyPropertyChangedFor(nameof(IsBannerError))]
    private SystemBannerSeverity bannerSeverity;

    public MainWindowViewModel(
        IJLUiCourseApi api,
        UserCredentials credentials,
        IDialogService dialogs,
        IUiDispatcher dispatcher,
        IMessenger messenger,
        CourseSelectionModeState? selectionMode = null,
        ScheduleSettingsStore? settingsStore = null)
    {
        this.api = api;
        this.credentials = credentials;
        this.dialogs = dialogs;
        this.dispatcher = dispatcher;
        this.selectionMode = selectionMode ?? new CourseSelectionModeState();

        LoadScheduleSettings(settingsStore);
        IsScavengeMode = this.selectionMode.IsScavenge;

        AutoLogin = credentials.AutoLogin;
        AutoSelectBatch = credentials.AutoSelectBatch;

        messenger.Register<SetBatchFinishedMessage>(this, BatchSelectionFinished);
        messenger.Register<CourseSelectionRunStartedMessage>(this, CourseSelectionRunStarted);
        messenger.Register<CourseSelectionStatusChangedMessage>(this, CourseSelectionStatusChanged);
        messenger.Register<CourseSelectionRunCompletedMessage>(this, CourseSelectionRunCompleted);
        messenger.Register<SystemBannerMessage>(this, SystemBannerReceived);
        messenger.Register<ClockStatusMessage>(this, (_, message) =>
            dispatcher.Post(() => ClockStatus = message.Text));
        messenger.Register<ScheduleNotice>(this, (_, notice) => dispatcher.Post(() =>
        {
            ScheduleStatus = notice.Text;
            IsArmed = notice.Waiting;
        }));

        if (credentials.AutoLogin && !string.IsNullOrEmpty(credentials.Username) && !string.IsNullOrEmpty(credentials.Password))
        {
            Username = credentials.Username;
            Password = credentials.Password;
            _ = Login();
        }
    }

    public ObservableCollection<CourseSelectionStatusItem> CourseStatuses { get; } = [];

    public bool CanStartSelection => BatchReady && !IsSelectionRunning && !McpBusy && !EditingSchedule;

    public bool IsBannerInfo => BannerSeverity == SystemBannerSeverity.Info;

    public bool IsBannerWarning => BannerSeverity == SystemBannerSeverity.Warning;

    public bool IsBannerError => BannerSeverity == SystemBannerSeverity.Error;

    partial void OnIsScavengeModeChanged(bool value) =>
        selectionMode.Mode = value
            ? CourseSelectionMode.Scavenge
            : CourseSelectionMode.Rush;

    [RelayCommand]
    private async Task Login()
    {
        if (string.IsNullOrWhiteSpace(Username) || string.IsNullOrWhiteSpace(Password))
        {
            await dialogs.ShowMessageAsync("提示", "请输入账号或密码!");
            return;
        }

        _ = api.LoginAsync(Username, Password);
    }

    [RelayCommand(CanExecute = nameof(CanStartSelection))]
    private Task StartSelectCourse() => StartOnce(null);

    [RelayCommand(CanExecute = nameof(CanStartSelection))]
    private Task ArmSchedule()
    {
        if (!SelectionSchedule.TryParse(ScheduleText, out var target) || target <= DateTimeOffset.UtcNow)
        {
            ShowBanner("请输入未来的北京时间，格式为 yyyy-MM-dd HH:mm:ss。", SystemBannerSeverity.Warning);
            return Task.CompletedTask;
        }
        return StartOnce(target);
    }

    private async Task StartOnce(DateTimeOffset? target)
    {
        if (!CanStartSelection || Interlocked.CompareExchange(ref startInProgress, 1, 0) != 0)
        {
            return;
        }

        dispatcher.Post(() =>
        {
            IsSelectionRunning = true;
            IsArmed = target.HasValue;
            if (target.HasValue)
            {
                ClearBanner();
                CourseStatuses.Clear();
                statusByCourseId.Clear();
                RecalculateSummary();
                IsProgressVisible = false;
                ScheduleStatus = "正在设置定时…";
            }
            else
            {
                ScheduleStatus = "手动选课  ·  未启用定时";
                ShowBanner("正在读取收藏课程…", SystemBannerSeverity.Info);
            }
        });

        try
        {
            if (target.HasValue) await api.ScheduleAsync(target.Value, options);
            else await api.StartSelectClassAsync();
        }
        finally
        {
            dispatcher.Post(() =>
            {
                IsSelectionRunning = false;
                if (IsArmed)
                {
                    ScheduleStatus = "定时已解除  ·  未提交选课";
                    ClockStatus = "再次启用时将应用当前定时设置";
                }
                IsArmed = false;
                Interlocked.Exchange(ref startInProgress, 0);
            });
        }
    }

    [RelayCommand]
    private void StopSelectCourse()
    {
        api.StopSelectClass();
    }

    [RelayCommand]
    private void QueryCourses()
    {
        _ = dialogs.ShowQueryCoursesAsync();
    }

    private void BatchSelectionFinished(object recipient, SetBatchFinishedMessage message)
    {
        dispatcher.Post(() =>
        {
            CanLogin = false;
            AreAfterLoginButtonsVisible = true;
        });
    }

    private void CourseSelectionRunStarted(object recipient, CourseSelectionRunStartedMessage message)
    {
        dispatcher.Post(() =>
        {
            CourseStatuses.Clear();
            statusByCourseId.Clear();

            foreach (var snapshot in message.Snapshots)
            {
                if (statusByCourseId.ContainsKey(snapshot.CourseId))
                {
                    continue;
                }

                var row = new CourseSelectionStatusItem(snapshot);
                statusByCourseId.Add(row.CourseId, row);
                CourseStatuses.Add(row);
            }

            IsSelectionRunning = true;
            IsProgressVisible = CourseStatuses.Count > 0;
            ClearBanner();
            RecalculateSummary();
        });
    }

    private void CourseSelectionStatusChanged(object recipient, CourseSelectionStatusChangedMessage message)
    {
        dispatcher.Post(() =>
        {
            if (statusByCourseId.TryGetValue(message.Snapshot.CourseId, out var row))
            {
                row.Apply(message.Snapshot);
                RecalculateSummary();
            }
        });
    }

    private void CourseSelectionRunCompleted(object recipient, CourseSelectionRunCompletedMessage message)
    {
        dispatcher.Post(() =>
        {
            IsSelectionRunning = false;
            if (message.WasCancelled)
            {
                ShowBanner("选课任务已停止", SystemBannerSeverity.Warning);
            }
        });
    }

    private void SystemBannerReceived(object recipient, SystemBannerMessage message)
    {
        dispatcher.Post(() =>
        {
            if (string.IsNullOrWhiteSpace(message.Text))
            {
                ClearBanner();
                return;
            }

            ShowBanner(message.Text, message.Severity);
        });
    }

    private void RecalculateSummary()
    {
        TotalCount = CourseStatuses.Count;
        RunningCount = CourseStatuses.Count(row => row.State is
            CourseSelectionState.Waiting or
            CourseSelectionState.Racing or
            CourseSelectionState.BackingOff);
        SucceededCount = CourseStatuses.Count(row => row.State == CourseSelectionState.Succeeded);
        FailedCount = CourseStatuses.Count(row => row.State == CourseSelectionState.Failed);

        var finalCount = CourseStatuses.Count(row => row.State is
            CourseSelectionState.Succeeded or
            CourseSelectionState.Failed or
            CourseSelectionState.Cancelled);
        ProgressValue = TotalCount == 0 ? 0 : (double)finalCount / TotalCount * 100;
    }

    private void ShowBanner(string text, SystemBannerSeverity severity)
    {
        BannerText = text;
        BannerSeverity = severity;
        IsBannerVisible = true;
    }

    private void ClearBanner()
    {
        BannerText = string.Empty;
        BannerSeverity = SystemBannerSeverity.Info;
        IsBannerVisible = false;
    }

    partial void OnUsernameChanged(string value) => credentials.Username = value;

    partial void OnPasswordChanged(string value) => credentials.Password = value;

    partial void OnAutoLoginChanged(bool value) => credentials.AutoLogin = value;

    partial void OnAutoSelectBatchChanged(bool value) => credentials.AutoSelectBatch = value;
}
