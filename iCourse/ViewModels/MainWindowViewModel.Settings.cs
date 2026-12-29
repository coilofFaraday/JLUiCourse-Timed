// JLUiCourse-Timed, 2026-12-30. GPLv3, see LICENSE.txt.
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using iCourse.Services;
using iCourse.Messages;

namespace iCourse.ViewModels;

public partial class MainWindowViewModel
{
    private ScheduleSettingsStore? settingsStore;
    private ScheduleOptions options = new();
    private bool settingsFallback;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStartSelection))]
    [NotifyCanExecuteChangedFor(nameof(StartSelectCourseCommand))]
    [NotifyCanExecuteChangedFor(nameof(ArmScheduleCommand))]
    private bool editingSchedule;

    [ObservableProperty] private string toleranceInput = "";
    [ObservableProperty] private string prefetchInput = "";
    [ObservableProperty] private bool syncEnabledInput;
    [ObservableProperty] private string syncLeadInput = "";
    [ObservableProperty] private string minSyncInput = "";
    [ObservableProperty] private string settingsError = "";

    public string TimingSummary =>
        $"迟到容忍 {options.LateToleranceSeconds} 秒  ·  " +
        (options.PrefetchSeconds == 0 ? "到点读取收藏" : $"提前 {options.PrefetchSeconds} 秒预读") +
        (options.NetworkSync ? $"  ·  提前 {options.SyncLeadSeconds} 秒校时" : "  ·  本机计时");

    private void LoadScheduleSettings(ScheduleSettingsStore? store)
    {
        settingsStore = store;
        if (store is null) return;
        try { options = store.Load(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            ShowBanner("定时设置无法读取，当前使用默认值。请检查并重新保存。", SystemBannerSeverity.Warning);
            settingsFallback = true;
        }
    }

    private void EditOptions(ScheduleOptions value)
    {
        ToleranceInput = value.LateToleranceSeconds.ToString(CultureInfo.InvariantCulture);
        PrefetchInput = value.PrefetchSeconds.ToString(CultureInfo.InvariantCulture);
        SyncEnabledInput = value.NetworkSync;
        SyncLeadInput = value.SyncLeadSeconds.ToString(CultureInfo.InvariantCulture);
        MinSyncInput = value.MinSyncSeconds.ToString(CultureInfo.InvariantCulture);
        SettingsError = "";
    }

    [RelayCommand]
    private void OpenScheduleSettings()
    {
        if (IsSelectionRunning || McpBusy) return;
        EditOptions(options);
        EditingSchedule = true;
    }

    [RelayCommand]
    private void ResetScheduleSettings() => EditOptions(new());

    [RelayCommand]
    private void CloseScheduleSettings() => EditingSchedule = false;

    [RelayCommand]
    private void SaveScheduleSettings()
    {
        if (!EditingSchedule || IsSelectionRunning || McpBusy) return;
        static int Parse(string text) =>
            int.TryParse(text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
                ? seconds : -1;
        var draft = new ScheduleOptions
        {
            LateToleranceSeconds = Parse(ToleranceInput),
            PrefetchSeconds = Parse(PrefetchInput),
            NetworkSync = SyncEnabledInput,
            SyncLeadSeconds = SyncEnabledInput ? Parse(SyncLeadInput) : options.SyncLeadSeconds,
            MinSyncSeconds = SyncEnabledInput ? Parse(MinSyncInput) : options.MinSyncSeconds
        };
        if (draft.ValidationError() is { } error)
        {
            SettingsError = error;
            return;
        }

        try
        {
            if (settingsStore is null) throw new IOException();
            settingsStore.Save(draft);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SettingsError = "设置未保存，请检查数据目录是否可写。";
            return;
        }
        if (settingsFallback && BannerText.StartsWith("定时设置无法读取", StringComparison.Ordinal)) ClearBanner();
        settingsFallback = false;
        options = draft;
        OnPropertyChanged(nameof(TimingSummary));
        ClockStatus = options.NetworkSync ? "校时后使用本机单调计时器" : "自动校时已关闭";
        ScheduleStatus = "设置已保存  ·  尚未启用定时";
        SettingsError = "";
        EditingSchedule = false;
    }
}
