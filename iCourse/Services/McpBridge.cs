// JLUiCourse-Timed, 2026-12-29. GPLv3, see LICENSE.txt.
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace iCourse.Services;

internal sealed record McpRequest(string Tool, string? Target = null, bool Confirm = false, int Page = 1);
internal sealed record McpReply(bool Ok, string Message, object? Data = null);

// One bounded request per connection. A second GUI must not share a listener.
internal sealed class McpBridge : IDisposable
{
    private readonly CancellationTokenSource stop = new();
    private readonly NamedPipeServerStream pipe;

    private static string PipeName => OperatingSystem.IsWindows()
        ? "JLUiCourse.Timed.v1." + WindowsIdentity.GetCurrent().User!.Value
        : throw new PlatformNotSupportedException();

    public McpBridge(Func<McpRequest, CancellationToken, Task<McpReply>> execute,
        Action failed, string? testName = null)
    {
        pipe = new NamedPipeServerStream(testName ?? PipeName, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        _ = ServeAsync(execute, failed, stop.Token);
    }

    private async Task ServeAsync(Func<McpRequest, CancellationToken, Task<McpReply>> execute,
        Action failed, CancellationToken shutdown)
    {
        try
        {
            while (!shutdown.IsCancellationRequested)
            {
                await pipe.WaitForConnectionAsync(shutdown).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(shutdown);
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                var ct = timeout.Token;
                try
                {
                    var line = await ReadFrameAsync(pipe, ct).ConfigureAwait(false);
                    if (JsonSerializer.Deserialize<McpRequest>(line) is not { } request) continue;
                    var response = await execute(request, ct).WaitAsync(ct).ConfigureAwait(false);
                    await WriteFrameAsync(pipe, response, ct).ConfigureAwait(false);
                    // Wait for the reader to consume the reply before disconnecting.
                    await pipe.ReadAsync(new byte[1], ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or JsonException or OperationCanceledException
                                           or InvalidDataException) { }
                finally
                {
                    if (!shutdown.IsCancellationRequested) pipe.Disconnect();
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!shutdown.IsCancellationRequested) failed();
        }
    }

    internal static async Task<McpReply> SendAsync(McpRequest request, string? testName = null)
    {
        if (testName is null && !OperatingSystem.IsWindows())
            return new(false, "桌面连接需要 Windows。");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(18));
        using var client = new NamedPipeClientStream(".", testName ?? PipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Anonymous);
        try
        {
            await client.ConnectAsync(800, timeout.Token).ConfigureAwait(false);
            await WriteFrameAsync(client, request, timeout.Token).ConfigureAwait(false);
            var line = await ReadFrameAsync(client, timeout.Token).ConfigureAwait(false);
            return JsonSerializer.Deserialize<McpReply>(line) ?? new(false, "未收到有效响应。");
        }
        catch (TimeoutException) { return new(false, "请先打开定时版，并在主窗口启用本机 MCP。"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            JsonException or InvalidDataException or OperationCanceledException)
        {
            return new(false, "未能确认结果，请先在客户端检查状态，勿自动重试。");
        }
    }

    private static async Task WriteFrameAsync(Stream stream, object value, CancellationToken ct)
    {
        var data = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value) + "\n");
        await stream.WriteAsync(data, ct).ConfigureAwait(false);
    }

    private static async Task<string> ReadFrameAsync(Stream stream, CancellationToken ct)
    {
        var data = new byte[stream is NamedPipeServerStream ? 4096 : 524288];
        int count = 0;
        while (count < data.Length)
        {
            int n = await stream.ReadAsync(data.AsMemory(count), ct).ConfigureAwait(false);
            if (n == 0) throw new EndOfStreamException();
            int end = Array.IndexOf(data, (byte)'\n', count, n);
            if (end >= 0) return Encoding.UTF8.GetString(data, 0, end);
            count += n;
        }
        throw new InvalidDataException();
    }

    public void Dispose()
    {
        stop.Cancel();
        pipe.Dispose();
        stop.Dispose();
    }
}
