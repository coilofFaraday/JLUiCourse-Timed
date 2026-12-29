// Modified for JLUiCourse-Timed, 2026-12-29. See CHANGELOG.md and LICENSE.txt.
using Polly;
using Polly.Retry;
using System;
using System.Net.Http;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace iCourse.Helpers;

internal sealed class Http : HttpClient
{
    private readonly AsyncRetryPolicy retryPolicy;
    private readonly Logger logger;
    private readonly object dynamicHeadersGate = new();
    private string? origin;
    private Uri? referrer;

    public Http(TimeSpan timeout, Logger logger)
        : this(timeout, logger, CreateHandler())
    {
    }

    internal Http(TimeSpan timeout, Logger logger, HttpMessageHandler handler)
        : base(handler)
    {
        this.logger = logger;
        Timeout = timeout;
        BaseAddress = new Uri("https://icourses.jlu.edu.cn");

        DefaultRequestHeaders.Add("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,image/webp,image/apng,*/*;q=0.8,application/signed-exchange;v=b3;q=0.9");
        DefaultRequestHeaders.Add("Host", "icourses.jlu.edu.cn");
        DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/103.0.5060.114 Safari/537.36 Edg/103.0.1264.62");

        retryPolicy = Policy
            .Handle<TaskCanceledException>()
            .Or<HttpRequestException>()
            .WaitAndRetryForeverAsync(
                retryAttempt =>
                {
                    var waitTime = TimeSpan.FromMilliseconds(Math.Pow(2, Math.Min(retryAttempt, 8)));
                    logger.WriteLine($"重试第 {retryAttempt} 次，等待时间 {waitTime.TotalSeconds} 秒");
                    return waitTime;
                },
                onRetry: (exception, timeSpan) =>
                {
                    logger.WriteLine(exception is TaskCanceledException
                        ? $"重试超时，等待 {timeSpan.TotalSeconds} 秒后重试。"
                        : $"发生异常：{exception.GetType().Name}，等待 {timeSpan.TotalSeconds} 秒后重试。");
                });
    }

    private static HttpMessageHandler CreateHandler() =>
        new SocketsHttpHandler
        {
            UseCookies = true,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
            ConnectTimeout = TimeSpan.FromSeconds(5)
        };

    // One read only. Never let a retry loop outlive the scheduled start.
    internal async Task<string> ReadFavoritesOnceAsync(CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "xsxk/sc/clazz/list")
        {
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower
        };
        ApplyDynamicHeaders(request);
        using var response = await SendAsync(request, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
    }

    public void SetOrigin(string origin)
    {
        ArgumentNullException.ThrowIfNull(origin);
        lock (dynamicHeadersGate)
        {
            this.origin = origin;
        }
    }

    public void SetReferer(string referer)
    {
        ArgumentNullException.ThrowIfNull(referer);
        var uri = new Uri(referer);
        lock (dynamicHeadersGate)
        {
            referrer = uri;
        }
    }

    public void AddHeader(string key, string value)
    {
        DefaultRequestHeaders.Remove(key);
        DefaultRequestHeaders.Add(key, value);
    }

    public async Task<string> HttpGetAsync(string url)
    {
        return await retryPolicy.ExecuteAsync(async () =>
        {
            var request = new HttpRequestMessage(HttpMethod.Get, url);
            ApplyDynamicHeaders(request);

            using var response = await SendAsync(request);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync();
        });
    }

    public async Task<string> HttpPostAsync(string url, HttpContent? content)
    {
        return await HttpPostAsync(url, content, CancellationToken.None);
    }

    public async Task<string> HttpPostAsync(
        string url,
        HttpContent? content,
        CancellationToken token)
    {
        return await retryPolicy.ExecuteAsync(async cancellationToken =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = content
            };
            ApplyDynamicHeaders(request);

            using var response = await SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync(cancellationToken);
        }, token);
    }

    internal async Task GetOnceAsync(string path, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        ApplyDynamicHeaders(request);
        using var response = await SendAsync(request, token);
        response.EnsureSuccessStatusCode();
    }

    internal async Task<string> PostOnceAsync(string path, HttpContent content, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = content };
        ApplyDynamicHeaders(request);
        using var response = await SendAsync(request, token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(token);
    }

    private void ApplyDynamicHeaders(HttpRequestMessage request)
    {
        string? originSnapshot;
        Uri? referrerSnapshot;
        lock (dynamicHeadersGate)
        {
            originSnapshot = origin;
            referrerSnapshot = referrer;
        }

        if (originSnapshot is not null)
        {
            request.Headers.Add("Origin", originSnapshot);
        }

        request.Headers.Referrer = referrerSnapshot;
    }
}
