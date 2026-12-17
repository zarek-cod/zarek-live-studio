namespace Zarek.Live.Core;

public sealed record ConnectionOptions(bool AutoReconnect = true, int MaxRetries = 4,
    int InitialDelayMs = 2000, int MaxDelayMs = 45000)
{
    public ConnectionOptions Validated() => new(AutoReconnect, Math.Clamp(MaxRetries, 0, 8),
        Math.Clamp(InitialDelayMs, 1000, 30000), Math.Clamp(MaxDelayMs, Math.Clamp(InitialDelayMs, 1000, 30000), 120000));

    public TimeSpan Delay(int attempt, double jitter, TimeSpan? retryAfter) =>
        TimeSpan.FromMilliseconds(Math.Max(retryAfter?.TotalMilliseconds ?? 0,
            Math.Min(MaxDelayMs, InitialDelayMs * Math.Pow(2, attempt) * (0.8 + 0.4 * jitter))));
}

public sealed record ConnectRequest(Guid Session, Origin Origin, string Username, int Attempt = 0);
public sealed record ConnectorStatus(LiveState State, FaultCode? Fault = null, bool Terminal = true,
    TimeSpan? RetryAfter = null);
public sealed record ConnectorMessage(LiveEvent? Event = null, ConnectorStatus? Status = null, bool Invalid = false);
public sealed record SimulationRequest(string Scenario, int Count, uint Seed);

public interface IConnectorProvider
{
    Task<IConnectorSession> OpenAsync(ConnectRequest request, CancellationToken cancellationToken);
}

public interface IConnectorSession : IAsyncDisposable
{
    int ProcessId { get; }
    string NodeVersion { get; }
    IAsyncEnumerable<ConnectorMessage> ReadAsync(CancellationToken cancellationToken);
    Task SimulateAsync(SimulationRequest request, CancellationToken cancellationToken);
}

public class ConnectorException(FaultCode code, TimeSpan? retryAfter = null) : Exception(code.ToString())
{
    public FaultCode Code { get; } = code;
    public TimeSpan? RetryAfter { get; } = retryAfter;
}
