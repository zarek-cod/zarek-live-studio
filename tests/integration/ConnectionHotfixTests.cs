using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Zarek.Live.Core;
using Zarek.Live.Infrastructure;

namespace Zarek.Live.Tests;

[TestClass]
public sealed class ConnectionHotfixTests
{
    private const string UnsafeMarker = "fixture-private-data";

    [TestMethod]
    public async Task RetryableStatusUsesProviderDelayAndStartsAnotherAttempt()
    {
        var clock = new RetryClock();
        await WithNodeFixture("retry", clock, async (controller, logPath, token) =>
        {
            var (delay, timer) = await clock.Scheduled.Task.WaitAsync(token);
            var waiting = controller.Snapshot;
            Assert.AreEqual(TimeSpan.FromSeconds(3), delay);
            Assert.AreEqual(LiveState.Reconnecting, waiting.State);
            Assert.AreEqual(FaultCode.Unavailable, waiting.LastError);
            Assert.AreEqual(ConnectionStage.ResolveRoom, waiting.Stage);
            Assert.AreEqual(1, waiting.Attempt);
            Assert.AreEqual(0, waiting.Retries);
            Assert.AreEqual(503, waiting.LastDiagnostic?.HttpStatus);
            Assert.AreEqual(3, waiting.LastDiagnostic?.RetryAfterSeconds);

            Assert.IsTrue(timer.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan));
            await UntilInactive(controller, token);
            var finished = controller.Snapshot;
            Assert.AreEqual(LiveState.Error, finished.State);
            Assert.AreEqual(FaultCode.Access, finished.LastError);
            Assert.AreEqual(2, finished.Attempt);
            Assert.AreEqual(1, finished.Retries);
            Assert.AreEqual(403, finished.LastDiagnostic?.HttpStatus);
            Assert.AreEqual("0.2.1-preview", finished.ConnectorVersion);
            Assert.HasCount(2, await File.ReadAllLinesAsync(logPath, token));
        });
    }

    [TestMethod]
    [DataRow("access", FaultCode.Access)]
    [DataRow("rateLimit", FaultCode.RateLimit)]
    [DataRow("webSocket", FaultCode.WebSocket)]
    public async Task TerminalStatusDoesNotScheduleRetry(string scenario, FaultCode expected)
    {
        var clock = new RetryClock();
        await WithNodeFixture(scenario, clock, async (controller, logPath, token) =>
        {
            await UntilInactive(controller, token);
            var finished = controller.Snapshot;
            Assert.AreEqual(LiveState.Error, finished.State);
            Assert.AreEqual(expected, finished.LastError);
            Assert.AreEqual(1, finished.Attempt);
            Assert.AreEqual(0, finished.Retries);
            Assert.IsFalse(clock.Scheduled.Task.IsCompleted);
            Assert.HasCount(1, await File.ReadAllLinesAsync(logPath, token));
        });
    }

    [TestMethod]
    public async Task NodeStderrPersistsOnlyAllowlistedDiagnostic()
    {
        await WithNodeFixture("redaction", new RetryClock(), async (controller, logPath, token) =>
        {
            await UntilInactive(controller, token);
            var lines = await File.ReadAllLinesAsync(logPath, token);
            Assert.HasCount(1, lines);
            Assert.IsFalse(lines[0].Contains(UnsafeMarker, StringComparison.Ordinal));
            using var record = JsonDocument.Parse(lines[0]);
            var diagnostic = record.RootElement;
            Assert.AreEqual(controller.Snapshot.LastDiagnostic?.Id, diagnostic.GetProperty("id").GetGuid());
            Assert.AreEqual("resolveRoom", diagnostic.GetProperty("stage").GetString());
            Assert.AreEqual("access", diagnostic.GetProperty("fault").GetString());
            Assert.AreEqual("httpDenied", diagnostic.GetProperty("cause").GetString());
            Assert.AreEqual(403, diagnostic.GetProperty("httpStatus").GetInt32());
            Assert.AreEqual(1, controller.Events.Snapshot.Invalid);
        });
    }

    private static async Task WithNodeFixture(string scenario, RetryClock clock,
        Func<ConnectionController, string, CancellationToken, Task> test)
    {
        var directory = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, $"hotfix-{Guid.NewGuid():N}"));
        var script = Path.Combine(directory.FullName, "fixture.mjs");
        var logPath = Path.Combine(directory.FullName, "connector.log");
        var controller = new ConnectionController(new NodeConnector(script, new DiagnosticLog(directory.FullName)), clock);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        try
        {
            await File.WriteAllTextAsync(script, NodeFixture.Replace("FIXTURE_SCENARIO", scenario, StringComparison.Ordinal)
                .Replace("FIXTURE_MARKER", UnsafeMarker, StringComparison.Ordinal), deadline.Token);
            Assert.IsTrue(controller.Start("zarek", Origin.Real, new(MaxRetries: 2, InitialDelayMs: 1000, MaxDelayMs: 1000)));
            await test(controller, logPath, deadline.Token);
        }
        finally
        {
            await controller.StopAsync();
            File.Delete(logPath);
            File.Delete(script);
            directory.Delete();
        }
    }

    private static async Task UntilInactive(ConnectionController controller, CancellationToken token)
    {
        while (controller.Snapshot.Active)
            await Task.Delay(15, token);
    }

    private sealed class RetryClock : TimeProvider
    {
        public TaskCompletionSource<(TimeSpan Delay, ITimer Timer)> Scheduled { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, Timeout.InfiniteTimeSpan, period);
            Scheduled.TrySetResult((dueTime, timer));
            return timer;
        }
    }

    private const string NodeFixture = """
        import { randomUUID } from "node:crypto";
        import { createInterface } from "node:readline";

        const scenario = "FIXTURE_SCENARIO";
        const unsafeMarker = "FIXTURE_MARKER";
        const connectorVersion = "0.2.1-preview";
        const lines = createInterface({ input: process.stdin });
        const send = (fields) => process.stdout.write(JSON.stringify({ v: 1, ...fields }) + "\n");
        const report = (diagnostic) => process.stderr.write(JSON.stringify({ v: 1, kind: "diagnostic", diagnostic }) + "\n");

        lines.on("line", (line) => {
            const { id, op, args } = JSON.parse(line);
            if (op === "stop") {
                send({ kind: "response", id, ok: true });
                lines.close();
                return;
            }
            if (op !== "open") throw new Error("Unexpected fixture request");
            send({ kind: "response", id, ok: true, node: process.version, connectorVersion });
            const attempt = args.attempt + 1;
            const next = scenario === "retry" && attempt === 1;
            const failures = {
                unavailable: { httpStatus: 503, cause: "httpUnavailable", retryAfterSeconds: 3 },
                access: { httpStatus: 403, cause: "httpDenied" },
                rateLimit: { httpStatus: 429, cause: "rateLimited", retryAfterSeconds: 9 },
                webSocket: { webSocketCode: 1006, cause: "socketUnconfirmed" }
            };
            const fault = next ? "unavailable" : scenario in failures ? scenario : "access";
            const socket = fault === "webSocket";
            const stage = socket ? "webSocket" : "resolveRoom";
            const diagnostic = {
                id: randomUUID(), at: new Date().toISOString(), connectorVersion, nodeVersion: process.version,
                stage, fault, exceptionType: socket ? "SocketOpenFailed" : "TikTokRequestError", elapsedMs: 12, attempt,
                ...failures[fault]
            };
            const status = {
                kind: "status", state: "error", code: fault, retryable: next || fault === "rateLimit",
                retryAfterSeconds: diagnostic.retryAfterSeconds, diagnostic
            };

            send({ kind: "progress", stage });
            if (scenario === "redaction") {
                process.stderr.write(`Cookie: ${unsafeMarker}\n`);
                process.stderr.write(`${unsafeMarker.repeat(200)}\n`);
                report({ ...diagnostic, message: `https://example.invalid/?token=${unsafeMarker}` });
                report({ ...diagnostic, cause: unsafeMarker });
                report({ ...diagnostic, exceptionType: unsafeMarker });
                report({ ...diagnostic, connectorVersion: unsafeMarker });
                send({ ...status, diagnostic: { ...diagnostic, cause: unsafeMarker } });
            }
            report(diagnostic);
            send(status);
        });
        """;
}
