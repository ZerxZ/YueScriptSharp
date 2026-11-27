using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;
using YueScriptSharp.Attributes;
using YueScriptSharp.Generators;
using YueScriptSharp.Runtime;

namespace YueScriptSharp.Tests;

public sealed class SourceGeneratorTests
{
    [Fact]
    public void Generator_ReportsYUE001_WhenExportedClassIsNotPartial()
    {
        const string source = """
            using YueScriptSharp.Attributes;

            namespace Demo;

            [YueExport]
            public class NonPartialHero
            {
                public int MaxHP { get; set; }
            }
            """;

        GeneratorRunResult result = RunGenerator(source);

        Diagnostic diag = Assert.Single(result.Diagnostics, d => d.Id == "YUE001");
        Assert.Equal(DiagnosticSeverity.Error, diag.Severity);
        Assert.Contains("NonPartialHero", diag.GetMessage());
        Assert.Empty(result.GeneratedSources);
    }

    [Fact]
    public void Generator_ReportsYUE002_AndExcludesConflictingMembers()
    {
        const string source = """
            using YueScriptSharp.Attributes;

            namespace Demo;

            [YueExport]
            public partial class ConflictModel
            {
                public int MaxHP { get; set; }
                public int MaxHp { get; set; }
                public int SafeValue { get; set; }
            }
            """;

        GeneratorRunResult result = RunGenerator(source);

        Diagnostic diag = Assert.Single(result.Diagnostics, d => d.Id == "YUE002");
        Assert.Equal(DiagnosticSeverity.Error, diag.Severity);
        string message = diag.GetMessage();
        Assert.Contains("max_hp", message);
        Assert.Contains("MaxHP", message);
        Assert.Contains("MaxHp", message);

        string generatedBinding = GetGeneratedSource(result, "ConflictModel.YueExport.g.cs");
        Assert.DoesNotContain("\"max_hp\"", generatedBinding);
        Assert.Contains("\"safe_value\"", generatedBinding);
    }

    [Fact]
    public void Generator_RespectsSnakeCasePrecedence_AndMsBuildGlobalOverride()
    {
        const string source = """
            using YueScriptSharp.Attributes;

            namespace Demo;

            [YueExport]
            public partial class DefaultGlobalType
            {
                public int MaxHP { get; set; }

                [YueMember(SnakeCase = true)]
                public int ForceSnake { get; set; }

                [YueMember("custom_explicit")]
                public int IgnoredPascal { get; set; }
            }

            [YueExport(SnakeCase = true)]
            public partial class ClassOverrideType
            {
                public int GetHTTPResponse() => 200;

                [YueMember(SnakeCase = false)]
                public int KeepPascal { get; set; }
            }
            """;

        // MSBuild YueSnakeCaseByDefault = false
        GeneratorRunResult result = RunGenerator(source, new Dictionary<string, string>
        {
            ["build_property.YueSnakeCaseByDefault"] = "false"
        });

        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        string defaultTypeCode = GetGeneratedSource(result, "DefaultGlobalType.YueExport.g.cs");
        Assert.Contains("\"MaxHP\"", defaultTypeCode);
        Assert.Contains("\"force_snake\"", defaultTypeCode);
        Assert.Contains("\"custom_explicit\"", defaultTypeCode);

        string classOverrideCode = GetGeneratedSource(result, "ClassOverrideType.YueExport.g.cs");
        Assert.Contains("\"get_http_response\"", classOverrideCode);
        Assert.Contains("\"KeepPascal\"", classOverrideCode);
    }

    [Fact]
    public void Generator_EmitsGlobalQualifiedBindToAndBindHooks_AndCompilesCleanly()
    {
        const string source = """
            using YueScriptSharp.Attributes;

            namespace Demo.Game;

            [YueExport("Hero", Category = "Actors")]
            public partial class HeroApi
            {
                [YueMember(ReadOnly = true)]
                public int MaxHP { get; set; } = 100;

                public string? Nickname { get; set; }

                [YueIgnore]
                public string SecretToken { get; set; } = "hidden";

                public int Heal(int amount, int end = 10, string? local = null) => amount + end;

                public void Attack(int damage) { }
                public void Attack(int damage, string element) { }

                [YueHook("on_damage", Priority = 50, Filter = "player.*")]
                [YueHook("on_tick", Priority = 10)]
                public void HandleEvent(int amount) { }
            }
            """;

        (GeneratorRunResult result, Microsoft.CodeAnalysis.Compilation outputCompilation) = RunGeneratorWithOutputCompilation(source);

        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(
            outputCompilation.GetDiagnostics(),
            d => d.Severity == DiagnosticSeverity.Error);

        string bindingCode = GetGeneratedSource(result, "HeroApi.YueExport.g.cs");
        Assert.Contains("global::YueScriptSharp.Runtime.IYueExportable, global::YueScriptSharp.Runtime.IYueHookable", bindingCode);
        Assert.Contains("global::YueScriptSharp.Runtime.IYueBinder", bindingCode);
        Assert.Contains("global::YueScriptSharp.Runtime.IYueHookRegistry", bindingCode);
        Assert.Contains("\"max_hp\"", bindingCode);
        Assert.Contains("\"nickname\"", bindingCode);
        Assert.DoesNotContain("SecretToken", bindingCode);
        Assert.Contains("registry.RegisterHook(\"on_damage\"", bindingCode);
        Assert.Contains("registry.RegisterHook(\"on_tick\"", bindingCode);

        string luaLsCode = GetGeneratedSource(result, "YueLuaLsDefinitions.g.cs");
        Assert.Contains("---@meta", luaLsCode);
        Assert.Contains("---@class Hero", luaLsCode);
        Assert.Contains("---@field max_hp integer (readonly)", luaLsCode);
        Assert.Contains("---@field nickname string?", luaLsCode);
        Assert.Contains("---@param p_end? integer default: 10", luaLsCode);
        Assert.Contains("---@param p_local? string default: nil", luaLsCode);
        Assert.Contains("---@return integer", luaLsCode);
        Assert.Contains("---@overload fun(damage: integer, element: string)", luaLsCode);
        Assert.Contains("function Hero:heal(amount, p_end, p_local) end", luaLsCode);
    }

    private static GeneratorRunResult RunGenerator(
        string source,
        Dictionary<string, string>? globalOptions = null)
    {
        (GeneratorRunResult result, _) = RunGeneratorWithOutputCompilation(source, globalOptions);
        return result;
    }

    private static (GeneratorRunResult Result, Microsoft.CodeAnalysis.Compilation OutputCompilation) RunGeneratorWithOutputCompilation(
        string source,
        Dictionary<string, string>? globalOptions = null)
    {
        SyntaxTree syntaxTree = CSharpSyntaxTree.ParseText(source);

        var references = AppDomain.CurrentDomain
            .GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrWhiteSpace(a.Location))
            .Select(a => MetadataReference.CreateFromFile(a.Location))
            .Concat([
                MetadataReference.CreateFromFile(typeof(YueExportAttribute).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(IYueBinder).Assembly.Location)
            ])
            .GroupBy(r => r.Display, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .Cast<MetadataReference>()
            .ToArray();

        CSharpCompilation compilation = CSharpCompilation.Create(
            assemblyName: "GeneratorTestAssembly",
            syntaxTrees: [syntaxTree],
            references: references,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var generator = new YueExportGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: [generator.AsSourceGenerator()],
            optionsProvider: globalOptions is null ? null : new TestAnalyzerConfigOptionsProvider(globalOptions));

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Microsoft.CodeAnalysis.Compilation outputCompilation, out _);
        return (driver.GetRunResult().Results[0], outputCompilation);
    }

    private static string GetGeneratedSource(GeneratorRunResult result, string hintSuffix)
    {
        GeneratedSourceResult match = result.GeneratedSources.Single(s =>
            s.HintName.EndsWith(hintSuffix, StringComparison.Ordinal));
        return match.SourceText.ToString();
    }

    private sealed class TestAnalyzerConfigOptionsProvider(Dictionary<string, string> globalOptions)
        : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new DictOptions(globalOptions);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => DictOptions.Empty;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => DictOptions.Empty;

        private sealed class DictOptions(Dictionary<string, string> values) : AnalyzerConfigOptions
        {
            public static readonly DictOptions Empty = new(new Dictionary<string, string>());

            public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
                => values.TryGetValue(key, out value);
        }
    }
}
