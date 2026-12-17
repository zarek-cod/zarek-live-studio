using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Zarek.Live.Core;

namespace Zarek.Live.Infrastructure;

internal static class WireProtocol
{
    public const int MaxLineBytes = 16384;
    private const long MaxNumber = 9007199254740991;
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    public static byte[] Request(string id, string op, object args) =>
        JsonSerializer.SerializeToUtf8Bytes(new { v = 1, kind = "request", id, op, args }, Options);

    public static ConnectorMessage? Decode(string line, Action<string, bool, string?, string?> response)
    {
        try
        {
            using var json = JsonDocument.Parse(line, new JsonDocumentOptions
                { MaxDepth = 12, AllowDuplicateProperties = false });
            var root = json.RootElement;
            if (Number(root, "v") != 1)
                return new(Invalid: true);

            return Text(root, "kind", 16) switch
            {
                "response" => OnResponse(root, response),
                "status" => new(Status: Status(root)),
                "event" => new(Event: Event(root.GetProperty("event"))),
                _ => new(Invalid: true)
            };
        }
        catch (Exception error) when (error is JsonException or ArgumentException or
            KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return new(Invalid: true);
        }
    }

    private static ConnectorMessage? OnResponse(JsonElement root, Action<string, bool, string?, string?> response)
    {
        Shape(root, "v", "kind", "id", "ok", "node", "code");
        response(Guid.ParseExact(Text(root, "id", 36), "D").ToString("D"),
            root.GetProperty("ok").GetBoolean(), OptText(root, "node", 40), OptText(root, "code", 32));
        return null;
    }

    private static ConnectorStatus Status(JsonElement root)
    {
        Shape(root, "v", "kind", "state", "code", "terminal", "retryAfterSeconds");
        var state = EnumValue<LiveState>(Text(root, "state", 16));
        if (state is not (LiveState.Connected or LiveState.Offline or LiveState.Ended or LiveState.Error or LiveState.Disconnected))
            throw new JsonException();
        var code = OptText(root, "code", 32) is { } raw ? EnumValue<FaultCode>(raw) : (FaultCode?)null;
        var retryAfter = root.TryGetProperty("retryAfterSeconds", out _) ?
            TimeSpan.FromSeconds(Number(root, "retryAfterSeconds", 0, 86400)) : (TimeSpan?)null;
        var terminal = !root.TryGetProperty("terminal", out var term) || term.GetBoolean();
        if ((!terminal && state != LiveState.Error) || (state == LiveState.Error && code is null))
            throw new JsonException();
        return new(state, code, terminal, retryAfter);
    }

    private static LiveEvent Event(JsonElement item)
    {
        Shape(item, "v", "id", "type", "at", "session", "origin", "user", "payload");
        if (Number(item, "v") != LiveEvent.ContractVersion)
            throw new JsonException();
        var type = EnumValue<EventType>(Text(item, "type", 20));
        Viewer? viewer = null;
        if (item.TryGetProperty("user", out var user))
        {
            Shape(user, "handle", "name", "role");
            var role = OptText(user, "role", 16);
            if (role is not (null or "moderator" or "subscriber" or "gifter" or "follower"))
                throw new JsonException();
            viewer = new(OptText(user, "handle", 64), OptText(user, "name", 128), role);
        }

        return new(Text(item, "id", 200), DateTimeOffset.ParseExact(Text(item, "at", 24),
                "yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal),
            Guid.ParseExact(Text(item, "session", 36), "D"), EnumValue<Origin>(Text(item, "origin", 12)),
            type, viewer, Payload(type, item.GetProperty("payload")));
    }

    private static EventPayload Payload(EventType type, JsonElement p)
    {
        switch (type)
        {
            case EventType.Comment:
                Shape(p, "text", "truncated");
                return new CommentPayload(Text(p, "text", 2048, 0), Bool(p, "truncated"));
            case EventType.Gift:
                Shape(p, "quantity", "final", "giftId", "name", "streakId", "diamondsPerItem", "streak");
                return new GiftPayload(Number(p, "quantity", 1), p.GetProperty("final").GetBoolean(),
                    OptText(p, "giftId", 64), OptText(p, "name", 128), OptText(p, "streakId", 256),
                    OptNumber(p, "diamondsPerItem"), Bool(p, "streak"));
            case EventType.Like:
                Shape(p, "count", "total");
                return new LikePayload(Number(p, "count"), OptNumber(p, "total"));
            case EventType.Viewers:
                Shape(p, "count");
                return new ViewersPayload(Number(p, "count"));
            case EventType.LiveEnd:
                Shape(p, "reason");
                var reason = Text(p, "reason", 16);
                return reason is "ended" or "suspended" ? new EndPayload(reason) : throw new JsonException();
            case EventType.Join:
            case EventType.Follow:
            case EventType.Share:
            case EventType.LiveStart:
                Shape(p);
                return new EmptyPayload();
            default:
                throw new JsonException();
        }
    }

    private static void Shape(JsonElement obj, params string[] names)
    {
        foreach (var property in obj.EnumerateObject())
            if (!names.Contains(property.Name, StringComparer.Ordinal))
                throw new JsonException();
    }

    private static string Text(JsonElement obj, string name, int max, int min = 1)
    {
        var value = obj.GetProperty(name).GetString() ?? throw new JsonException();
        if (value.Length < min || (value.Length > max && value.EnumerateRunes().Count() > max))
            throw new JsonException();
        return value;
    }

    private static string? OptText(JsonElement obj, string name, int max) =>
        obj.TryGetProperty(name, out _) ? Text(obj, name, max) : null;
    private static long? OptNumber(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out _) ? Number(obj, name) : null;
    private static bool Bool(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.GetBoolean();

    private static long Number(JsonElement obj, string name, long min = 0, long max = MaxNumber)
    {
        var value = obj.GetProperty(name).GetInt64();
        return value >= min && value <= max ? value : throw new JsonException();
    }

    private static T EnumValue<T>(string name) where T : struct, Enum =>
        Enum.TryParse<T>(name, true, out var value) && JsonNamingPolicy.CamelCase.ConvertName(value.ToString()) == name
            ? value : throw new JsonException();
}
