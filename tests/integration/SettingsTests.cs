using Microsoft.VisualStudio.TestTools.UnitTesting;
using Zarek.Live.Core;
using Zarek.Live.Infrastructure;

namespace Zarek.Live.Tests;

[TestClass]
public sealed class SettingsTests
{
    [TestMethod]
    public async Task RoundTripAndResetPreferences()
    {
        var dir = Directory.CreateTempSubdirectory("zarek-settings-");
        try
        {
            var store = new SettingsStore(dir.FullName);
            var value = new Preferences(Username: "@Zarek", Mode: Origin.Real, Connection: new(false, 3),
                Search: "café", Category: EventType.Gift, AutoScroll: false, HistoryLimit: 500, Width: 932);
            await store.SaveAsync(value);
            Assert.AreEqual(value.Validated(), (await store.LoadAsync()).Value);
            Assert.HasCount(1, dir.GetFiles());
            await store.ResetAsync();
            Assert.AreEqual(new Preferences().Validated(), (await store.LoadAsync()).Value);
        }
        finally { dir.Delete(true); }
    }

    [TestMethod]
    public async Task QuarantineCorruptedFileAndUseDefaults()
    {
        var dir = Directory.CreateTempSubdirectory("zarek-settings-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "preferences.json"), "{");
            var (value, recovered) = await new SettingsStore(dir.FullName).LoadAsync();
            Assert.IsTrue(recovered);
            Assert.AreEqual(new Preferences().Validated(), value);
            Assert.IsTrue(File.Exists(Path.Combine(dir.FullName, "preferences.invalid.json")));
        }
        finally { dir.Delete(true); }
    }
}
