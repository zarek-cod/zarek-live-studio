using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Zarek.Live.Core;
using Zarek.Live.Infrastructure;

namespace Zarek.Live.Tests;

[TestClass]
public sealed class ConnectorTests
{
    private static ConnectionController Actual() => new(new NodeConnector(NodeConnector.LocateScript()));
    private static ConnectionOptions NoRetry => new(false);
    private static SimulationRequest Scene(string name, int count = 10) => new(name, count, 42);

    [TestMethod]
    public async Task ConnectRejectDuplicatesAndDisconnectReapsProcess()
    {
        var ctrl = Actual();
        Assert.IsTrue(ctrl.Start("zarek", Origin.Simulated, NoRetry));
        Assert.IsFalse(ctrl.Start("zarek", Origin.Simulated, NoRetry));
        await Until(() => ctrl.Snapshot.State == LiveState.Connected);
        int pid = ctrl.Snapshot.ProcessId!.Value;
        using var child = Process.GetProcessById(pid);
        await ctrl.StopAsync();
        Assert.IsTrue(child.HasExited);
        Assert.AreEqual(LiveState.Disconnected, ctrl.Snapshot.State);
        Assert.IsFalse(ctrl.Snapshot.Active);
    }

    [TestMethod]
    public async Task CancelInProgress()
    {
        var provider = new HangingProvider();
        var ctrl = new ConnectionController(provider);
        ctrl.Start("zarek", Origin.Real, NoRetry);
        await provider.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await ctrl.StopAsync();
        Assert.IsTrue(provider.Cancelled);
        Assert.AreEqual(LiveState.Disconnected, ctrl.Snapshot.State);
    }

    [TestMethod]
    public async Task CancellationDuringBackoffPreventsRestart()
    {
        var provider = new FaultProvider(FaultCode.Network);
        var ctrl = new ConnectionController(provider);
        ctrl.Start("zarek", Origin.Real, new(InitialDelayMs: 5000));
        await Until(() => ctrl.Snapshot.State == LiveState.Reconnecting);
        await ctrl.StopAsync();
        Assert.AreEqual(1, provider.Opens);
        Assert.AreEqual(LiveState.Disconnected, ctrl.Snapshot.State);
    }

    [TestMethod]
    public async Task RetriesAreLimited()
    {
        var provider = new FaultProvider(FaultCode.Network);
        var ctrl = new ConnectionController(provider);
        ctrl.Start("zarek", Origin.Real, new(MaxRetries: 2, InitialDelayMs: 1000, MaxDelayMs: 1000));
        try
        {
            await Until(() => !ctrl.Snapshot.Active);
            Assert.AreEqual(3, provider.Opens);
            Assert.AreEqual(2, ctrl.Snapshot.Retries);
            Assert.AreEqual(LiveState.Error, ctrl.Snapshot.State);
        }
        finally { await ctrl.StopAsync(); }
    }

    [TestMethod]
    [DataRow(FaultCode.Access, LiveState.Error)]
    [DataRow(FaultCode.InvalidAccount, LiveState.Error)]
    [DataRow(FaultCode.Provider, LiveState.Error)]
    [DataRow(FaultCode.RateLimit, LiveState.Error)]
    [DataRow(FaultCode.Offline, LiveState.Offline)]
    public async Task TerminalFailuresDoNotRetry(FaultCode fault, LiveState expected)
    {
        var provider = new FaultProvider(fault);
        var ctrl = new ConnectionController(provider);
        ctrl.Start("zarek", Origin.Real, new());
        await Until(() => !ctrl.Snapshot.Active);
        Assert.AreEqual(1, provider.Opens);
        Assert.AreEqual(expected, ctrl.Snapshot.State);
        Assert.AreEqual(fault, ctrl.Snapshot.LastError);
    }

    [TestMethod]
    public async Task UnexpectedProcessExitAndRecovery()
    {
        var ctrl = Actual();
        ctrl.Start("zarek", Origin.Simulated, new(InitialDelayMs: 1000));
        try
        {
            await Until(() => ctrl.Snapshot.State == LiveState.Connected);
            using var child = Process.GetProcessById(ctrl.Snapshot.ProcessId!.Value);
            await ctrl.SimulateAsync(Scene("crash"));
            await Until(() => ctrl.Snapshot.State == LiveState.Connected && ctrl.Snapshot.ProcessId != child.Id);
            Assert.IsTrue(child.HasExited);
            Assert.AreEqual(1, ctrl.Snapshot.Retries);
            Assert.AreEqual(FaultCode.ProcessExited, ctrl.Snapshot.LastError);
            await ctrl.SimulateAsync(Scene("comment"));
            await Until(() => ctrl.Events.Snapshot.Comments == 1);
        }
        finally { await ctrl.StopAsync(); }
    }

    [TestMethod]
    public async Task UnicodeAndOversizedInvalidFrames()
    {
        await WithSimulator(async ctrl =>
        {
            await ctrl.SimulateAsync(Scene("unicode"));
            await Until(() => ctrl.Events.Snapshot.Comments == 1);
            var text = ctrl.Events.Take(20).Select(e => e.Payload).OfType<CommentPayload>().Single().Text;
            StringAssert.Contains(text, "Ñandú");
            StringAssert.Contains(text, "☕");
            await ctrl.SimulateAsync(Scene("invalid"));
            await Until(() => ctrl.Events.Snapshot.Invalid == 3);
            await ctrl.SimulateAsync(Scene("long"));
            await Until(() => ctrl.Events.Snapshot.Comments == 2);
            var payload = ctrl.Events.Take(20).Select(e => e.Payload).OfType<CommentPayload>().Single();
            Assert.IsTrue(payload.Truncated);
            Assert.HasCount(2048, payload.Text);
        });
    }

    [TestMethod]
    public async Task ReceiveDuplicateAndAccumulatedStreak()
    {
        await WithSimulator(async ctrl =>
        {
            await ctrl.SimulateAsync(Scene("duplicates"));
            await Until(() => ctrl.Events.Snapshot.Received == 3);
            await ctrl.SimulateAsync(Scene("streak"));
            await Until(() => ctrl.Events.Snapshot.Received == 8);
            var stats = ctrl.Events.Snapshot;
            Assert.AreEqual(4, stats.Duplicate);
            Assert.AreEqual(3, stats.Gifts);
            Assert.AreEqual(1, stats.Comments);
        });
    }

    [TestMethod]
    public async Task ProcessTenThousandEventsWithBoundedQueue()
    {
        await WithSimulator(async ctrl =>
        {
            ctrl.Events.Take(2048);
            await ctrl.SimulateAsync(Scene("normal", 10000));
            await Until(() => ctrl.Events.Snapshot.Received == 10000);
            var stats = ctrl.Events.Snapshot;
            Assert.AreEqual(10000, stats.Processed);
            Assert.AreEqual(7952, stats.Overflow);
            Assert.AreEqual(0, stats.Invalid);
            Assert.HasCount(2048, ctrl.Events.Take(10001));
        });
    }

    [TestMethod]
    [DataRow("end", LiveState.Ended)]
    [DataRow("disconnect", LiveState.Disconnected)]
    public async Task TerminalSimulationState(string scenario, LiveState expected)
    {
        await WithSimulator(async ctrl =>
        {
            await ctrl.SimulateAsync(Scene(scenario));
            await Until(() => !ctrl.Snapshot.Active);
            Assert.AreEqual(expected, ctrl.Snapshot.State);
        });
    }

    private static async Task WithSimulator(Func<ConnectionController, Task> test)
    {
        var ctrl = Actual();
        ctrl.Start("zarek", Origin.Simulated, NoRetry);
        try
        {
            await Until(() => ctrl.Snapshot.State == LiveState.Connected);
            await test(ctrl);
        }
        finally { await ctrl.StopAsync(); }
    }

    private static async Task Until(Func<bool> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!predicate())
            await Task.Delay(15, timeout.Token);
    }

    private sealed class FaultProvider(FaultCode code) : IConnectorProvider
    {
        public int Opens;
        public Task<IConnectorSession> OpenAsync(ConnectRequest request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Opens);
            throw new ConnectorException(code);
        }
    }

    private sealed class HangingProvider : IConnectorProvider
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Cancelled { get; private set; }
        public async Task<IConnectorSession> OpenAsync(ConnectRequest request, CancellationToken cancellationToken)
        {
            Entered.SetResult();
            try { await Task.Delay(Timeout.Infinite, cancellationToken); }
            finally { Cancelled = cancellationToken.IsCancellationRequested; }
            throw new InvalidOperationException();
        }
    }
}
