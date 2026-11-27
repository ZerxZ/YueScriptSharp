using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;
using YueScriptSharp.Attributes;
using YueScriptSharp.Generated;
using YueScriptSharp.Generators;
using YueScriptSharp.NLua;
using YueScriptSharp.Runtime;

namespace YueScriptSharp.Tests;

// --- Live compile-time source-generated fixtures exercising all new attributes & generators ---

[YueEnum(Category = "Combat")]
[YueDoc("Elemental damage types.")]
public enum DamageElement
{
    [YueDoc("Fire damage.")]
    Fire = 1,
    IceBlast = 2,
    [YueMember("thunder")]
    Lightning = 3,
    [YueIgnore]
    InternalOnly = 99
}

[YueEnum("StanceKind", ExportAsStrings = true)]
public enum CombatStance
{
    Idle,
    HeavyAttack
}

[YueFromTable]
[YueDoc("Nested hero statistics block.")]
public partial class HeroStatsDto
{
    [YueRequired]
    [YueRange(1, 999)]
    public int Hp { get; set; }

    [YueDefault(50)]
    public int Mana { get; set; }
}

[YueFromTable("HeroBlueprint", Category = "Config")]
[YueDoc("Declarative blueprint deserialized from YueScript config tables.")]
public partial class HeroBlueprintDto
{
    [YueRequired]
    public string Name { get; set; } = string.Empty;

    [YueValues("idle", "run", "attack")]
    [YueDefault("idle")]
    public string Stance { get; set; } = "idle";

    public DamageElement Element { get; set; } = DamageElement.Fire;

    [YueRequired]
    public HeroStatsDto Stats { get; set; } = new();
}

[YueFromTable]
public partial struct Point2DDto
{
    [YueRequired]
    public int X { get; set; }

    [YueDefault(0)]
    public int Y { get; set; }
}

[YueGlobal]
[YueDoc("Global math helper functions registered directly into _G.")]
public static partial class GlobalMathHelpers
{
    public static int ClampValue(int value, int min, int max) => Math.Clamp(value, min, max);
}

[YueGlobal("StrUtils", Category = "Utilities")]
public static partial class GlobalStringUtils
{
    public static string Shout(string text) => text.ToUpperInvariant() + "!";
}

[YueExport("Gadget", Category = "Tools")]
[YueDoc("Interactive gadget with validation, constructor, and Lua metamethods.", Example = "tostring(Gadget)")]
public partial class ValidatedGadget
{
    public ValidatedGadget() : this("default") { }

    [YueConstructor("create")]
    [YueDoc("Creates a new gadget instance.")]
    public ValidatedGadget(string label)
    {
        Label = label;
    }

    public string Label { get; set; }

    [YueRange(0, 100)]
    [YueDoc("Power percentage.")]
    public int Power { get; set; } = 50;

    [YueValues("off", "standby", "active")]
    public string Mode { get; set; } = "standby";

    [YueDeprecated("Use Power instead")]
    public int LegacyCharge { get; set; } = 10;

    [YueDeprecated("Use Describe instead")]
    public string OldPing() => "pong";

    [YueMetamethod(YueMetamethodKind.ToString)]
    public string Describe() => $"Gadget({Label}:{Power}%)";

    [YueMetamethod(YueMetamethodKind.Len)]
    public int GetItemCount() => 7;
}

public sealed class ExtendedAttributesAndGeneratorsTests
{
    [Fact]
    public void YueEnumGenerator_ExportsReadOnlyIntegerAndStringEnums_AndLuaLsAnnotations()
    {
        using var engine = new YueEngine(NLuaBackend.CreateSandboxed())
            .RegisterExport(DamageElementYueExport.Instance)
            .RegisterExport(CombatStanceYueExport.Instance);

        object?[] res = engine.DoYueString("""
            ok, err = pcall -> DamageElement.fire = 99
            {
              fire: DamageElement.fire
              ice: DamageElement.ice_blast
              thunder: DamageElement.thunder
              hidden: DamageElement.internal_only
              stance_idle: StanceKind.idle
              stance_heavy: StanceKind.heavy_attack
              readonly_ok: ok
              readonly_err: err
            }
            """);

        using var obj = Assert.IsType<YueObject>(res[0]);
        Assert.Equal(1, obj.Get<int>("fire"));
        Assert.Equal(2, obj.Get<int>("ice"));
        Assert.Equal(3, obj.Get<int>("thunder"));
        Assert.False(obj.HasMember("hidden"));
        Assert.Equal("idle", obj.Get<string>("stance_idle"));
        Assert.Equal("heavy_attack", obj.Get<string>("stance_heavy"));
        Assert.False(obj.Get<bool>("readonly_ok"));
        Assert.Contains("read-only", obj.Get<string>("readonly_err"), StringComparison.OrdinalIgnoreCase);

        Assert.Contains("---@enum DamageElement", YueEnumLuaLsDefinitions.Content);
        Assert.Contains("fire = 1", YueEnumLuaLsDefinitions.Content);
        Assert.Contains("---@enum StanceKind", YueEnumLuaLsDefinitions.Content);
        Assert.Contains("heavy_attack = \"heavy_attack\"", YueEnumLuaLsDefinitions.Content);
    }

    [Fact]
    public void YueTableModelGenerator_DeserializesValidatesAndWritesBackDtos()
    {
        using var engine = new YueEngine(NLuaBackend.CreateSandboxed());

        HeroBlueprintDto dto = engine.EvaluateTable<HeroBlueprintDto>("""
            {
              name: "Xiaoyu"
              stance: "attack"
              element: "IceBlast"
              stats:
                hp: 240
            }
            """);

        Assert.Equal("Xiaoyu", dto.Name);
        Assert.Equal("attack", dto.Stance);
        Assert.Equal(DamageElement.IceBlast, dto.Element);
        Assert.Equal(240, dto.Stats.Hp);
        Assert.Equal(50, dto.Stats.Mana); // [YueDefault(50)] applied

        // Struct DTO works identically
        Point2DDto pt = engine.EvaluateTable<Point2DDto>("{ x: 42 }");
        Assert.Equal(42, pt.X);
        Assert.Equal(0, pt.Y);

        // Missing [YueRequired]
        using YueObject missingTable = engine.EvaluateYue<YueObject>("{ stats: { hp: 10 } }")!;
        Assert.False(HeroBlueprintDto.TryFromTable(missingTable, out _, out string? missingErr));
        Assert.Contains("name", missingErr);

        // Out of [YueRange(1, 999)]
        using YueObject badRangeTable = engine.EvaluateYue<YueObject>("{ name: 'Bad', stats: { hp: 5000 } }")!;
        Assert.False(HeroBlueprintDto.TryFromTable(badRangeTable, out _, out string? rangeErr));
        Assert.Contains("outside [1, 999]", rangeErr);

        // Disallowed [YueValues]
        using YueObject badStanceTable = engine.EvaluateYue<YueObject>("{ name: 'Bad', stance: 'fly', stats: { hp: 100 } }")!;
        Assert.False(HeroBlueprintDto.TryFromTable(badStanceTable, out _, out string? valErr));
        Assert.Contains("not in allowed set", valErr);

        // WriteToTable round-trip
        using YueObject targetTable = engine.EvaluateYue<YueObject>("{}")!;
        pt.WriteToTable(targetTable);
        Assert.Equal(42, targetTable.Get<int>("x"));
        Assert.Equal(0, targetTable.Get<int>("y"));

        Assert.Contains("---@class HeroBlueprint", YueTableModelLuaLsDefinitions.Content);
        Assert.Contains("\"idle\" | \"run\" | \"attack\"", YueTableModelLuaLsDefinitions.Content);
        Assert.Contains("[range: 1..999]", YueTableModelLuaLsDefinitions.Content);
    }

    [Fact]
    public void YueGlobalGenerator_BindsTopLevelGlobalsAndModuleTables()
    {
        using var engine = new YueEngine(NLuaBackend.CreateSandboxed())
            .RegisterExport(GlobalMathHelpersYueGlobalExport.Instance)
            .RegisterExport(GlobalStringUtilsYueGlobalExport.Instance);

        int clamped = engine.EvaluateYue<int>("clamp_value 150, 0, 100");
        string shouted = engine.EvaluateYue<string>("StrUtils.shout 'yuescript'")!;

        Assert.Equal(100, clamped);
        Assert.Equal("YUESCRIPT!", shouted);
    }

    [Fact]
    public void YueExport_SupportsRangeValuesValidationConstructorsMetamethodsAndDocs()
    {
        var gadget = new ValidatedGadget("alpha");
        using var engine = new YueEngine(NLuaBackend.CreateSandboxed())
            .RegisterExport(gadget);

        object?[] res = engine.DoYueString("""
            Gadget.power = 85
            Gadget.mode = "active"
            str = tostring Gadget
            len = #Gadget
            okRange, _ = pcall -> Gadget.power = 999
            okVal, _ = pcall -> Gadget.mode = "broken"
            created = Gadget.create "beta"
            return str, len, okRange, okVal, created
            """);

        Assert.Equal("Gadget(alpha:85%)", res[0]);
        Assert.Equal(7L, res[1]);
        Assert.Equal(false, res[2]);
        Assert.Equal(false, res[3]);
        var created = Assert.IsType<ValidatedGadget>(res[4]);
        Assert.Equal("beta", created.Label);

        Assert.Contains("--- Interactive gadget with validation", YueLuaLsDefinitions.Content);
        Assert.Contains("(deprecated: Use Power instead)", YueLuaLsDefinitions.Content);
        Assert.Contains("---@deprecated Use Describe instead", YueLuaLsDefinitions.Content);
        Assert.Contains("\"off\" | \"standby\" | \"active\"", YueLuaLsDefinitions.Content);
        Assert.Contains("[range: 0..100]", YueLuaLsDefinitions.Content);
        Assert.Contains("function Gadget.create(label) end", YueLuaLsDefinitions.Content);
    }

    [Fact]
    public void Generators_ReportYUE003_YUE004_YUE005_YUE006_Diagnostics()
    {
        const string source = """
            using YueScriptSharp.Attributes;

            namespace DiagTest;

            [YueExport]
            public partial class GenericBox<T> { }

            [YueFromTable]
            public class NonPartialDto
            {
                public int X { get; set; }
            }

            [YueExport]
            public partial class BadConstraints
            {
                [YueRange(10, 5)]
                public int InvertedRange { get; set; }

                [YueRange(0, 10)]
                public string NonNumericRange { get; set; } = "";

                [YueMetamethod(YueMetamethodKind.ToString)]
                public string FirstToString() => "a";

                [YueMetamethod(YueMetamethodKind.ToString)]
                public string DuplicateToString() => "b";
            }
            """;

        SyntaxTree tree = CSharpSyntaxTree.ParseText(source);
        MetadataReference[] refs = AppDomain.CurrentDomain
            .GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrWhiteSpace(a.Location))
            .Select(a => MetadataReference.CreateFromFile(a.Location))
            .Concat([MetadataReference.CreateFromFile(typeof(YueExportAttribute).Assembly.Location)])
            .GroupBy(r => r.Display, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .Cast<MetadataReference>()
            .ToArray();

        CSharpCompilation compilation = CSharpCompilation.Create(
            "DiagTests",
            [tree],
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            new YueExportGenerator().AsSourceGenerator(),
            new YueEnumGenerator().AsSourceGenerator(),
            new YueTableModelGenerator().AsSourceGenerator());

        driver = driver.RunGenerators(compilation);
        GeneratorDriverRunResult runResult = driver.GetRunResult();

        string[] diagIds = runResult.Diagnostics.Select(d => d.Id).ToArray();
        Assert.Contains("YUE003", diagIds);
        Assert.Contains("YUE004", diagIds);
        Assert.Contains("YUE005", diagIds);
        Assert.Contains("YUE006", diagIds);
    }
}
