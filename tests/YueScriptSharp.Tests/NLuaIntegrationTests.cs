using Xunit;
using YueScriptSharp.Attributes;
using YueScriptSharp.Compilation;
using YueScriptSharp.NLua;
using YueScriptSharp.Runtime;

namespace YueScriptSharp.Tests;

/// <summary>
/// Real compile-time source-generated [YueExport] + [YueHook] host object used for NLua integration tests.
/// </summary>
[YueExport("SampleHero", Category = "Test")]
public partial class SampleHero
{
    public int MaxHP { get; set; } = 100;

    [YueMember(ReadOnly = true)]
    public string HeroId { get; set; } = "hero_01";

    [YueIgnore]
    public string InternalSecret { get; set; } = "do_not_expose";

    public int LastDamage { get; private set; }
    public string? LastElement { get; private set; }
    public List<string> HookLog { get; } = [];

    public int Heal(int amount)
    {
        MaxHP += amount;
        return MaxHP;
    }

    public int DealDamage(int amount)
    {
        LastDamage = amount;
        LastElement = "physical";
        return amount;
    }

    public int DealDamage(int amount, string element)
    {
        LastDamage = amount;
        LastElement = element;
        return amount * 2;
    }

    [YueHook("battle.turn", Priority = 50, Filter = "hero.*")]
    public void OnHeroTurn(string tag)
    {
        HookLog.Add($"hero:{tag}");
    }
}

public sealed class NLuaIntegrationTests
{
    [Fact]
    public void SourceGeneratedExport_WorksEndToEndWithNLuaBinderAndEventBus()
    {
        using var engine = new YueLuaEngine(new YueCompiler(new PassThroughLuaBackend()));
        var hero = new SampleHero();
        engine.RegisterExport(hero);

        object?[] res = engine.DoLuaString("""
            local initial = SampleHero.max_hp
            SampleHero.max_hp = 150
            local afterHeal = SampleHero:heal(25)
            local dmg1 = SampleHero.deal_damage(10)
            local dmg2 = SampleHero:deal_damage(10, "fire")
            local okReadOnly, errReadOnly = pcall(function()
                SampleHero.hero_id = "hacked"
            end)
            return initial, afterHeal, dmg1, dmg2, okReadOnly, errReadOnly, SampleHero.internal_secret
            """);

        Assert.Equal(100L, res[0]);
        Assert.Equal(175L, res[1]);
        Assert.Equal(175, hero.MaxHP);
        Assert.Equal(10L, res[2]);
        Assert.Equal(20L, res[3]);
        Assert.Equal("fire", hero.LastElement);
        Assert.Equal(false, res[4]);
        Assert.Contains("read-only", res[5]?.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Null(res[6]);

        engine.EventBus.Publish("battle.turn", "start", filterTag: "hero.main");
        Assert.Equal(["hero:start"], hero.HookLog);
    }

    [Fact]
    public void YueObject_SupportsIndexerGetSetInvokeAndDisposal()
    {
        using var engine = new YueLuaEngine(new YueCompiler(new PassThroughLuaBackend()));

        object?[] results = engine.DoLuaString("""
            local obj = {
                name = "Slime",
                hp = 50,
                stats = { atk = 12 },
                add_hp = function(self, delta)
                    self.hp = self.hp + delta
                    return self.hp
                end
            }
            return obj
            """);

        using var obj = Assert.IsType<YueObject>(results[0]);
        Assert.Equal("Slime", obj["name"]);
        Assert.Equal(50, obj.Get<int>("hp"));

        obj.SetMember("hp", 80);
        Assert.Equal(80, obj.Get<int>("hp"));

        int updated = obj.Invoke<int>("add_hp", 20);
        Assert.Equal(100, updated);

        using var stats = obj.Get<YueObject>("stats");
        Assert.NotNull(stats);
        Assert.Equal(12, stats!.Get<int>("atk"));

        obj.Dispose();
        Assert.True(obj.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() => obj["name"]);
    }

    [Fact]
    public void DoYueString_MapsRuntimeLuaErrorBackToYueLineNumber()
    {
        var backend = new StaticCompiledLuaBackend("""
            local a = 1 -- 1
            local b = nil -- 2
            return b.explode -- 7
            """);

        using var engine = new YueLuaEngine(new YueCompiler(backend));

        YueRuntimeException ex = Assert.Throws<YueRuntimeException>(() =>
            engine.DoYueString("a = 1\nb = nil\n\n\n\n\nb.explode", chunkName: "faulty.yue"));

        Assert.Equal(7, ex.YueLine);
        Assert.Equal(3, ex.LuaLine);
        Assert.Contains("faulty.yue:7", ex.MappedStackTrace);
    }

    [Fact]
    public void RequireLoader_LoadsAndCompilesYueModulesFromSearchPath()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "yuescriptsharp_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(
                Path.Combine(tempDir, "math_helper.yue"),
                "return { double = function(x) return x * 2 end } -- 1");

            using var engine = new YueLuaEngine(new YueCompiler(new PassThroughLuaBackend()));
            engine.AddSearchPath(tempDir);

            object?[] res = engine.DoLuaString("""
                local helper = require("math_helper")
                return helper.double(21)
                """);

            Assert.Equal(42L, res[0]);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void CreateSandboxed_RemovesDangerousGlobalsAndPreservesSafeLibraries()
    {
        using var engine = YueLuaEngine.CreateSandboxed(new YueCompiler(new PassThroughLuaBackend()));
        Assert.True(engine.IsSandboxed);

        object?[] res = engine.DoLuaString("""
            return os == nil,
                   io == nil,
                   debug == nil,
                   dofile == nil,
                   loadfile == nil,
                   package.loadlib == nil,
                   math.abs(-7),
                   string.upper("yue")
            """);

        Assert.Equal(true, res[0]);
        Assert.Equal(true, res[1]);
        Assert.Equal(true, res[2]);
        Assert.Equal(true, res[3]);
        Assert.Equal(true, res[4]);
        Assert.Equal(true, res[5]);
        Assert.Equal(7L, res[6]);
        Assert.Equal("YUE", res[7]);
    }

    private sealed class PassThroughLuaBackend : IYueCompilerBackend
    {
        public YueCompileResult Compile(string yueSource, YueCompileOptions options)
            => new(true, yueSource, null, 0, 0);

        public string GetVersion() => "passthrough-test";
    }

    private sealed class StaticCompiledLuaBackend(string fixedLua) : IYueCompilerBackend
    {
        public YueCompileResult Compile(string yueSource, YueCompileOptions options)
            => new(true, fixedLua, null, 0, 0);

        public string GetVersion() => "static-test";
    }
}
