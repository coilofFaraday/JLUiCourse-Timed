// Modified for JLUiCourse-Timed, 2026-12-29. See CHANGELOG.md and LICENSE.txt.
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace iCourse.Services;

// A UTC origin paired with a performance counter. Advancing it never reads the wall clock.
internal sealed record ClockAnchor(DateTimeOffset Utc, long Stamp, string Status)
{
    public DateTimeOffset Read(TimeProvider clock) => Utc + clock.GetElapsedTime(Stamp);

    public static ClockAnchor Capture(TimeProvider clock, string status)
    {
        long before = clock.GetTimestamp();
        var utc = clock.GetUtcNow();
        long after = clock.GetTimestamp();
        return new ClockAnchor(utc, before + (after - before) / 2, status);
    }
}

internal readonly record struct NtpSample(string Host, TimeSpan Offset, TimeSpan RoundTrip);

internal static class NetworkClock
{
    private static readonly string[] Hosts = ["ntp.aliyun.com", "ntp1.aliyun.com", "ntp.tencent.com", "ntp.ntsc.ac.cn"];
    private const long Unit = TimeSpan.TicksPerSecond;
    private const long EpochSeconds = 2208988800L;

    public static async Task<ClockAnchor> ReadAsync(TimeProvider clock, CancellationToken token)
    {
        var origin = ClockAnchor.Capture(clock, "校时不可用，按本机时间计时");
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(TimeSpan.FromMilliseconds(1800));
        var samples = await Task.WhenAll(Hosts.Select(host =>
            QueryAsync(host, clock, origin, budget.Token))).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return Choose(origin, samples.OfType<NtpSample>());
    }

    internal static ClockAnchor Choose(ClockAnchor origin, IEnumerable<NtpSample> raw)
    {
        var candidates = raw.Where(s => s.RoundTrip >= TimeSpan.Zero &&
                s.RoundTrip <= TimeSpan.FromMilliseconds(300) && s.Offset.Duration() <= TimeSpan.FromSeconds(5))
            .OrderBy(s => s.RoundTrip).DistinctBy(s => s.Host).ToArray();
        // Require agreement from another server. Don't average in a much slower route.
        foreach (var sample in candidates)
        {
            if (!candidates.Any(other => other.Host != sample.Host &&
                (other.Offset - sample.Offset).Duration().TotalMilliseconds <= 50)) continue;
            var correction = sample.Offset.TotalMilliseconds;
            return origin with
            {
                Utc = origin.Utc + sample.Offset,
                Status = $"已校时  ·  修正 {correction:+0.0;-0.0;0} ms  ·  往返 {sample.RoundTrip.TotalMilliseconds:F1} ms  ·  {sample.Host}"
            };
        }
        return origin with { Status = "有效时间源不足或结果不一致，按本机时间计时" };
    }

    private static async Task<NtpSample?> QueryAsync(string host, TimeProvider clock,
        ClockAnchor origin, CancellationToken token)
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            var addresses = await Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork, token)
                .ConfigureAwait(false);
            if (addresses.Length == 0) return null;
            await socket.ConnectAsync(new IPEndPoint(addresses[0], 123), token).ConfigureAwait(false);
            var request = new byte[48];
            var reply = new byte[512];
            request[0] = 0x23; // NTPv4, client
            var sent = origin.Read(clock);
            WriteTimestamp(request.AsSpan(40), sent);
            await socket.SendAsync(request, SocketFlags.None, token).ConfigureAwait(false);
            int size = await socket.ReceiveAsync(reply, SocketFlags.None, token).ConfigureAwait(false);
            var received = origin.Read(clock);
            return Parse(host, request, reply.AsSpan(0, size), sent, received);
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException
                                   or IOException or System.Security.SecurityException)
        {
            return null;
        }
    }

    // RFC 5905, section 8. Server receive/transmit timestamps remove server processing time.
    internal static NtpSample? Parse(string host, ReadOnlySpan<byte> request, ReadOnlySpan<byte> reply,
        DateTimeOffset sent, DateTimeOffset received)
    {
        if (reply.Length < 48 || request.Length < 48 || (reply[0] >> 6) == 3 ||
            (reply[0] & 7) != 4 || ((reply[0] >> 3) & 7) is not (3 or 4) ||
            reply[1] is 0 or > 15 || !request.Slice(40, 8).SequenceEqual(reply.Slice(24, 8)) ||
            BinaryPrimitives.ReadUInt64BigEndian(reply[32..]) == 0 ||
            BinaryPrimitives.ReadUInt64BigEndian(reply[40..]) == 0) return null;
        var t2 = ReadTimestamp(reply[32..], sent);
        var t3 = ReadTimestamp(reply[40..], sent);
        var rtt = (received - sent) - (t3 - t2);
        if (t3 < t2 || rtt < TimeSpan.Zero) return null;
        var offset = ((t2 - sent) + (t3 - received)) / 2;
        return new NtpSample(host, offset, rtt);
    }

    internal static void WriteTimestamp(Span<byte> dest, DateTimeOffset value)
    {
        long seconds = value.ToUnixTimeSeconds() + EpochSeconds;
        BinaryPrimitives.WriteUInt32BigEndian(dest, unchecked((uint)seconds));
        BinaryPrimitives.WriteUInt32BigEndian(dest[4..], (uint)(((value.UtcTicks % Unit) << 32) / Unit));
    }

    private static DateTimeOffset ReadTimestamp(ReadOnlySpan<byte> source, DateTimeOffset near)
    {
        long seconds = near.ToUnixTimeSeconds() + EpochSeconds;
        // Choose the era nearest the client, including after the 2036 wrap.
        int delta = unchecked((int)(BinaryPrimitives.ReadUInt32BigEndian(source) - (uint)seconds));
        long ticks = ((long)BinaryPrimitives.ReadUInt32BigEndian(source[4..]) * Unit) >> 32;
        return DateTimeOffset.FromUnixTimeSeconds(near.ToUnixTimeSeconds() + delta).AddTicks(ticks);
    }
}

public sealed record ClockStatusMessage(string Text);
