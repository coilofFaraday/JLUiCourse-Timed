// JLUiCourse-Timed, 2026-12-29. GPLv3, see LICENSE.txt.
using System.Text.Json.Nodes;
using iCourse.Services;

namespace iCourse.Tests.Services;

public sealed class McpTests
{
    private readonly List<McpRequest> sent = [];

    private async Task<McpServer> Initialize()
    {
        var server = new McpServer(request =>
        {
            sent.Add(request);
            return Task.FromResult(new McpReply(true, request.Tool));
        });
        var result = await server.HandleAsync("""{"jsonrpc":"2.0","method":"initialize","id":"a","params":{"protocolVersion":"2025-06-18"}}""");
        Assert.Equal("2025-06-18", JsonNode.Parse(result!)!["result"]!["protocolVersion"]!.GetValue<string>());
        Assert.Null(await server.HandleAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""));
        return server;
    }

    [Fact]
    public async Task ServerRequiresHandshakeAndDeclaresControls()
    {
        const string list = """{"jsonrpc":"2.0","method":"tools/list","id":3}""";
        var uninitialized = new McpServer(_ => throw new InvalidOperationException());
        Assert.Contains("-32002", await uninitialized.HandleAsync(list));
        Assert.Contains("-32700", await uninitialized.HandleAsync("{"));
        var server = await Initialize();
        var result = JsonNode.Parse((await server.HandleAsync(list))!)!["result"]!["tools"]!.AsArray();
        Assert.Equal(15, result.Select(t => t!["name"]!.ToString()).Distinct().Count());
        foreach (var t in result.Where(t => !t!["annotations"]!["readOnlyHint"]!.GetValue<bool>()))
            Assert.Contains("confirm", t!["inputSchema"]!["required"]!.ToString());
        Assert.Empty(sent);
    }

    [Theory]
    [InlineData("start_selection", "{}")]
    [InlineData("request_login", """{"confirm":true,"password":"ignored"}""")]
    [InlineData("stop_selection", """{"confirm":false}""")]
    [InlineData("select_batch", """{"confirm":true}""")]
    [InlineData("search_courses", """{"keyword":"X","page":0}""")]
    [InlineData("arm_schedule", """{"target":"2099-12-30 08:59:40","confirm":"true"}""")]
    [InlineData("get_status", """{"extra":1}""")]
    [InlineData("set_mode", """{"mode":"invalid","confirm":true}""")]
    [InlineData("unknown", "{}")]
    public async Task RejectsInvalidInputBeforeCallingDesktop(string tool, string args)
    {
        var server = await Initialize();
        var res = await server.HandleAsync($$$"""{"jsonrpc":"2.0","method":"tools/call","id":4,"params":{"name":"{{{tool}}}","arguments":{{{args}}}}}""");
        Assert.Contains("-32602", res);
        Assert.Empty(sent);
    }

    [Fact]
    public async Task PreviewIsOfflineAndConfirmedWriteIsSentOnce()
    {
        var server = await Initialize();
        const string preview = """{"jsonrpc":"2.0","method":"tools/call","id":8,"params":{"name":"preview_schedule","arguments":{"target":"2099-12-30 08:59:40"}}}""";
        var reply = await server.HandleAsync(preview);
        Assert.Contains("2099-12-30T00:59:40", reply);
        Assert.Empty(sent);
        await server.HandleAsync("""{"jsonrpc":"2.0","method":"tools/call","id":9,"params":{"name":"start_selection","arguments":{"confirm":true}}}""");
        Assert.Equal(new McpRequest("start_selection", Confirm:true), Assert.Single(sent));
    }

    [Fact]
    public async Task LocalPipeWorksAcrossRepeatedRequests()
    {
        var name = "test-" + Guid.NewGuid().ToString("N");
        var failed = false;
        using var bridge = new McpBridge((r, _) => Task.FromResult(new McpReply(true, r.Tool)), () => failed = true, name);
        foreach (var tool in new[] { "get_status", "get_results", "list_batches" })
            Assert.Equal(new McpReply(true, tool), await McpBridge.SendAsync(new(tool), name));
        Assert.False(failed);
    }
}
