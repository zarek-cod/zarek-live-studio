using Microsoft.VisualStudio.TestTools.UnitTesting;
using Zarek.Live.Core;

[assembly: Parallelize(Scope = ExecutionScope.ClassLevel)]

namespace Zarek.Live.Tests;

[TestClass]
public sealed class CoreTests
{
    [TestMethod]
    [DataRow("canal.zarek", "canal.zarek")]
    [DataRow(" @Canal_Zarek ", "canal_zarek")]
    [DataRow("https://www.tiktok.com/@Canal_Zarek/live?lang=es", "canal_zarek")]
    [DataRow("https://tiktok.com/@canal/", "canal")]
    [DataRow("https://m.tiktok.com/@canal#perfil", "canal")]
    public void NormalizeNames(string input, string expected) => Assert.AreEqual(expected, TikTokUsername.Normalize(input));

    [TestMethod]
    [DataRow("@@canal")]
    [DataRow("canal.")]
    [DataRow("no válido")]
    [DataRow("https://www.tiktok.com.ejemplo.org/@canal")]
    [DataRow("https://usuario@tiktok.com/@canal")]
    [DataRow("https://tiktok.com/x/../@canal")]
    [DataRow("https://vm.tiktok.com/token")]
    [DataRow("1234567890123456789012345")]
    public void RejectInvalidNames(string input) => Assert.IsNull(TikTokUsername.Normalize(input));

    [TestMethod]
    public void ValidateTransitions()
    {
        Assert.IsTrue(ConnectionController.CanTransition(LiveState.Connecting, LiveState.Connected));
        Assert.IsTrue(ConnectionController.CanTransition(LiveState.Connected, LiveState.Reconnecting));
        Assert.IsTrue(ConnectionController.CanTransition(LiveState.Connected, LiveState.Ended));
        Assert.IsTrue(ConnectionController.CanTransition(LiveState.Reconnecting, LiveState.Disconnected));
        Assert.IsFalse(ConnectionController.CanTransition(LiveState.Ended, LiveState.Connected));
        Assert.IsFalse(ConnectionController.CanTransition(LiveState.Connected, LiveState.Connecting));
        Assert.IsFalse(ConnectionController.CanTransition(LiveState.Disconnected, LiveState.Connected));
    }

    [TestMethod]
    public void BoundJitterAndHonorRetryAfter()
    {
        var options = new ConnectionOptions(InitialDelayMs: 2000, MaxDelayMs: 45000);
        Assert.AreEqual(1600d, options.Delay(0, 0, null).TotalMilliseconds, 0.01);
        Assert.AreEqual(4800d, options.Delay(1, 1, null).TotalMilliseconds, 0.01);
        Assert.AreEqual(45000d, options.Delay(8, 1, null).TotalMilliseconds, 0.01);
        Assert.AreEqual(60000d, options.Delay(0, 0.5, TimeSpan.FromMinutes(1)).TotalMilliseconds, 0.01);
    }

    [TestMethod]
    public void BoundedBufferKeepsRecentEventsAndCountsAll()
    {
        var buffer = new EventBuffer(2);
        foreach (var id in new[] { "1", "2", "3" })
            buffer.Add(Event(id, EventType.Comment, new CommentPayload("hola")));
        Assert.AreEqual(3, buffer.Snapshot.Comments);
        Assert.AreEqual(1, buffer.Snapshot.Overflow);
        CollectionAssert.AreEqual(new[] { "2", "3" }, buffer.Take(10).Select(e => e.Id).ToArray());
    }

    [TestMethod]
    public void DuplicateIdsAndStreakFinalsDoNotDoubleCount()
    {
        var buffer = new EventBuffer();
        buffer.Add(Event("1", EventType.Gift, new GiftPayload(2, false, StreakId: "s")));
        buffer.Add(Event("2", EventType.Gift, new GiftPayload(1, false, StreakId: "s")));
        buffer.Add(Event("3", EventType.Gift, new GiftPayload(3, true, StreakId: "s")));
        buffer.Add(Event("3", EventType.Gift, new GiftPayload(3, true, StreakId: "s")));
        buffer.Add(Event("4", EventType.Gift, new GiftPayload(3, true, StreakId: "s")));
        Assert.AreEqual(3, buffer.Snapshot.Gifts);
        Assert.AreEqual(3, buffer.Snapshot.Duplicate);
        Assert.HasCount(2, buffer.Take(20));
    }

    private static LiveEvent Event(string id, EventType type, EventPayload payload) =>
        new(id, DateTimeOffset.UtcNow, Guid.Empty, Origin.Simulated, type, null, payload);
}
