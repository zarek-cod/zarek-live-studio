using System.Globalization;
using System.Text.RegularExpressions;

namespace Zarek.Live.Core;

public enum Origin { Real, Simulated }
public enum LiveState { Disconnected, Connecting, Connected, Offline, Reconnecting, Ended, Error }
public enum FaultCode
{
    InvalidAccount, Offline, Network, Provider, Access, RateLimit, ProcessExited, Timeout, Protocol,
    Dns, Tls, WebSocket, Http, Unavailable, Incompatible, Dependency, Internal, Unknown, Restricted
}
public enum EventType { Comment, Gift, Join, Follow, Share, Like, Viewers, LiveStart, LiveEnd, Connection, Error }

public record Viewer(string? Handle, string? Name, string? Role);
public abstract record EventPayload;
public sealed record EmptyPayload : EventPayload;
public sealed record CommentPayload(string Text, bool Truncated = false) : EventPayload;
public sealed record GiftPayload(long Quantity, bool Final, string? GiftId = null, string? Name = null,
    string? StreakId = null, long? DiamondsPerItem = null, bool Streak = false) : EventPayload;
public sealed record LikePayload(long Count, long? Total) : EventPayload;
public sealed record ViewersPayload(long Count) : EventPayload;
public sealed record EndPayload(string Reason) : EventPayload;
public sealed record StatePayload(LiveState State) : EventPayload;
public sealed record ErrorPayload(FaultCode Code) : EventPayload;
public sealed record LiveEvent(string Id, DateTimeOffset At, Guid Session, Origin Origin,
    EventType Type, Viewer? User, EventPayload Payload)
{
    public const int ContractVersion = 1;
}

public static partial class TikTokUsername
{
    public static string? Normalize(string? input)
    {
        var name = input?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 2048)
            return null;

        if (name.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(name, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps ||
                !url.IsDefaultPort || url.UserInfo.Length != 0 ||
                url.IdnHost is not ("tiktok.com" or "www.tiktok.com" or "m.tiktok.com"))
                return null;

            // Match the original URL path so dot segments cannot resolve to a different account.
            var authorityEnd = name.IndexOf('/', name.IndexOf("://", StringComparison.Ordinal) + 3);
            if (authorityEnd < 0)
                return null;
            var match = ProfilePath().Match(name[authorityEnd..].Split('?', '#')[0]);
            if (!match.Success)
                return null;
            name = match.Groups[1].Value;
        }

        name = name.TrimStartSingle('@').ToLower(CultureInfo.InvariantCulture);
        return Handle().IsMatch(name) ? name : null;
    }

    private static string TrimStartSingle(this string value, char prefix) =>
        value.StartsWith(prefix) ? value[1..] : value;

    [GeneratedRegex(@"\A[a-z0-9_](?:[a-z0-9_.]{0,22}[a-z0-9_])?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Handle();

    [GeneratedRegex(@"\A/(@[A-Za-z0-9_.]+)(?:/live)?/?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ProfilePath();
}
