using BenchmarkDotNet.Attributes;
using YueScriptSharp.Compilation;
using YueScriptSharp.Generators;

namespace YueScriptSharp.Benchmarks;

[MemoryDiagnoser]
public class CompilerAndMapperBenchmarks
{
    private const string SampleYue = """
        class Hero
          new: (@name, @hp = 100) =>
          heal: (amount) =>
            @hp += amount
            @hp

        hero = Hero "Xiaoyu", 80
        nums = [i * 2 for i = 1, 10 when i % 2 == 0]
        hero\heal #nums
        """;

    private const string SampleLuaError = """
        [string "scripts/hero.yue"]:14: attempt to index a nil value (local 'hero')
        stack traceback:
            [string "scripts/hero.yue"]:14: in function 'heal'
            [string "scripts/hero.yue"]:22: in main chunk
        """;

    private YueCompiler _uncachedCompiler = null!;
    private YueCompiler _cachedCompiler = null!;
    private string _compiledLua = null!;
    private YueSourceMap _sourceMap = null!;

    [GlobalSetup]
    public void Setup()
    {
        _uncachedCompiler = new YueCompiler(maxCacheEntries: 0);
        _cachedCompiler = new YueCompiler(maxCacheEntries: 512);
        _compiledLua = _cachedCompiler.Compile(SampleYue);
        _sourceMap = YueSourceMapper.Parse(_compiledLua);
    }

    [Benchmark(Description = "YueCompiler.Compile (cold / native C++20)")]
    public string CompileCold() => _uncachedCompiler.Compile(SampleYue);

    [Benchmark(Description = "YueCompiler.Compile (SHA-256 cache hit)")]
    public string CompileCached() => _cachedCompiler.Compile(SampleYue);

    [Benchmark(Description = "YueSourceMapper.Parse")]
    public YueSourceMap ParseSourceMap() => YueSourceMapper.Parse(_compiledLua);

    [Benchmark(Description = "YueSourceMapper.MapStackTrace")]
    public string MapStackTrace() => YueSourceMapper.MapStackTrace(SampleLuaError, _sourceMap, "scripts/hero.yue", out _, out _);

    [Benchmark(Description = "NamingConverter.ToSnakeCase (acronym)")]
    public string ToSnakeCase() => NamingConverter.ToSnakeCase("GetHTTPResponseMaxHP");
}
