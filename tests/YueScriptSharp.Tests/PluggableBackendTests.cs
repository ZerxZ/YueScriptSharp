using Xunit;
using YueScriptSharp.Compilation;
using YueScriptSharp.NLua;
using YueScriptSharp.Runtime;

namespace YueScriptSharp.Tests;

public sealed class PluggableBackendTests
{
    [Fact]
    public void YueEngine_WithNLuaBackend_ProvidesCleanCSharpEmbeddingApi()
    {
        var printed = new List<string>();
        var hero = new SampleHero();

        using var engine = new YueEngine(NLuaBackend.CreateSandboxed())
            .SetPrintHandler(printed.Add)
            .RegisterExport(hero);

        engine["multiplier"] = 3;
        engine.ExecuteYue("print 'ready'\nSampleHero\\heal 10");
        int result = engine.EvaluateYue<int>("SampleHero.max_hp * multiplier");

        Assert.Equal(["ready"], printed);
        Assert.Equal(110, hero.MaxHP);
        Assert.Equal(330, result);
        Assert.Equal(3, engine.GetGlobal<int>("multiplier"));
    }

    [Fact]
    public void YueEngine_CanSwapInAnyThirdPartyIYueLuaBackend()
    {
        var customBackend = new FakeThirdPartyLuaBackend(targetVersion: "5.2");
        var hero = new SampleHero();

        using var engine = new YueEngine(customBackend)
            .RegisterExport(hero);

        Assert.Equal("5.2", engine.DefaultCompileOptions.TargetLuaVersion);
        Assert.Contains("SampleHero", customBackend.BoundTypes);

        int value = engine.EvaluateYue<int>("x = 21 * 2\nx", chunkName: "custom.yue");
        Assert.Equal(42, value);
        Assert.Contains("21 * 2", customBackend.LastExecutedLua);

        // Verify backend-specific runtime exceptions still map back to .yue line numbers
        customBackend.ThrowOnNextExecute = new FakeBackendLuaError("[string \"err.yue\"]:3: boom");
        YueRuntimeException mapped = Assert.Throws<YueRuntimeException>(() =>
            engine.ExecuteYue("a = 1\nb = 2\nc = 3", chunkName: "err.yue"));

        Assert.Equal("err.yue", mapped.SourceName);
        Assert.True(mapped.YueLine > 0);
    }

    private sealed class FakeBackendLuaError(string message) : Exception(message);

    private sealed class FakeThirdPartyLuaBackend(string targetVersion) : IYueLuaBackend, IYueBinder
    {
        private readonly Dictionary<string, object?> _globals = new(StringComparer.Ordinal);
        public List<string> BoundTypes { get; } = [];
        public string LastExecutedLua { get; private set; } = string.Empty;
        public Exception? ThrowOnNextExecute { get; set; }

        public string BackendName => "FakeThirdPartyLua";
        public string TargetLuaVersion { get; } = targetVersion;
        public bool IsSandboxed => true;
        public IYueBinder Binder => this;

        public object?[] ExecuteLua(string luaCode, string chunkName)
        {
            LastExecutedLua = luaCode;
            if (ThrowOnNextExecute is not null)
            {
                Exception ex = ThrowOnNextExecute;
                ThrowOnNextExecute = null;
                throw ex;
            }

            return [42];
        }

        public object? GetGlobal(string name) => _globals.TryGetValue(name, out object? v) ? v : null;
        public void SetGlobal(string name, object? value) => _globals[name] = value;
        public void RegisterModuleResolver(Func<string, (string? LuaCode, string ChunkOrError)> resolver) { }
        public void SetPrintHandler(Action<string>? printHandler) { }

        public YueRuntimeException? TryTranslateException(Exception exception, YueSourceMap sourceMap, string chunkName)
            => exception is FakeBackendLuaError ? YueSourceMapper.WrapException(exception, sourceMap, chunkName) : null;

        public void BeginType(string scriptName, string? category = null, bool isReadOnly = false) => BoundTypes.Add(scriptName);
        public void BindProperty(string typeScriptName, string memberScriptName, Func<object?> getter, Action<object?>? setter, bool isReadOnly) { }
        public void BindField(string typeScriptName, string memberScriptName, Func<object?> getter, Action<object?>? setter, bool isReadOnly) { }
        public void BindMethod(string typeScriptName, string memberScriptName, Delegate handler) { }
        public void EndType(string scriptName) { }
        public void Dispose() { }
    }
}
