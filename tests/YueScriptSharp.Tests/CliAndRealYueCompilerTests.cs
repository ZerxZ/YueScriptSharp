using Xunit;
using YueScriptSharp.Cli;
using YueScriptSharp.Compilation;
using YueScriptSharp.NLua;
using YueScriptSharp.Runtime;

namespace YueScriptSharp.Tests;

public sealed class CliAndRealYueCompilerTests
{
    [Fact]
    public void RealNativeCompiler_CompilesAndExecutesYueScriptClassAndComprehensions()
    {
        var compiler = new YueCompiler();
        string version = compiler.GetVersion();
        Assert.False(string.IsNullOrWhiteSpace(version));
        Assert.DoesNotContain("stub", version, StringComparison.OrdinalIgnoreCase);

        using var engine = YueLuaEngine.CreateSandboxed(compiler);
        object?[] res = engine.DoYueString("""
            class Counter
              new: (@value = 0) =>
              add: (n) =>
                @value += n
                @value

            c = Counter 10
            nums = [i * 2 for i = 1, 4]
            sum = 0
            for n in *nums
              sum += n
            c\add sum
            """, chunkName: "counter.yue");

        // 10 + (2 + 4 + 6 + 8) = 30
        Assert.Equal(30L, res[0]);
    }

    [Fact]
    public void RealNativeCompiler_MapsRuntimeErrorToExactYueLine()
    {
        using var engine = YueLuaEngine.CreateSandboxed();

        YueRuntimeException ex = Assert.Throws<YueRuntimeException>(() =>
            engine.DoYueString("""
                x = 1
                y = nil
                -- comment line 3
                z = y.missing_field
                """, chunkName: "boom.yue"));

        Assert.Equal(4, ex.YueLine);
        Assert.Contains("boom.yue:4", ex.MappedStackTrace);
    }

    [Fact]
    public void RealNativeCompiler_ThrowsYueCompileException_OnInvalidSyntax()
    {
        var compiler = new YueCompiler();

        YueCompileException ex = Assert.Throws<YueCompileException>(() =>
            compiler.Compile("class 123InvalidName\n  x = ", sourceName: "bad.yue"));

        Assert.Equal("bad.yue", ex.SourceName);
        Assert.True(ex.ErrorLine > 0);
    }

    [Fact]
    public void Cli_CompileInlineAndFile_ProducesValidLua()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var cli = new YueCliApp(new StringReader(string.Empty), stdout, stderr);

        int code = cli.Run(["compile", "-e", "add = (a, b) -> a + b\nadd 20, 22"]);

        Assert.Equal(0, code);
        Assert.Empty(stderr.ToString());
        Assert.Contains("local add", stdout.ToString());
        Assert.Contains("return add(20, 22)", stdout.ToString());

        string tempDir = Path.Combine(Path.GetTempPath(), "yuesharp_cli_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string yueFile = Path.Combine(tempDir, "hello.yue");
            string luaFile = Path.Combine(tempDir, "hello.lua");
            File.WriteAllText(yueFile, "x = 7 * 6\nx");

            stdout.GetStringBuilder().Clear();
            int fileCode = cli.Run(["compile", yueFile, "-o", luaFile]);
            Assert.Equal(0, fileCode);
            Assert.True(File.Exists(luaFile));
            Assert.Contains("7 * 6", File.ReadAllText(luaFile));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Cli_RunInlineWithSandbox_ExecutesYueAndBlocksDangerousGlobals()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var cli = new YueCliApp(new StringReader(string.Empty), stdout, stderr);

        int code = cli.Run([
            "run", "--sandbox", "-e",
            "print 'hello yue'\n{ safe: os == nil and io == nil and debug == nil, val: 21 * 2 }"
        ]);

        Assert.Equal(0, code);
        Assert.Empty(stderr.ToString());
        string output = stdout.ToString();
        Assert.Contains("hello yue", output);
        Assert.Contains("safe = True", output);
        Assert.Contains("val = 42", output);
    }

    [Fact]
    public void Cli_ReplMode_SupportsMultiLineSandboxAndMetaCommands()
    {
        string replScript = """
            :version
            :lua
            double = (x) ->
              x * 2

            double 21
            os == nil and io == nil
            :quit
            """;

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var cli = new YueCliApp(new StringReader(replScript), stdout, stderr);

        int code = cli.Run(["repl", "--sandbox"]);

        Assert.Equal(0, code);
        Assert.Empty(stderr.ToString());
        string output = stdout.ToString();
        Assert.Contains("Mode: SANDBOX", output);
        Assert.Contains("Show generated Lua: ON", output);
        Assert.Contains("=> 42", output);
        Assert.Contains("=> true", output);
    }
}
