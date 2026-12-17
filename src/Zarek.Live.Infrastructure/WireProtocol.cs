using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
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

    public static ConnectorMessage? Decode(string line, Action<string, bool, string?, string?, string?> response)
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
                "progress" => new(Stage: Progress(root)),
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

    private static ConnectorMessage? OnResponse(JsonElement root, Action<string, bool, string?, string?, string?> response)
    {
        Shape(root, "v", "kind", "id", "ok", "node", "code", "connectorVersion");
        response(Guid.ParseExact(Text(root, "id", 36), "D").ToString("D"),
            root.GetProperty("ok").GetBoolean(), Version(root, "node", true), OptText(root, "code", 32),
            Version(root, "connectorVersion", false));
        return null;
    }

    private static ConnectionStage Progress(JsonElement root)
    {
        Shape(root, "v", "kind", "stage");
        return EnumValue<ConnectionStage>(Text(root, "stage", 24));
    }

    private static ConnectorStatus Status(JsonElement root)
    {
        Shape(root, "v", "kind", "state", "code", "terminal", "retryAfterSeconds", "retryable", "diagnostic");
        var state = EnumValue<LiveState>(Text(root, "state", 16));
        if (state is not (LiveState.Connected or LiveState.Offline or LiveState.Ended or LiveState.Error or LiveState.Disconnected))
            throw new JsonException();
        var code = OptText(root, "code", 32) is { } raw ? EnumValue<FaultCode>(raw) : (FaultCode?)null;
        var retryAfter = root.TryGetProperty("retryAfterSeconds", out _) ?
            TimeSpan.FromSeconds(Number(root, "retryAfterSeconds", 0, 86400)) : (TimeSpan?)null;
        var terminal = !root.TryGetProperty("terminal", out var term) || term.GetBoolean();
        if ((!terminal && state != LiveState.Error) || (state == LiveState.Error && code is null))
            throw new JsonException();
        var diagnostic = root.TryGetProperty("diagnostic", out var data) ? Diagnostic(data) : null;
        if (diagnostic is not null && diagnostic.Fault != code)
            throw new JsonException();
        return new(state, code, terminal, retryAfter,
            root.TryGetProperty("retryable", out var retry) ? retry.GetBoolean() : null, diagnostic);
    }

    public static ConnectorDiagnostic? DecodeStderr(string line)
    {
        try
        {
            using var json = JsonDocument.Parse(line, new JsonDocumentOptions
                { MaxDepth = 6, AllowDuplicateProperties = false });
            var root = json.RootElement;
            Shape(root, "v", "kind", "diagnostic");
            return Number(root, "v") == 1 && Text(root, "kind", 16) == "diagnostic"
                ? Diagnostic(root.GetProperty("diagnostic")) : null;
        }
        catch (Exception error) when (error is JsonException or ArgumentException or
            KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static ConnectorDiagnostic Diagnostic(JsonElement root)
    {
        Shape(root, "id", "at", "connectorVersion", "nodeVersion", "stage", "fault", "exceptionType", "cause",
            "httpStatus", "webSocketCode", "elapsedMs", "attempt", "retryAfterSeconds");
        var type = OptText(root, "exceptionType", 32);
        var cause = OptText(root, "cause", 48);
        if (type is not (null or "UserNotFound" or "UserOffline" or "TikTokRequestError" or "SocketOpenFailed"
            or "ReconnectFailed" or "SocketError" or "SocketOpenError" or "SocketCloseError" or "TypeError"
            or "RangeError" or "Error" or "AbortError" or "TimeoutError" or "AggregateError" or "DependencyError"
            or "NormalizationError"))
            throw new JsonException();
        if (cause is not (null or "rateLimited" or "httpDenied" or "socketPolicy" or "roomOffline"
            or "accountNotVisible" or "sessionUnavailable" or "httpTimeout" or "httpUnavailable" or "httpFailure"
            or "operationTimeout" or "roomResponseInvalid" or "normalizationFailed" or "dependencyLoadFailed"
            or "socketTemporary" or "socketInterrupted" or "socketUnconfirmed" or "unclassified"
            or "EAI_AGAIN" or "ENOTFOUND" or "ETIMEDOUT" or "UND_ERR_CONNECT_TIMEOUT" or "UND_ERR_HEADERS_TIMEOUT"
            or "UND_ERR_BODY_TIMEOUT" or "ECONNRESET" or "ECONNREFUSED" or "ECONNABORTED" or "ENETDOWN"
            or "ENETUNREACH" or "EHOSTUNREACH" or "EPIPE" or "UND_ERR_SOCKET" or "CERT_HAS_EXPIRED"
            or "CERT_NOT_YET_VALID" or "DEPTH_ZERO_SELF_SIGNED_CERT" or "SELF_SIGNED_CERT_IN_CHAIN"
            or "UNABLE_TO_VERIFY_LEAF_SIGNATURE" or "UNABLE_TO_GET_ISSUER_CERT_LOCALLY"
            or "ERR_TLS_CERT_ALTNAME_INVALID" or "ERR_SSL_WRONG_VERSION_NUMBER" or "ERR_TLS_HANDSHAKE_TIMEOUT"
            or "ERR_MODULE_NOT_FOUND" or "MODULE_NOT_FOUND" or "ERR_PACKAGE_PATH_NOT_EXPORTED"))
            throw new JsonException();

        return new(Guid.ParseExact(Text(root, "id", 36), "D"),
            DateTimeOffset.ParseExact(Text(root, "at", 24), "yyyy-MM-dd'T'HH:mm:ss.fff'Z'",
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal),
            Version(root, "connectorVersion", false) ?? throw new JsonException(),
            Version(root, "nodeVersion", true) ?? throw new JsonException(),
            EnumValue<ConnectionStage>(Text(root, "stage", 24)), EnumValue<FaultCode>(Text(root, "fault", 24)),
            type, cause, OptInt(root, "httpStatus", 100, 599), OptInt(root, "webSocketCode", 1000, 4999),
            (int)Number(root, "elapsedMs", 0, int.MaxValue), (int)Number(root, "attempt", 1, 9),
            OptInt(root, "retryAfterSeconds", 0, 86400));
    }

    private static int? OptInt(JsonElement root, string name, int minimum, int maximum) =>
        root.TryGetProperty(name, out _) ? (int)Number(root, name, minimum, maximum) : null;

    private static string? Version(JsonElement root, string name, bool runtime)
    {
        var value = OptText(root, name, 40);
        var pattern = runtime ? @"\Av[0-9]{1,4}\.[0-9]{1,4}\.[0-9]{1,4}\z" :
            @"\A[0-9]{1,4}\.[0-9]{1,4}\.[0-9]{1,4}(?:-preview)?\z";
        return value is null || Regex.IsMatch(value, pattern, RegexOptions.CultureInvariant)
            ? value : throw new JsonException();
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
