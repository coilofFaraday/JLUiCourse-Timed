// Modified for JLUiCourse-Timed, 2026-12-29. See CHANGELOG.md and LICENSE.txt.
using iCourse.Models;

namespace iCourse.Services;

public interface ICourseSelectionTransport
{
    Task<CourseSelectionAttempt> SendAsync(Course course, CancellationToken token);
}

public sealed class CourseSelectionHttpTransport : ICourseSelectionTransport
{
    private const string Origin = "https://icourses.jlu.edu.cn";
    private const string SelectionEndpoint = "xsxk/sc/clazz/addxk";

    private readonly HttpClient client;
    private readonly Uri referrer;
    internal SelectionSchedule? Schedule { get; init; }
    internal Task? Release { get; init; }
    internal Action<DateTimeOffset>? Dispatched { get; init; }
    internal Action<DateTimeOffset, TimeSpan>? FirstResponse { get; init; }
    private int firstSend;
    private readonly object gate = new();

    public CourseSelectionHttpTransport(HttpClient client, string batchId)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(batchId);

        this.client = client;
        referrer = new Uri(
            $"{Origin}/xsxk/elective/grablessons?batchId={batchId}");
    }

    public async Task<CourseSelectionAttempt> SendAsync(
        Course course,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(course);

        using var request = new HttpRequestMessage(HttpMethod.Post, SelectionEndpoint)
        {
            Version = System.Net.HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
            Content = new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["clazzId"] = course.CourseId,
                    ["secretVal"] = course.SecretVal,
                    ["clazzType"] = string.IsNullOrWhiteSpace(course.TeachingClassType)
                        ? course.SelectType.ToString()
                        : course.TeachingClassType
                })
        };
        request.Headers.Referrer = referrer;
        request.Headers.Add("Origin", Origin);

        using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        // All form encoding and header construction finishes before the shared release.
        if (Release is { IsCompletedSuccessfully: false } ready)
            await ready.WaitAsync(token).ConfigureAwait(false);
        if (client.Timeout != Timeout.InfiniteTimeSpan)
            requestTimeout.CancelAfter(client.Timeout);

        DateTimeOffset? dispatched = null;
        if (Schedule is { } schedule)
        {
            lock (gate)
            {
                token.ThrowIfCancellationRequested();
                if (firstSend == 0)
                {
                    var now = schedule.Now;
                    firstSend = schedule.IsOnTime(now) ? 1 : -1;
                    if (firstSend == 1) dispatched = now;
                }
                if (firstSend == -1)
                    throw new MissedStartException();
            }
        }
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        var responseTask = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, requestTimeout.Token);
        if (dispatched is { } sent) Dispatched?.Invoke(sent);
        using var response = await responseTask.ConfigureAwait(false);
        var body = await response.Content
            .ReadAsStringAsync(requestTimeout.Token)
            .ConfigureAwait(false);
        if (dispatched is { } at)
            FirstResponse?.Invoke(at, System.Diagnostics.Stopwatch.GetElapsedTime(start));
        var retryAfter = response.Headers.RetryAfter?.Delta;
        if (retryAfter is null && response.Headers.RetryAfter?.Date is { } retryDate)
        {
            retryAfter = retryDate - DateTimeOffset.UtcNow;
        }

        return new CourseSelectionAttempt(
            response.StatusCode,
            body,
            retryAfter);
    }
}

internal sealed class MissedStartException : Exception;
