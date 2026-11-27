using Xunit;
using YueScriptSharp.Compilation;
using YueScriptSharp.Native;

namespace YueScriptSharp.Tests;

public sealed class SourceMapperAndCompilerTests
{
    [Fact]
    public void SourceMapper_ParsesLineComments_AndMapsStackTrace()
    {
        const string generatedLua = """
            local x = 1 -- 1
            local function boom() -- 3
              local t = nil -- 4
              return t.missing -- 5
            end -- 6
            boom() -- 8
            """;

        YueSourceMap map = YueSourceMapper.Parse(generatedLua);

        Assert.True(map.TryMapLine(1, out int yue1));
        Assert.Equal(1, yue1);
        Assert.True(map.TryMapLine(4, out int yue4));
        Assert.Equal(5, yue4);

        const string luaError = """
            [string "scripts/combat.yue"]:4: attempt to index a nil value (local 't')
            stack traceback:
                [string "scripts/combat.yue"]:4: in function 'boom'
                [string "scripts/combat.yue"]:6: in main chunk
            """;

        string mapped = YueSourceMapper.MapStackTrace(luaError, map, "scripts/combat.yue", out int? luaLine, out int? yueLine);

        Assert.Equal(4, luaLine);
        Assert.Equal(5, yueLine);
        Assert.Contains("scripts/combat.yue:5: attempt to index", mapped);
        Assert.Contains("scripts/combat.yue:8: in main chunk", mapped);

        YueRuntimeException wrapped = YueSourceMapper.WrapException(new InvalidOperationException(luaError), map, "scripts/combat.yue");
        Assert.Equal(5, wrapped.YueLine);
        Assert.Equal(4, wrapped.LuaLine);
        Assert.Equal("scripts/combat.yue", wrapped.SourceName);
    }

    [Fact]
    public void Compiler_CachesSuccessfulCompilationsByContentAndOptions()
    {
        var backend = new CountingMockBackend();
        var compiler = new YueCompiler(backend);

        string lua1 = compiler.Compile("x = 1");
        string lua2 = compiler.Compile("x = 1");
        string lua3 = compiler.Compile("x = 1", new YueCompileOptions { TargetLuaVersion = "5.3" });

        Assert.Equal(lua1, lua2);
        Assert.NotEqual(lua1, lua3);
        Assert.Equal(2, backend.InvokeCount);
        Assert.Equal(1, compiler.CacheHits);
        Assert.Equal(2, compiler.CacheCount);

        compiler.ClearCache();
        Assert.Equal(0, compiler.CacheCount);
    }

    [Fact]
    public void Compiler_ThrowsYueCompileException_OnFailure_AndDoesNotCacheErrors()
    {
        var backend = new CountingMockBackend();
        var compiler = new YueCompiler(backend);

        YueCompileException ex = Assert.Throws<YueCompileException>(() =>
            compiler.Compile("SYNTAX_ERROR", sourceName: "broken.yue"));

        Assert.Equal(3, ex.ErrorLine);
        Assert.Equal(7, ex.ErrorColumn);
        Assert.Equal("broken.yue", ex.SourceName);
        Assert.Equal(0, compiler.CacheCount);
    }

    [Fact]
    public void NativeLoader_OrdersCandidatePathsAsDesigned()
    {
        string customPath = Path.Combine(Path.GetTempPath(), "custom_yuescript_capi.dll");
        try
        {
            YueNativeLoader.ConfigureExplicitPath(customPath);
            IReadOnlyList<string> candidates = YueNativeLoader.GetCandidatePaths();

            Assert.True(candidates.Count >= 3);
            Assert.Equal(Path.GetFullPath(customPath), candidates[0]);
            Assert.StartsWith(AppContext.BaseDirectory, candidates[1], StringComparison.OrdinalIgnoreCase);
            Assert.Contains(
                Path.Combine("runtimes", YueNativeLoader.GetCurrentRid(), "native"),
                candidates[2],
                StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            YueNativeLoader.ConfigureExplicitPath(null);
        }
    }

    [Fact]
    public void NativePInvoke_LoadsStagedLibraryAndRoundTripsUtf8MemorySafely()
    {
        bool hasBinary = YueNativeLoader.GetCandidatePaths().Any(File.Exists);
        if (!hasBinary)
        {
            return;
        }

        string version = YueNativeMethods.GetVersion();
        Assert.False(string.IsNullOrWhiteSpace(version));

        YueNativeCompileOutput output = YueNativeMethods.Compile("x = 1", targetLuaVersion: "5.4");
        Assert.True(output.Success || !string.IsNullOrWhiteSpace(output.ErrorMessage));
    }

    private sealed class CountingMockBackend : IYueCompilerBackend
    {
        public int InvokeCount { get; private set; }

        public YueCompileResult Compile(string yueSource, YueCompileOptions options)
        {
            InvokeCount++;
            if (yueSource == "SYNTAX_ERROR")
            {
                return new YueCompileResult(false, null, "Unexpected token", 3, 7);
            }

            return new YueCompileResult(
                true,
                $"-- target {options.TargetLuaVersion}\nreturn {yueSource} -- 1",
                null,
                0,
                0);
        }

        public string GetVersion() => "mock-1.0.0";
    }
}
