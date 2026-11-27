using Xunit;
using YueScriptSharp.Runtime;

namespace YueScriptSharp.Tests;

public sealed class EventBusTests
{
    [Fact]
    public void EventBus_InvokesHandlersInDescendingPriorityOrder_WithFifoTieBreaking()
    {
        var bus = new YueEventBus();
        var log = new List<string>();

        bus.RegisterHook("tick", () => log.Add("low"), priority: -10);
        bus.RegisterHook("tick", () => log.Add("high-1"), priority: 100);
        bus.RegisterHook("tick", () => log.Add("mid"), priority: 10);
        bus.RegisterHook("tick", () => log.Add("high-2"), priority: 100);

        int invoked = bus.Publish("tick");

        Assert.Equal(4, invoked);
        Assert.Equal(["high-1", "high-2", "mid", "low"], log);
    }

    [Fact]
    public void EventBus_AppliesExactAndWildcardFilters_AndSupportsUnsubscribe()
    {
        var bus = new YueEventBus();
        var log = new List<string>();

        bus.RegisterHook("damage", (int dmg) => log.Add($"all:{dmg}"), priority: 1);
        IDisposable playerSub = bus.RegisterHook("damage", (int dmg) => log.Add($"player:{dmg}"), priority: 20, filter: "player.*");
        bus.RegisterHook("damage", (int dmg) => log.Add($"boss:{dmg}"), priority: 10, filter: "boss.dragon");

        bus.Publish("damage", 42, filterTag: "player.warrior");
        Assert.Equal(["player:42", "all:42"], log);

        log.Clear();
        bus.Publish("damage", 99, filterTag: "boss.dragon");
        Assert.Equal(["boss:99", "all:99"], log);

        log.Clear();
        playerSub.Dispose();
        bus.Publish("damage", 15, filterTag: "player.mage");
        Assert.Equal(["all:15"], log);
    }
}
