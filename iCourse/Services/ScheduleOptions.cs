// JLUiCourse-Timed, 2026-12-30. GPLv3, see LICENSE.txt.
using System.Text.Json;

namespace iCourse.Services;

/// <summary>Snapshot for one run. Times are in whole seconds.</summary>
public sealed record ScheduleOptions
{
    public int LateToleranceSeconds { get; init; } = 180;
    public int PrefetchSeconds { get; init; } = 3;
    public bool NetworkSync { get; init; } = true;
    public int SyncLeadSeconds { get; init; } = 30;
    public int MinSyncSeconds { get; init; } = 12;

    internal string? ValidationError()
    {
        if (LateToleranceSeconds is < 1 or > 86400) return "迟到容忍时间须为 1 至 86400 秒。";
        if (PrefetchSeconds is < 0 or > 120) return "预读收藏须提前 0 至 120 秒。";
        if (SyncLeadSeconds is < 4 or > 3600) return "自动校时须提前 4 至 3600 秒。";
        if (MinSyncSeconds < 3 || MinSyncSeconds >= SyncLeadSeconds)
            return "校时所需剩余时间须至少 3 秒，且须小于校时提前量。";
        if (NetworkSync && SyncLeadSeconds < PrefetchSeconds + 4)
            return "校时要比预读收藏至少早 4 秒，请调整提前量。";
        return null;
    }

    internal ScheduleOptions Validated() =>
        ValidationError() is { } message ? throw new ArgumentException(message) : this;
}

// Independent of credentials and of the target time. Starting the application never arms a task.
public sealed class ScheduleSettingsStore(IAppPaths paths)
{
    private readonly string file = Path.Combine(paths.DataDirectory, "schedule.json");

    internal ScheduleOptions Load()
    {
        if (!File.Exists(file)) return new();
        var value = JsonSerializer.Deserialize<ScheduleOptions>(File.ReadAllText(file));
        return value?.Validated() ?? throw new JsonException();
    }

    internal void Save(ScheduleOptions value)
    {
        var json = JsonSerializer.Serialize(value.Validated(), new JsonSerializerOptions { WriteIndented = true });
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, json);
            File.Move(temp, file, overwrite: true);
        }
        finally { File.Delete(temp); }
    }
}
