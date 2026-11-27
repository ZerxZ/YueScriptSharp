using Xunit;
using YueScriptSharp.Cli;
using YueScriptSharp.Compilation;
using YueScriptSharp.NLua;
using YueScriptSharp.Runtime;

namespace YueScriptSharp.Tests;

public sealed class ChibiRubyInspiredFeaturesTests
{
    [Fact]
    public void YueValue_ProvidesZeroBoxingTaggedUnionAndConversions()
    {
        YueValue nilVal = default;
        Assert.True(nilVal.IsNil);
        Assert.False(nilVal.IsTruthy);

        YueValue intVal = 42;
        Assert.Equal(YueValueType.Integer, intVal.Type);
        Assert.Equal(42L, intVal.IntegerValue);
        Assert.Equal(42, intVal.Read<int>());
        Assert.Equal(42.0, intVal.Read<double>());

        YueValue numVal = 3.5;
        Assert.Equal(YueValueType.Number, numVal.Type);
        Assert.Equal(3.5, numVal.Read<double>());

        YueValue boolVal = false;
        Assert.False(boolVal.IsTruthy);
        Assert.False(boolVal.Read<bool>());

        YueValue strVal = "yue";
        Assert.Equal("yue", strVal.Read<string>());
    }

    [Fact]
    public void YueCompiledScript_ExecutesWithoutNativeCompilerAndPreservesLineMap()
    {
        // Compile once ahead of time using UTF-8 literal (ChibiRuby style)
        var compiler = new YueCompiler();
        YueCompiledScript script = compiler.CompileToScript("""
            f = (x) -> x * 3
            f 14
            """u8, chunkName: "precompiled.yue");

        // Execute pre-compiled unit on an engine whose compiler would fail if called!
        using var engine = YueEngine.Create(
            NLuaBackend.CreateSandboxed(),
            compiler: new YueCompiler(new FailingCompilerBackend()));

        YueValue val = engine.EvaluateValue(script);
        Assert.Equal(42, val.Read<int>());

        // Verify source-mapped runtime error works on pre-compiled script too
        YueCompiledScript faulty = compiler.CompileToScript("""
            a = 1
            b = nil
            c = b.explode
            """u8, chunkName: "faulty_precompiled.yue");

        YueRuntimeException ex = Assert.Throws<YueRuntimeException>(() => engine.Execute(faulty));
        Assert.Equal(3, ex.YueLine);
        Assert.Contains("faulty_precompiled.yue:3", ex.MappedStackTrace);
    }

    [Fact]
    public void YueEngineCreate_SupportsFluentOptInUseJsonAndUtf8Literals()
    {
        using var engine = YueEngine.Create(NLuaBackend.CreateSandboxed(), cfg => cfg.UseJson());

        YueValue json = engine.EvaluateValue("""
            payload = { name: "Xiaoyu", scores: { 10, 20, 30 }, active: true }
            Json.encode payload
            """u8);

        string text = json.Read<string>();
        Assert.Contains("\"name\":\"Xiaoyu\"", text);
        Assert.Contains("\"scores\":[10,20,30]", text);
        Assert.Contains("\"active\":true", text);

        YueValue valid = engine.EvaluateValue("Json.is_valid '{\"ok\":true}'"u8);
        YueValue invalid = engine.EvaluateValue("Json.is_valid '{bad}'"u8);
        Assert.True(valid.Read<bool>());
        Assert.False(invalid.Read<bool>());
    }

    [Fact]
    public void Cli_CompileFormatCSharp_EmitsEmbeddedYueCompiledScriptClass()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var cli = new YueCliApp(new StringReader(string.Empty), stdout, stderr);

        int code = cli.Run([
            "compile",
            "-e", "x = 6 * 7\nx",
            "--format", "csharp",
            "--csharp-namespace", "Demo.Scripts",
            "--csharp-class-name", "AnswerScript"
        ]);

        Assert.Equal(0, code);
        Assert.Empty(stderr.ToString());
        string generatedCs = stdout.ToString();
        Assert.Contains("namespace Demo.Scripts", generatedCs);
        Assert.Contains("public static class AnswerScript", generatedCs);
        Assert.Contains("public static global::System.ReadOnlySpan<byte> LuaUtf8 =>", generatedCs);
        Assert.Contains("public static global::YueScriptSharp.Compilation.YueCompiledScript Script", generatedCs);
    }

    private sealed class FailingCompilerBackend : IYueCompilerBackend
    {
        public YueCompileResult Compile(string yueSource, YueCompileOptions options)
            => throw new InvalidOperationException("Native compiler must not be invoked when executing pre-compiled YueCompiledScript.");

        public string GetVersion() => "disabled";
    }
}
