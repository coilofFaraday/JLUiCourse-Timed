// Modified for JLUiCourse-Timed, 2026-12-29. See CHANGELOG.md and LICENSE.txt.
using System;
using System.IO;

namespace iCourse.Services;

public sealed class AppPaths : IAppPaths
{
    public AppPaths()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        DataDirectory = Path.Combine(appData, "JLUiCourse-Timed");
        LogDirectory = Path.Combine(DataDirectory, "Logs");
        CredentialsFilePath = Path.Combine(DataDirectory, "credentials.json");
        NoShowDisclaimerFilePath = Path.Combine(DataDirectory, ".noshow");

        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(LogDirectory);
    }

    public string DataDirectory { get; }
    public string LogDirectory { get; }
    public string CredentialsFilePath { get; }
    public string NoShowDisclaimerFilePath { get; }
}
