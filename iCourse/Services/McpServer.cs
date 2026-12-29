// JLUiCourse-Timed, 2026-12-29. GPLv3, see LICENSE.txt.
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace iCourse.Services;

// Stdio only: never start Avalonia, read credentials or log to stdout here.
internal sealed class McpServer(Func<McpRequest, Task<McpReply>> send)
{
    private static readonly string[] Versions = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];
    private bool initialized;
    private bool ready;

    internal static void Run()
    {
        using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false))
            { AutoFlush = true, NewLine = "\n" };
        var server = new McpServer(request => McpBridge.SendAsync(request));
        // A partial or oversized line must never be interpreted as a second command.
        var line = new StringBuilder();
        while (input.Read() is var ch && ch >= 0)
        {
            if (ch != '\n')
            {
                if (line.Length >= 65536) return;
                line.Append((char)ch);
                continue;
            }
            if (line.Length > 0 && server.HandleAsync(line.ToString()).GetAwaiter().GetResult() is { } reply)
                output.WriteLine(reply);
            line.Clear();
        }
    }

    private sealed record ToolSpec(string Name, string Description, string? Field = null, bool Write = false)
    {
        public object Describe()
        {
            var props = new Dictionary<string, object>();
            var required = new List<string>();
            if (Field is not null)
            {
                props[Field] = new { type = "string", minLength = 1, maxLength = 120 };
                required.Add(Field);
            }
            if (Name == "search_courses")
                props["page"] = new { type = "integer", minimum = 1, maximum = 1000 };
            if (Write)
            {
                props["confirm"] = new { type = "boolean", @enum = new[] { true },
                    description = "用户明确同意此次操作后传 true" };
                required.Add("confirm");
            }
            return new
            {
                name = Name, description = Description,
                inputSchema = new { type = "object", properties = props, required, additionalProperties = false },
                annotations = new { readOnlyHint = !Write, destructiveHint = Write,
                    openWorldHint = Name is not ("get_status" or "preview_schedule" or "get_results") }
            };
        }
    }

    private static readonly ToolSpec[] Specs =
    [
        new("get_status", "查看批次就绪、MCP 权限、模式、定时设置和进度计数。"),
        new("preview_schedule", "离线检查北京时间 yyyy-MM-dd HH:mm:ss，换算 UTC，不启用定时。", "target"),
        new("test_clock", "通过 NTP 测试时间源，不修改系统时间。"),
        new("request_login", "用桌面窗口中已填写的账号启动登录，需用户在窗口完成验证码。不要传入凭据。", Write: true),
        new("list_batches", "查看登录后可用的批次、编号和当前选择。"),
        new("select_batch", "按 list_batches 返回的 batchId 切换批次。", "batchId", true),
        new("search_courses", "按 keyword 分页查课，page 从 1 开始，每页 15 条。", "keyword"),
        new("add_favorite", "将最近一页搜索结果中的 courseId 加入当前批次收藏。", "courseId", true),
        new("list_favorites", "查看当前批次的收藏。提交前请与用户核对列表。"),
        new("set_mode", "设置模式，mode 为 rush 或 scavenge。", "mode", true),
        new("arm_schedule", "按北京时间 yyyy-MM-dd HH:mm:ss 定时选课，预读、校时及迟到容忍时间沿用桌面定时设置。", "target", true),
        new("cancel_schedule", "取消匹配的等待中计划，target 为原北京时间。", "target", true),
        new("start_selection", "立即对当前批次所有收藏发起真实选课。仅在用户核对后调用。", Write: true),
        new("stop_selection", "停止正在进行的尝试，不能撤回已发送请求或退课。", Write: true),
        new("get_results", "读取本轮各门课程的结果、状态、尝试次数和耗时。")
    ];

    internal async Task<string?> HandleAsync(string line)
    {
        JsonNode? id = null;
        string Error(int code, string message) =>
            JsonSerializer.Serialize(new { jsonrpc = "2.0", id, error = new { code, message } });
        string Result(object result) => JsonSerializer.Serialize(new { jsonrpc = "2.0", id, result });
        JsonObject? request;
        try { request = JsonNode.Parse(line) as JsonObject; }
        catch (JsonException) { return Error(-32700, "Parse error"); }

        try
        {
            if (request is null || request["jsonrpc"]?.GetValue<string>() != "2.0" ||
                request["method"]?.GetValue<string>() is not { } method)
                return Error(-32600, "Invalid Request");
            if (!request.TryGetPropertyValue("id", out id))
            {
                if (method == "notifications/initialized" && initialized) ready = true;
                return null;
            }
            if (id?.GetValueKind() is not (JsonValueKind.Number or JsonValueKind.String))
            {
                id = null;
                return Error(-32600, "Invalid request ID");
            }
            if (method == "ping") return Result(new { });
            if (request["params"] is not (null or JsonObject)) return Error(-32602, "Invalid params");
            var args = request["params"] as JsonObject ?? new JsonObject();
            if (method == "initialize")
            {
                if (initialized) return Error(-32600, "Already initialized");
                if (args["protocolVersion"]?.GetValue<string>() is not { } version)
                    return Error(-32602, "Missing protocol version");
                initialized = true;
                return Result(new
                {
                    protocolVersion = Versions.Contains(version) ? version : Versions[0],
                    capabilities = new { tools = new { listChanged = false } },
                    serverInfo = new { name = "jluicourse-timed", version = "1.0.0" }
                });
            }
            if (!ready) return Error(-32002, "Not initialized");
            if (method == "tools/list") return Result(new { tools = Specs.Select(s => s.Describe()) });
            if (method != "tools/call") return Error(-32601, "Method not found");
            if (args["arguments"] is not (null or JsonObject)) return Error(-32602, "Invalid arguments");
            var input = args["arguments"] as JsonObject ?? new JsonObject();
            var name = args["name"]?.GetValue<string>();
            var spec = Specs.SingleOrDefault(t => t.Name == name);
            if (spec is null) return Error(-32602, "Unknown tool");
            string? target = spec.Field is null ? null : input[spec.Field]?.GetValue<string>()?.Trim();
            var paged = spec.Name == "search_courses" && input.ContainsKey("page");
            int page = paged ? input["page"]?.GetValue<int>() ?? 0 : 1;
            if (input.Count != (spec.Field is null ? 0 : 1) + (spec.Write ? 1 : 0) + (paged ? 1 : 0)
                || (spec.Write && input["confirm"]?.GetValue<bool>() != true)
                || page is < 1 or > 1000
                || (spec.Field is not null && (string.IsNullOrWhiteSpace(target) || target.Length > 120)))
                return Error(-32602, "Invalid arguments or missing confirmation");

            McpReply reply;
            if (name == "set_mode" && target is not ("rush" or "scavenge"))
                return Error(-32602, "Invalid mode");
            if (name == "preview_schedule")
            {
                var now = DateTimeOffset.UtcNow;
                reply = SelectionSchedule.TryParse(target, out var at) && at > now
                    ? new(true, "预览完成，未启用定时。", new
                    {
                        beijing = at.ToString(SelectionSchedule.Format, CultureInfo.InvariantCulture),
                        utc = at.UtcDateTime.ToString("O"), remainingSeconds = Math.Ceiling((at - now).TotalSeconds)
                    })
                    : new(false, "需要未来的北京时间 yyyy-MM-dd HH:mm:ss。");
            }
            else
            {
                reply = await send(new McpRequest(spec.Name, target, spec.Write, page)).ConfigureAwait(false);
            }
            return Result(new { isError = !reply.Ok, content = new[] { new
                { type = "text", text = JsonSerializer.Serialize(new { message = reply.Message, data = reply.Data }) } } });
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or JsonException or FormatException or OverflowException)
        {
            return Error(-32602, "Invalid params");
        }
    }
}
