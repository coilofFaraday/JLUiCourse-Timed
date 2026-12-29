// JLUiCourse-Timed, 2026-12-29. GPLv3, see LICENSE.txt.
using System.Text;
using System.Text.Json;
using iCourse.Models;
using iCourse.Services;
using Newtonsoft.Json.Linq;

namespace iCourse.Helpers;

public partial class JLUiCourseApi
{
    private IReadOnlyList<BatchInfo> availableBatches = [];
    private List<Course> lastPage = [];
    private int keepAliveStarted;
    internal bool LoginInProgress { get; private set; }
    internal bool HasBatch => batch is not null;
    internal bool Offline => Volatile.Read(ref offline) != 0;

    internal McpReply Batches() => new(true, "批次列表", new
    {
        selected = batch?.batchId,
        batches = availableBatches.Select(b => new
        {
            b.batchId, b.batchName, b.beginTime, b.endTime, b.canSelect
        }).ToArray()
    });

    private static object Summary(Course c) => new
    {
        id = c.CourseId, name = c.Name, teacher = c.TeacherName,
        campus = c.Campus, location = c.ClassLocation
    };

    internal async Task<McpReply> CatalogAsync(McpRequest request, CancellationToken ct)
    {
        if (client is null || string.IsNullOrEmpty(token) || Offline || LoginInProgress)
            return new(false, "请在客户端完成登录。");
        if (request.Tool == "select_batch")
        {
            if (!request.Confirm || string.IsNullOrWhiteSpace(request.Target)) return new(false, "请确认切换批次。");
            var next = availableBatches.SingleOrDefault(b => b.batchId == request.Target && b.canSelect);
            if (next is null) return new(false, "批次不可用。");
            if (batch?.batchId == next.batchId) return new(true, "已在所选批次。");
            await ApplyBatchAsync(next, ct);
            return batch?.batchId == next.batchId ? new(true, "批次已切换。") : new(false, "切换批次失败。");
        }
        if (batch is null) return new(false, "请先选择批次。");
        client.SetOrigin("https://icourses.jlu.edu.cn");
        client.SetReferer("https://icourses.jlu.edu.cn/xsxk/elective/grablessons?batchId=" + Uri.EscapeDataString(batch.batchId));
        if (request.Tool == "list_favorites")
        {
            var favorites = await GetFavoriteCoursesAsync(ct, true);
            return new(true, "当前收藏", favorites.Select(Summary).ToArray());
        }
        if (request.Tool == "search_courses" && request.Page is >= 1 and <= 1000 &&
            request.Target is { Length: > 0 and <= 120 })
        {
            lastPage = [];
            using var content = new StringContent(JsonSerializer.Serialize(new
            {
                teachingClassType = "XGKC", pageNumber = request.Page, pageSize = 15,
                orderBy = "", KEY = request.Target
            }), Encoding.UTF8, "application/json");
            var response = await client.PostOnceAsync("xsxk/elective/jlu/clazz/list", content, ct);
            var json = JObject.Parse(response);
            if (json["code"]?.ToObject<int>() != 200 || json["data"]?["rows"] is not JArray rows)
                return new(false, "查询失败，请检查登录状态。");
            lastPage = rows.Select(row => new Course(row)).ToList();
            return new(true, "课程查询结果", lastPage.Select(Summary).ToArray());
        }
        if (request.Tool != "add_favorite" || !request.Confirm || string.IsNullOrWhiteSpace(request.Target))
            return new(false, "请确认收藏操作。");
        var course = lastPage.SingleOrDefault(c => c.CourseId == request.Target);
        if (course is null) return new(false, "请先查询该课程，再使用当前页的课程编号。");
        lastPage.Remove(course);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["clazzId"] = course.CourseId, ["secretVal"] = course.SecretVal, ["clazzType"] = "XGKC"
        });
        var result = await client.PostOnceAsync("xsxk/sc/clazz/add", form, ct);
        return JObject.Parse(result)["code"]?.ToObject<int>() == 200
            ? new(true, "已加入收藏。") : new(false, "未能确认收藏，请核对收藏列表。");
    }
}
