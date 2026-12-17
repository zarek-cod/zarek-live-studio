using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Channels;
using Zarek.Live.Core;

namespace Zarek.Live.Infrastructure;

public sealed class NodeConnector(string script, DiagnosticLog? log = null) : IConnectorProvider
{
    public async Task<IConnectorSession> OpenAsync(ConnectRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(script) || FindNode() is not { } node)
            throw new ConnectorException(FaultCode.Dependency);

        var start = new ProcessStartInfo
        {
            FileName = node, WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(script))!,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true
        };
        start.ArgumentList.Add(Path.GetFullPath(script));
        // Do not let process-wide Node preloads silently change the connector.
        start.Environment.Remove("NODE_OPTIONS");
        var process = new Process { StartInfo = start };
        try
        {
            if (!process.Start())
                throw new InvalidOperationException();
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            process.Dispose();
            log?.Write("process_start_failed");
            throw new ConnectorException(FaultCode.ProcessExited);
        }

        var session = new NodeSession(process, log);
        try
        {
            await session.OpenAsync(request, cancellationToken);
            return session;
        }
        catch
        {
            await session.DisposeAsync();
            throw;
        }
    }

    public static string LocateScript()
    {
        var bundled = Path.Combine(AppContext.BaseDirectory, "connector", "dist", "index.js");
        if (Directory.Exists(Path.Combine(AppContext.BaseDirectory, "connector")))
            return bundled;
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var source = Path.Combine(directory.FullName, "services", "tiktok-connector", "dist", "index.js");
            if (File.Exists(source))
                return source;
        }
        return bundled;
    }

    private static string? FindNode()
    {
        foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var directory = entry.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(directory))
                continue;
            var executable = Path.Combine(directory, "node.exe");
            if (File.Exists(executable))
                return executable;
        }
        return null;
    }
}

internal sealed class NodeSession : IConnectorSession
{
    private sealed record Reply(string Id, bool Ok, string? Node, string? Code, string? ConnectorVersion);
    private sealed record Pending(string Id, TaskCompletionSource<Reply> Completion);
    private readonly Process process;
    private readonly DiagnosticLog? log;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim requests = new(1);
    private readonly Channel<ConnectorMessage> inbox = Channel.CreateBounded<ConnectorMessage>(
        new BoundedChannelOptions(256) { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait });
    private readonly Task output;
    private readonly Task errors;
    private volatile Pending? pending;
    private int closing;

    public NodeSession(Process process, DiagnosticLog? log)
    {
        this.process = process;
        this.log = log;
        ProcessId = process.Id;
        output = ReadOutput();
        errors = ReadErrors();
    }

    public int ProcessId { get; }
    public string NodeVersion { get; private set; } = "";
    public string? ConnectorVersion { get; private set; }

    public async Task OpenAsync(ConnectRequest request, CancellationToken token)
    {
        var reply = await Send("open", request, TimeSpan.FromSeconds(10), token);
        if (!reply.Ok)
            throw new ConnectorException(FaultCode.Protocol);
        if (reply.Node?.StartsWith("v26.", StringComparison.Ordinal) != true)
            throw new ConnectorException(FaultCode.Dependency);
        NodeVersion = reply.Node;
        ConnectorVersion = reply.ConnectorVersion;
    }

    public IAsyncEnumerable<ConnectorMessage> ReadAsync(CancellationToken token) => inbox.Reader.ReadAllAsync(token);

    public async Task SimulateAsync(SimulationRequest request, CancellationToken token)
    {
        if (Volatile.Read(ref closing) != 0)
            throw new InvalidOperationException("El conector se está cerrando.");
        var reply = await Send("simulate", request, TimeSpan.FromSeconds(3), token);
        if (!reply.Ok)
            throw new InvalidOperationException(reply.Code == "busy" ? "Espera a que termine el escenario actual."
                : "El conector rechazó el escenario.");
    }

    private async Task<Reply> Send(string op, object args, TimeSpan timeout, CancellationToken caller)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(caller, lifetime.Token);
        deadline.CancelAfter(timeout);
        var token = deadline.Token;
        try
        {
            await requests.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (Volatile.Read(ref closing) != 0 && op != "stop")
                    throw new ConnectorException(FaultCode.ProcessExited);
                if (process.HasExited || output.IsCompleted)
                    throw new ConnectorException(FaultCode.ProcessExited);
                var id = Guid.NewGuid().ToString("D");
                var completion = new TaskCompletionSource<Reply>(TaskCreationOptions.RunContinuationsAsynchronously);
                pending = new(id, completion);
                var packet = WireProtocol.Request(id, op, args);
                if (packet.Length >= WireProtocol.MaxLineBytes)
                    throw new ConnectorException(FaultCode.Protocol);
                Array.Resize(ref packet, packet.Length + 1);
                packet[^1] = (byte)'\n';
                await process.StandardInput.BaseStream.WriteAsync(packet, token).ConfigureAwait(false);
                await process.StandardInput.BaseStream.FlushAsync(token).ConfigureAwait(false);
                if (output.IsCompleted && !completion.Task.IsCompleted)
                    throw new ConnectorException(FaultCode.ProcessExited);
                return await completion.Task.WaitAsync(token).ConfigureAwait(false);
            }
            finally
            {
                pending = null;
                requests.Release();
            }
        }
        catch (IOException) { throw new ConnectorException(FaultCode.ProcessExited); }
        catch (OperationCanceledException) when (!caller.IsCancellationRequested)
        {
            throw new ConnectorException(lifetime.IsCancellationRequested ? FaultCode.ProcessExited : FaultCode.Timeout);
        }
    }

    private async Task ReadOutput()
    {
        try
        {
            await foreach (var line in BoundedLines.Read(process.StandardOutput.BaseStream, WireProtocol.MaxLineBytes, lifetime.Token))
            {
                var message = line is null ? new ConnectorMessage(Invalid: true) : WireProtocol.Decode(line, OnReply);
                if (message is not null)
                    await inbox.Writer.WriteAsync(message, lifetime.Token);
            }
        }
        catch (IOException) { log?.Write("stdout_closed"); }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally
        {
            inbox.Writer.TryComplete();
            pending?.Completion.TrySetException(new ConnectorException(FaultCode.ProcessExited));
        }
    }

    private void OnReply(string id, bool ok, string? node, string? code, string? connectorVersion)
    {
        var request = pending;
        if (request?.Id == id)
            request.Completion.TrySetResult(new(id, ok, node, code, connectorVersion));
    }

    private async Task ReadErrors()
    {
        try
        {
            await foreach (var line in BoundedLines.Read(process.StandardError.BaseStream, 2048, lifetime.Token))
            {
                if (log is not null && line is not null && WireProtocol.DecodeStderr(line) is { } diagnostic)
                    log.Write(diagnostic);
            }
        }
        catch (IOException) { }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref closing, 1) != 0)
            return;
        try
        {
            if (!process.HasExited)
            {
                try { await Send("stop", new { }, TimeSpan.FromMilliseconds(800), CancellationToken.None); }
                catch (ConnectorException) { }
                process.StandardInput.Close();
                using var grace = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try { await process.WaitForExitAsync(grace.Token).ConfigureAwait(false); }
                catch (OperationCanceledException)
                {
                    log?.Write("process_stop_timeout");
                    if (!process.HasExited)
                    {
                        try { process.Kill(entireProcessTree: true); }
                        catch (InvalidOperationException) when (process.HasExited) { }
                    }
                    await process.WaitForExitAsync().ConfigureAwait(false);
                }
            }
        }
        finally
        {
            try { await errors.WaitAsync(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false); }
            catch (TimeoutException) { }
            await lifetime.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll(output, errors).ConfigureAwait(false);
            process.Dispose();
            lifetime.Dispose();
        }
    }
}
