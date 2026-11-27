using BenchmarkDotNet.Attributes;
using YueScriptSharp.Attributes;
using YueScriptSharp.NLua;
using YueScriptSharp.Runtime;

namespace YueScriptSharp.Benchmarks;

[YueExport("BenchHero")]
public partial class BenchmarkHero
{
    public int MaxHP { get; set; } = 100;

    public int Add(int a, int b) => a + b;

    [YueHook("tick", Priority = 10, Filter = "player.*")]
    public void OnTick(int delta) => MaxHP += delta;
}

[MemoryDiagnoser]
public class RuntimeAndInteropBenchmarks
{
    private YueLuaEngine _engine = null!;
    private BenchmarkHero _hero = null!;
    private YueObject _scriptObj = null!;

    [GlobalSetup]
    public void Setup()
    {
        _engine = YueLuaEngine.CreateSandboxed();
        _hero = new BenchmarkHero();
        _engine.RegisterExport(_hero);

        object?[] objRes = _engine.DoYueString("""
            {
              value: 10
              add: (x) => @value + x
            }
            """);
        _scriptObj = (YueObject)objRes[0]!;
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _scriptObj.Dispose();
        _engine.Dispose();
    }

    [Benchmark(Description = "YueEventBus.Publish (priority + glob filter)")]
    public int EventBusPublish() => _engine.EventBus.Publish("tick", 1, filterTag: "player.main");

    [Benchmark(Description = "NLuaBinder source-gen property read + method call")]
    public object?[] HostExportReadAndCall() => _engine.DoLuaString("return BenchHero.max_hp + BenchHero.add(3, 4)");

    [Benchmark(Description = "YueObject.Invoke<int> on YueScript table")]
    public int YueObjectInvoke() => _scriptObj.Invoke<int>("add", 5);
}
