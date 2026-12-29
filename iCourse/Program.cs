// Modified for JLUiCourse-Timed, 2026-12-29. GPLv3, see LICENSE.txt.
using Avalonia;
using iCourse.Services;
using System;

namespace iCourse;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args is ["--mcp"])
        {
            McpServer.Run();
            return;
        }
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
    }
}
