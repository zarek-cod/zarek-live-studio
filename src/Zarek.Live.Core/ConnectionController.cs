namespace Zarek.Live.Core;

public record ConnectionSnapshot(LiveState State = LiveState.Disconnected, bool Active = false,
    Origin Origin = Origin.Simulated, int Retries = 0, FaultCode? LastError = null,
    DateTimeOffset? Started = null, DateTimeOffset? Finished = null, int? ProcessId = null,
    string? NodeVersion = null, ConnectionStage Stage = ConnectionStage.Idle,
    ConnectorDiagnostic? LastDiagnostic = null, string? ConnectorVersion = null, int Attempt = 0, int MaxAttempts = 0,
    Guid Session = default);

public sealed class ConnectionController(IConnectorProvider provider, TimeProvider? time = null)
{
    private readonly object gate = new();
    private readonly TimeProvider clock = time ?? TimeProvider.System;
    private CancellationTokenSource? stopping;
    private Task? job;
    private IConnectorSession? current;
    private ConnectionSnapshot snapshot = new();
    private Guid session;

    public EventBuffer Events { get; } = new();

    public ConnectionSnapshot Snapshot
    {
        get { lock (gate) return snapshot; }
    }

    public List<LiveEvent> TakeEvents(int max, out ConnectionSnapshot currentSnapshot)
    {
        lock (gate)
        {
            currentSnapshot = snapshot;
            return Events.Take(max);
        }
    }

    public bool Start(string username, Origin origin, ConnectionOptions options)
    {
        if (TikTokUsername.Normalize(username) is not { } normalized)
            throw new ArgumentException("Usuario de TikTok inválido.", nameof(username));
        lock (gate)
        {
            if (stopping is not null)
                return false;
            var source = new CancellationTokenSource();
            stopping = source;
            session = Guid.NewGuid();
            Events.Reset();
            var validated = options.Validated();
            snapshot = new(Active: true, Origin: origin, Stage: ConnectionStage.ValidateUser, Attempt: 1,
                MaxAttempts: validated.AutoReconnect ? validated.MaxRetries + 1 : 1, Session: session);
            Transition(LiveState.Connecting);
            var request = new ConnectRequest(session, origin, normalized);
            job = Task.Run(() => RunAsync(request, validated, source));
            return true;
        }
    }

    public async Task StopAsync()
    {
        Task? active;
        lock (gate)
        {
            active = job;
            stopping?.Cancel();
            if (stopping is null)
                Transition(LiveState.Disconnected);
        }
        if (active is not null)
            await active;
    }

    public Task SimulateAsync(SimulationRequest request, CancellationToken cancellationToken = default)
    {
        lock (gate)
        {
            if (snapshot.Origin != Origin.Simulated || snapshot.State != LiveState.Connected || current is null)
                throw new InvalidOperationException("Conecta primero el simulador.");
            return current.SimulateAsync(request, cancellationToken);
        }
    }

    private async Task RunAsync(ConnectRequest request, ConnectionOptions options, CancellationTokenSource source)
    {
        var token = source.Token;
        try
        {
            for (var retry = 0; ; retry++)
            {
                token.ThrowIfCancellationRequested();
                var started = clock.GetTimestamp();
                try
                {
                    await RunAttempt(request with { Attempt = retry }, token);
                    break;
                }
                catch (ConnectorException exception) when (!token.IsCancellationRequested)
                {
                    var code = exception.Code;
                    var retryable = code switch
                    {
                        FaultCode.Network or FaultCode.ProcessExited or FaultCode.Timeout or FaultCode.Unavailable =>
                            exception.Retryable != false,
                        FaultCode.Dns or FaultCode.WebSocket or FaultCode.Http => exception.Retryable == true,
                        _ => false
                    };
                    var retrying = retryable && options.AutoReconnect && retry < options.MaxRetries;
                    lock (gate)
                    {
                        RecordFault(code, exception.Diagnostic, clock.GetElapsedTime(started));
                        Transition(retrying ? LiveState.Reconnecting : code == FaultCode.Offline
                            ? LiveState.Offline : LiveState.Error);
                    }
                    if (!retrying)
                        break;
                    await Task.Delay(options.Delay(retry, Random.Shared.NextDouble(), exception.RetryAfter), clock, token);
                    lock (gate) snapshot = snapshot with { Retries = retry + 1, Attempt = retry + 2,
                        Stage = ConnectionStage.ValidateUser };
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            lock (gate)
            {
                if (!token.IsCancellationRequested)
                {
                    RecordFault(FaultCode.Internal);
                    Transition(LiveState.Error);
                }
            }
        }
        finally
        {
            lock (gate)
            {
                current = null;
                if (token.IsCancellationRequested)
                {
                    Transition(LiveState.Disconnected);
                    snapshot = snapshot with { Stage = ConnectionStage.Idle };
                }
                snapshot = snapshot with { Active = false, ProcessId = null, Finished = clock.GetUtcNow() };
                stopping = null;
                job = null;
                source.Dispose();
            }
        }
    }

    private async Task RunAttempt(ConnectRequest request, CancellationToken token)
    {
        await using var connector = await provider.OpenAsync(request, token);
        lock (gate)
        {
            current = connector;
            snapshot = snapshot with { ProcessId = connector.ProcessId, NodeVersion = connector.NodeVersion,
                ConnectorVersion = connector.ConnectorVersion };
        }

        try
        {
            using var handshake = CancellationTokenSource.CreateLinkedTokenSource(token);
            handshake.CancelAfter(TimeSpan.FromSeconds(40));
            await foreach (var message in connector.ReadAsync(handshake.Token))
            {
                if (message.Invalid)
                {
                    Events.Invalid();
                    continue;
                }
                if (message.Stage is { } stage)
                {
                    lock (gate) snapshot = snapshot with { Stage = stage };
                    continue;
                }
                if (message.Event is { } live)
                {
                    lock (gate)
                    {
                        if (snapshot.State == LiveState.Connected && live.Session == session && live.Origin == snapshot.Origin)
                            Events.Add(live);
                        else
                            Events.Invalid();
                    }
                    continue;
                }
                if (message.Status is not { } status)
                    continue;
                if (!status.Terminal && status.Fault is { } notice)
                {
                    lock (gate) RecordFault(notice, status.Diagnostic);
                    continue;
                }
                if (status.State == LiveState.Connected)
                {
                    lock (gate)
                    {
                        if (Transition(LiveState.Connected))
                            snapshot = snapshot with { Started = snapshot.Started ?? clock.GetUtcNow(),
                                Stage = request.Origin == Origin.Simulated ? ConnectionStage.Established : snapshot.Stage };
                    }
                    handshake.CancelAfter(Timeout.InfiniteTimeSpan);
                    continue;
                }
                if (status.State is LiveState.Ended or LiveState.Offline or LiveState.Disconnected)
                {
                    lock (gate)
                    {
                        if (status.Fault is { } code)
                            RecordFault(code, status.Diagnostic);
                        Transition(status.State);
                    }
                    return;
                }
                throw new ConnectorException(status.Fault ?? FaultCode.Protocol, status.RetryAfter,
                    status.Retryable, status.Diagnostic);
            }
            throw new ConnectorException(FaultCode.ProcessExited);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new ConnectorException(FaultCode.Timeout);
        }
        finally
        {
            lock (gate)
            {
                current = null;
                snapshot = snapshot with { ProcessId = null };
            }
        }
    }

    public static bool CanTransition(LiveState from, LiveState to) => (from, to) switch
    {
        (LiveState.Disconnected, LiveState.Connecting) => true,
        (LiveState.Connecting or LiveState.Reconnecting, LiveState.Connected or LiveState.Offline or
            LiveState.Ended or LiveState.Error or LiveState.Disconnected) => true,
        (LiveState.Connecting, LiveState.Reconnecting) => true,
        (LiveState.Connected, LiveState.Reconnecting or LiveState.Ended or LiveState.Error or LiveState.Offline or
            LiveState.Disconnected) => true,
        (LiveState.Offline or LiveState.Error or LiveState.Ended, LiveState.Disconnected) => true,
        _ => false
    };

    private bool Transition(LiveState to)
    {
        if (!CanTransition(snapshot.State, to))
            return false;
        snapshot = snapshot with { State = to };
        AddLocal(EventType.Connection, new StatePayload(to));
        return true;
    }

    private void RecordFault(FaultCode code, ConnectorDiagnostic? diagnostic = null, TimeSpan duration = default)
    {
        diagnostic ??= new ConnectorDiagnostic(Guid.NewGuid(), clock.GetUtcNow(), snapshot.ConnectorVersion ?? "",
            snapshot.NodeVersion ?? "", snapshot.Stage, code, nameof(ConnectorException), null, null, null,
            (int)Math.Clamp(duration.TotalMilliseconds, 0, int.MaxValue), snapshot.Attempt, null);
        snapshot = snapshot with { LastError = code, LastDiagnostic = diagnostic, Stage = diagnostic.Stage };
        AddLocal(EventType.Error, new ErrorPayload(code));
    }

    private void AddLocal(EventType type, EventPayload payload) =>
        Events.Add(new LiveEvent(Guid.NewGuid().ToString(), clock.GetUtcNow(), session, snapshot.Origin, type, null, payload), true);
}
