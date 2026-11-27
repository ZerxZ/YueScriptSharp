using System.Globalization;
using System.Text;
using YueScriptSharp.Compilation;
using YueScriptSharp.NLua;
using YueScriptSharp.Runtime;

namespace YueScriptSharp.Cli;

/// <summary>
/// Testable CLI driver for compiling YueScript, executing scripts, and running an interactive REPL
/// with optional capability sandboxing.
/// </summary>
public sealed class YueCliApp
{
    private readonly TextReader _input;
    private readonly TextWriter _output;
    private readonly TextWriter _error;
    private readonly YueCompiler _compiler;

    public YueCliApp(
        TextReader input,
        TextWriter output,
        TextWriter error,
        YueCompiler? compiler = null)
    {
        _input = input ?? throw new ArgumentNullException(nameof(input));
        _output = output ?? throw new ArgumentNullException(nameof(output));
        _error = error ?? throw new ArgumentNullException(nameof(error));
        _compiler = compiler ?? new YueCompiler();
    }

    public int Run(string[] args)
    {
        if (args.Length == 0)
        {
            return RunRepl([]);
        }

        string command = args[0];
        string[] rest = args.Length > 1 ? args[1..] : [];

        return command switch
        {
            "compile" or "c" => RunCompile(rest),
            "run" or "r" => RunExecute(rest),
            "repl" or "i" => RunRepl(rest),
            "version" or "--version" or "-v" => RunVersion(),
            "help" or "--help" or "-h" => RunHelp(),
            _ when command.EndsWith(".yue", StringComparison.OrdinalIgnoreCase) => RunExecute(args),
            _ => UnknownCommand(command)
        };
    }

    private int UnknownCommand(string command)
    {
        _error.WriteLine($"Unknown command '{command}'. Run 'yuesharp help' for usage.");
        return 1;
    }

    private int RunVersion()
    {
        _output.WriteLine($"YueScriptSharp CLI (.NET {Environment.Version})");
        _output.WriteLine($"YueScript Compiler: {_compiler.GetVersion()}");
        return 0;
    }

    private int RunHelp()
    {
        _output.WriteLine("""
            YueScriptSharp CLI (yuesharp) — Compile, Run & Interactive REPL for YueScript on .NET

            Usage:
              yuesharp                                  Start interactive REPL
              yuesharp compile <file|dir> [options]     Compile .yue file(s) to .lua
              yuesharp compile -e <code> [options]      Compile inline YueScript snippet to stdout
              yuesharp run <file.yue> [options]         Compile and execute a .yue script
              yuesharp run -e <code> [options]          Compile and execute inline YueScript code
              yuesharp repl [options]                   Start interactive YueScript REPL
              yuesharp version                          Show compiler and runtime version
              yuesharp help                             Show this help message

            Options:
              -o, --output <path>       Output file or directory (for compile; use '-' for stdout)
              -e, --eval <code>         Inline YueScript source snippet
              -I, --path <dir>          Add directory to .yue module require search path (repeatable)
              --format <lua|csharp>     Compile output format: 'lua' (default) or 'csharp' (AOT-embedded YueCompiledScript)
              --csharp-namespace <ns>   Namespace for '--format csharp' output
              --csharp-class-name <cls> Class name for '--format csharp' output
              --target <ver>            Target Lua version (5.1, 5.2, 5.3, 5.4, 5.5; default: 5.4)
              --sandbox                 Run in sandboxed Lua VM (disables os, io, debug, loadfile, dofile, loadlib)
              --show-lua                Print compiled Lua output before executing
              --no-line-numbers         Disable trailing `-- <line>` source map comments
              --no-implicit-return      Disable implicit return of root expression
              --lint-global             Enable YueScript global variable linting
            """);
        return 0;
    }

    private int RunCompile(string[] args)
    {
        string? inputPath = null;
        string? outputPath = null;
        string? inlineCode = null;
        string targetLua = "5.4";
        string format = "lua";
        string? csharpNamespace = null;
        string? csharpClassName = null;
        bool reserveLines = true;
        bool implicitReturn = true;
        bool lintGlobal = false;
        bool toStdout = false;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "-o" or "--output" when i + 1 < args.Length:
                    outputPath = args[++i];
                    if (outputPath == "-")
                    {
                        toStdout = true;
                    }
                    break;
                case "-e" or "--eval" when i + 1 < args.Length:
                    inlineCode = args[++i];
                    toStdout = true;
                    break;
                case "--format" when i + 1 < args.Length:
                    format = args[++i].ToLowerInvariant();
                    break;
                case "--csharp-namespace" when i + 1 < args.Length:
                    csharpNamespace = args[++i];
                    break;
                case "--csharp-class-name" when i + 1 < args.Length:
                    csharpClassName = args[++i];
                    break;
                case "--target" when i + 1 < args.Length:
                    targetLua = args[++i];
                    break;
                case "--stdout":
                    toStdout = true;
                    break;
                case "--no-line-numbers":
                    reserveLines = false;
                    break;
                case "--no-implicit-return":
                    implicitReturn = false;
                    break;
                case "--lint-global":
                    lintGlobal = true;
                    break;
                case "-h" or "--help":
                    return RunHelp();
                default:
                    if (args[i].StartsWith('-'))
                    {
                        _error.WriteLine($"Unknown option '{args[i]}'.");
                        return 1;
                    }

                    inputPath ??= args[i];
                    break;
            }
        }

        if (format is not ("lua" or "csharp"))
        {
            _error.WriteLine($"Unsupported format '{format}'. Supported formats: lua, csharp.");
            return 1;
        }

        var options = new YueCompileOptions
        {
            TargetLuaVersion = targetLua,
            ReserveLineNumber = reserveLines,
            ImplicitReturnRoot = implicitReturn,
            LintGlobal = lintGlobal
        };

        try
        {
            if (inlineCode is not null)
            {
                string lua = _compiler.Compile(inlineCode, options, "<eval>");
                string content = format == "csharp"
                    ? FormatEmbeddedCSharp(lua, "<eval>.yue", csharpNamespace, csharpClassName ?? "YueEmbeddedScript")
                    : lua;
                _output.Write(content);
                if (!content.EndsWith('\n'))
                {
                    _output.WriteLine();
                }

                return 0;
            }

            if (string.IsNullOrWhiteSpace(inputPath))
            {
                _error.WriteLine("Missing input file or directory. Use 'yuesharp compile <file|dir>' or '-e <code>'.");
                return 1;
            }

            if (File.Exists(inputPath))
            {
                string source = File.ReadAllText(inputPath, Encoding.UTF8);
                string lua = _compiler.Compile(source, options, inputPath);
                string defaultClassName = csharpClassName ?? ToCSharpIdentifier(Path.GetFileNameWithoutExtension(inputPath)) + "Script";
                string content = format == "csharp"
                    ? FormatEmbeddedCSharp(lua, Path.GetFileName(inputPath), csharpNamespace, defaultClassName)
                    : lua;

                if (toStdout)
                {
                    _output.Write(content);
                    if (!content.EndsWith('\n'))
                    {
                        _output.WriteLine();
                    }

                    return 0;
                }

                string ext = format == "csharp" ? ".cs" : ".lua";
                string destination = string.IsNullOrWhiteSpace(outputPath)
                    ? Path.ChangeExtension(inputPath, ext)
                    : Directory.Exists(outputPath)
                        ? Path.Combine(outputPath, Path.ChangeExtension(Path.GetFileName(inputPath), ext))
                        : outputPath;

                WriteUtf8File(destination, content);
                _output.WriteLine($"Compiled {inputPath} -> {destination}");
                return 0;
            }

            if (Directory.Exists(inputPath))
            {
                string rootDir = Path.GetFullPath(inputPath);
                string outRoot = string.IsNullOrWhiteSpace(outputPath)
                    ? rootDir
                    : Path.GetFullPath(outputPath);

                string[] yueFiles = Directory.GetFiles(rootDir, "*.yue", SearchOption.AllDirectories);
                if (yueFiles.Length == 0)
                {
                    _output.WriteLine($"No .yue files found in '{rootDir}'.");
                    return 0;
                }

                int compiledCount = 0;
                foreach (string file in yueFiles)
                {
                    string rel = Path.GetRelativePath(rootDir, file);
                    string targetFile = Path.Combine(outRoot, Path.ChangeExtension(rel, ".lua"));
                    string source = File.ReadAllText(file, Encoding.UTF8);
                    string lua = _compiler.Compile(source, options, file);
                    WriteUtf8File(targetFile, lua);
                    compiledCount++;
                }

                _output.WriteLine($"Compiled {compiledCount} file(s) from '{rootDir}' -> '{outRoot}'.");
                return 0;
            }

            _error.WriteLine($"Input path not found: '{inputPath}'.");
            return 1;
        }
        catch (YueCompileException ex)
        {
            _error.WriteLine(ex.Message);
            return 2;
        }
    }

    private int RunExecute(string[] args)
    {
        string? filePath = null;
        string? inlineCode = null;
        string targetLua = "5.4";
        bool sandbox = false;
        bool showLua = false;
        var searchPaths = new List<string>();

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "-e" or "--eval" when i + 1 < args.Length:
                    inlineCode = args[++i];
                    break;
                case "-I" or "--path" when i + 1 < args.Length:
                    searchPaths.Add(args[++i]);
                    break;
                case "--target" when i + 1 < args.Length:
                    targetLua = args[++i];
                    break;
                case "--sandbox":
                    sandbox = true;
                    break;
                case "--show-lua":
                    showLua = true;
                    break;
                case "-h" or "--help":
                    return RunHelp();
                default:
                    if (args[i].StartsWith('-'))
                    {
                        _error.WriteLine($"Unknown option '{args[i]}'.");
                        return 1;
                    }

                    filePath ??= args[i];
                    break;
            }
        }

        if (inlineCode is null && string.IsNullOrWhiteSpace(filePath))
        {
            _error.WriteLine("Missing script file or '-e <code>'.");
            return 1;
        }

        var options = new YueCompileOptions
        {
            TargetLuaVersion = targetLua,
            ReserveLineNumber = true,
            ImplicitReturnRoot = true
        };

        using YueEngine engine = CreateEngine(sandbox, options, searchPaths);

        try
        {
            string source;
            string chunkName;
            if (inlineCode is not null)
            {
                source = inlineCode;
                chunkName = "<eval>.yue";
            }
            else
            {
                if (!File.Exists(filePath!))
                {
                    _error.WriteLine($"Script file not found: '{filePath}'.");
                    return 1;
                }

                string full = Path.GetFullPath(filePath!);
                string? dir = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(dir))
                {
                    engine.AddSearchPath(dir);
                }

                source = File.ReadAllText(full, Encoding.UTF8);
                chunkName = full;
            }

            if (showLua)
            {
                string lua = _compiler.Compile(source, options, chunkName);
                _output.WriteLine("--- Generated Lua ---");
                _output.WriteLine(lua.TrimEnd());
                _output.WriteLine("---------------------");
            }

            object?[] results = engine.DoYueString(source, chunkName, options);
            PrintResults(results);
            return 0;
        }
        catch (YueCompileException ex)
        {
            _error.WriteLine(ex.Message);
            return 2;
        }
        catch (YueRuntimeException ex)
        {
            _error.WriteLine(ex.Message);
            return 3;
        }
        catch (Exception ex)
        {
            _error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
    }

    private int RunRepl(string[] args)
    {
        bool sandbox = false;
        bool showLua = false;
        string targetLua = "5.4";
        var searchPaths = new List<string>();

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--sandbox":
                    sandbox = true;
                    break;
                case "--show-lua":
                    showLua = true;
                    break;
                case "--target" when i + 1 < args.Length:
                    targetLua = args[++i];
                    break;
                case "-I" or "--path" when i + 1 < args.Length:
                    searchPaths.Add(args[++i]);
                    break;
                case "-h" or "--help":
                    return RunHelp();
            }
        }

        var options = new YueCompileOptions
        {
            TargetLuaVersion = targetLua,
            ReserveLineNumber = true,
            ImplicitReturnRoot = true
        };

        YueEngine engine = CreateEngine(sandbox, options, searchPaths);
        try
        {
            _output.WriteLine($"YueScriptSharp REPL (YueScript {_compiler.GetVersion()}, Lua {targetLua}, Mode: {(sandbox ? "SANDBOX" : "STANDARD")})");
            _output.WriteLine("Type ':help' for commands, ':quit' to exit. End a line with '\\' or indent for multi-line blocks.");

            var buffer = new StringBuilder();
            bool inMultiLine = false;

            while (true)
            {
                _output.Write(inMultiLine ? "..> " : "yue> ");
                _output.Flush();

                string? line = _input.ReadLine();
                if (line is null)
                {
                    if (buffer.Length > 0)
                    {
                        EvalReplBuffer(engine, buffer.ToString(), options, showLua);
                    }

                    break;
                }

                string trimmed = line.Trim();

                if (!inMultiLine && trimmed.StartsWith(':'))
                {
                    if (HandleReplCommand(trimmed, ref engine, ref sandbox, ref showLua, options, searchPaths))
                    {
                        break;
                    }

                    continue;
                }

                if (inMultiLine)
                {
                    if (string.IsNullOrWhiteSpace(line))
                    {
                        string code = buffer.ToString();
                        buffer.Clear();
                        inMultiLine = false;
                        EvalReplBuffer(engine, code, options, showLua);
                        continue;
                    }

                    buffer.AppendLine(line);
                    continue;
                }

                if (string.IsNullOrWhiteSpace(trimmed))
                {
                    continue;
                }

                if (ShouldContinueMultiLine(line))
                {
                    inMultiLine = true;
                    if (line.EndsWith('\\'))
                    {
                        buffer.AppendLine(line[..^1]);
                    }
                    else
                    {
                        buffer.AppendLine(line);
                    }

                    continue;
                }

                EvalReplBuffer(engine, line, options, showLua);
            }

            return 0;
        }
        finally
        {
            engine.Dispose();
        }
    }

    private bool HandleReplCommand(
        string cmd,
        ref YueEngine engine,
        ref bool sandbox,
        ref bool showLua,
        YueCompileOptions options,
        List<string> searchPaths)
    {
        switch (cmd)
        {
            case ":quit" or ":exit" or ":q":
                return true;
            case ":help" or ":h":
                _output.WriteLine("""
                    REPL Commands:
                      :help, :h       Show REPL help
                      :lua            Toggle displaying compiled Lua code
                      :sandbox        Toggle sandbox mode (recreates Lua VM)
                      :reset          Reset the current Lua VM state
                      :version        Show YueScript compiler and .NET runtime version
                      :quit, :q       Exit REPL
                    """);
                return false;
            case ":lua":
                showLua = !showLua;
                _output.WriteLine($"Show generated Lua: {(showLua ? "ON" : "OFF")}");
                return false;
            case ":sandbox":
                sandbox = !sandbox;
                engine.Dispose();
                engine = CreateEngine(sandbox, options, searchPaths);
                _output.WriteLine($"Switched mode to: {(sandbox ? "SANDBOX" : "STANDARD")} (VM reset)");
                return false;
            case ":reset":
                engine.Dispose();
                engine = CreateEngine(sandbox, options, searchPaths);
                _output.WriteLine("Lua VM state reset.");
                return false;
            case ":version":
                RunVersion();
                return false;
            default:
                _error.WriteLine($"Unknown REPL command '{cmd}'. Type ':help' for available commands.");
                return false;
        }
    }

    private void EvalReplBuffer(YueEngine engine, string code, YueCompileOptions options, bool showLua)
    {
        try
        {
            // Prepend `global *` in REPL mode so top-level bindings (e.g. `x = 1`, `f = (a) -> a * 2`)
            // persist across interactive turns in `_G`, while explicit `local` stays chunk-scoped.
            string replCode = "global *\n" + code;

            if (showLua)
            {
                string lua = _compiler.Compile(replCode, options, "<repl>.yue");
                _output.WriteLine($"-- lua:\n{lua.TrimEnd()}");
            }

            object?[] results = engine.DoYueString(replCode, "<repl>.yue", options);
            if (results.Length > 0)
            {
                _output.Write("=> ");
                PrintResults(results);
            }
        }
        catch (YueCompileException ex)
        {
            _error.WriteLine(ex.Message);
        }
        catch (YueRuntimeException ex)
        {
            _error.WriteLine(ex.Message);
        }
        catch (Exception ex)
        {
            _error.WriteLine($"Error: {ex.Message}");
        }
    }

    private YueEngine CreateEngine(bool sandbox, YueCompileOptions options, List<string> searchPaths)
    {
        IYueLuaBackend backend = sandbox ? NLuaBackend.CreateSandboxed() : new NLuaBackend();
        var engine = new YueEngine(backend, _compiler, options)
            .SetPrintHandler(text => _output.WriteLine(text));

        foreach (string path in searchPaths)
        {
            engine.AddSearchPath(path);
        }

        return engine;
    }

    private void PrintResults(object?[] results)
    {
        if (results.Length == 0)
        {
            return;
        }

        var parts = new string[results.Length];
        for (int i = 0; i < results.Length; i++)
        {
            parts[i] = FormatValue(results[i]);
        }

        _output.WriteLine(string.Join(", ", parts));
    }

    private static string FormatValue(object? value)
    {
        return value switch
        {
            null => "nil",
            bool b => b ? "true" : "false",
            YueObject obj => FormatYueObject(obj),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "nil"
        };
    }

    private static string FormatYueObject(YueObject obj)
    {
        try
        {
            var entries = new List<string>();
            foreach (string key in obj.GetKeys())
            {
                entries.Add($"{key} = {obj[key]}");
                if (entries.Count >= 8)
                {
                    entries.Add("...");
                    break;
                }
            }

            return "{ " + string.Join(", ", entries) + " }";
        }
        finally
        {
            obj.Dispose();
        }
    }

    private static bool ShouldContinueMultiLine(string line)
    {
        string trimmed = line.TrimEnd();
        return trimmed.EndsWith('\\') ||
               trimmed.EndsWith("->", StringComparison.Ordinal) ||
               trimmed.EndsWith("=>", StringComparison.Ordinal) ||
               trimmed.EndsWith("do", StringComparison.Ordinal) ||
               trimmed.EndsWith("then", StringComparison.Ordinal) ||
               trimmed.StartsWith("class ", StringComparison.Ordinal) ||
               trimmed.StartsWith("switch ", StringComparison.Ordinal) ||
               trimmed.StartsWith("with ", StringComparison.Ordinal);
    }

    private static string FormatEmbeddedCSharp(
        string luaCode,
        string chunkName,
        string? ns,
        string className)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(luaCode);
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("#nullable enable");
        sb.AppendLine();

        string indent = string.Empty;
        if (!string.IsNullOrWhiteSpace(ns))
        {
            sb.Append("namespace ").AppendLine(ns);
            sb.AppendLine("{");
            indent = "    ";
        }

        sb.Append(indent).Append("public static class ").AppendLine(className);
        sb.Append(indent).AppendLine("{");
        sb.Append(indent).Append("    public static global::System.ReadOnlySpan<byte> LuaUtf8 => [");

        for (int i = 0; i < bytes.Length; i++)
        {
            if (i % 16 == 0)
            {
                sb.AppendLine();
                sb.Append(indent).Append("        ");
            }

            sb.Append($"0x{bytes[i]:X2}, ");
        }

        sb.AppendLine();
        sb.Append(indent).AppendLine("    ];");
        sb.AppendLine();
        sb.Append(indent)
          .Append("    public static global::YueScriptSharp.Compilation.YueCompiledScript Script { get; } = ")
          .Append("global::YueScriptSharp.Compilation.YueCompiledScript.FromLuaUtf8(LuaUtf8, \"")
          .Append(chunkName.Replace("\\", "\\\\").Replace("\"", "\\\""))
          .AppendLine("\");");
        sb.Append(indent).AppendLine("}");

        if (!string.IsNullOrWhiteSpace(ns))
        {
            sb.AppendLine("}");
        }

        return sb.ToString();
    }

    private static string ToCSharpIdentifier(string name)
    {
        var sb = new StringBuilder(name.Length);
        bool upperNext = true;
        foreach (char c in name)
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(upperNext ? char.ToUpperInvariant(c) : c);
                upperNext = false;
            }
            else
            {
                upperNext = true;
            }
        }

        if (sb.Length == 0 || char.IsDigit(sb[0]))
        {
            sb.Insert(0, '_');
        }

        return sb.ToString();
    }

    private static void WriteUtf8File(string destination, string content)
    {
        string? dir = Path.GetDirectoryName(destination);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(destination, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }
}
