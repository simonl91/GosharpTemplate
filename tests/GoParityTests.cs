using System.Collections;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Text;
using GosharpTemplate;
using GosharpTemplate.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace GosharpTemplate.Tests;

// --- Models shared by runtime and generated parity tests ---

public sealed class ParityPair
{
    public string A { get; set; } = "";
    public string B { get; set; } = "";
}

public sealed class ParityTruthinessModel
{
    public bool BoolVal { get; set; }
    public string? StringVal { get; set; }
    public int IntVal { get; set; }
    public long LongVal { get; set; }
    public double DoubleVal { get; set; }
    public float FloatVal { get; set; }
    public decimal DecimalVal { get; set; }
    public short ShortVal { get; set; }
    public byte ByteVal { get; set; }
    public int? NullableInt { get; set; }
    public bool? NullableBool { get; set; }
    public int[]? ArrayVal { get; set; }
    public List<string>? ListVal { get; set; }
    public Dictionary<string, int>? DictVal { get; set; }
    public IEnumerable<int>? EnumerableVal { get; set; }
    public RawHtml RawVal { get; set; }
    public ParityStruct StructVal { get; set; }
    public object? ObjVal { get; set; }
}

public readonly struct ParityStruct
{
    public string Label { get; }
    public ParityStruct(string label) => Label = label;
    public override string ToString() => Label ?? "";
}

public sealed class ParityDeepA { public ParityDeepB? B { get; set; } }
public sealed class ParityDeepB { public ParityDeepC? C { get; set; } }
public sealed class ParityDeepC { public ParityDeepD? D { get; set; } }
public sealed class ParityDeepD { public string Leaf { get; set; } = ""; }

public sealed class ParityWithChain
{
    public string Outer { get; set; } = "";
    public ParityWithInner? Inner { get; set; }
}

public sealed class ParityWithInner
{
    public string Mid { get; set; } = "";
    public string? Leaf { get; set; }
}

public sealed class ParityFieldsAndStruct
{
    public string PublicField = "";
    public int PublicIntField;
    public ParityStruct? MaybeBox { get; set; }
}

public class ParityBaseShadow
{
    public string Name => "base";
    public string Inherited => "fromBase";
}

public sealed class ParityDerivedShadow : ParityBaseShadow
{
    public new string Name => "derived";
}

public interface IParityBaseUser { string Id { get; } }
public interface IParityDerivedUser : IParityBaseUser { string DisplayName { get; } }
public sealed class ParityUserImpl : IParityDerivedUser
{
    public string Id { get; set; } = "";
    public string DisplayName { get; set; } = "";
}

public sealed class ParityCustomIndexer
{
    private readonly string[] items;
    public ParityCustomIndexer(params string[] items) => this.items = items;
    public string this[int index] => items[index];
}

public sealed class ParityIndexersModel
{
    public int[][] Matrix { get; set; } = Array.Empty<int[]>();
    public string[] Arr { get; set; } = Array.Empty<string>();
    public List<string> List { get; set; } = new();
    public IReadOnlyList<string> ReadOnlyList { get; set; } = Array.Empty<string>();
    public IList NonGenericList { get; set; } = new ArrayList();
    public ParityCustomIndexer Custom { get; set; } = new();
}

public sealed class ParityKeywordMembers
{
    public string @if { get; set; } = "";
    public string @end { get; set; } = "";
    public string range { get; set; } = "";
    public string @true { get; set; } = "";
    public string @null { get; set; } = "";
    public string @class { get; set; } = "";
    public string @event { get; set; } = "";
    public string @object { get; set; } = "";
}

public sealed class ParityRangeGroup
{
    public string Name { get; set; } = "";
    public List<int>? Numbers { get; set; }
}

public sealed class ParityRangeModel
{
    public List<ParityRangeGroup>? Groups { get; set; }
    public HashSet<string>? Set { get; set; }
    public int[]? Ints { get; set; }
    public IEnumerable<string>? Lazy { get; set; }
}

public sealed class ParityDictsModel
{
    public Dictionary<string, string> StrDict { get; set; } = new();
    public Dictionary<string, int> IntDict { get; set; } = new();
    public IReadOnlyDictionary<string, string> RoDict { get; set; } = new ReadOnlyDictionary<string, string>(new Dictionary<string, string>());
    public Hashtable Table { get; set; } = new();
}

public sealed class ParityTreeNode
{
    public string Name { get; set; } = "";
    public List<ParityTreeNode>? Children { get; set; }
}

public sealed class ParityFuncModel
{
    public string Name { get; set; } = "";
    public int Count { get; set; }
    public ParityDeepA? Deep { get; set; }
    public string Html { get; set; } = "";
}

public sealed class ParityTrackedEnumerable : IEnumerable<string>
{
    public int EnumeratorCreatedCount { get; private set; }
    public int DisposedCount { get; private set; }
    private readonly string[] items;

    public ParityTrackedEnumerable(params string[] items) => this.items = items;

    public IEnumerator<string> GetEnumerator()
    {
        EnumeratorCreatedCount++;
        return new TrackedEnumerator(this);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private sealed class TrackedEnumerator : IEnumerator<string>
    {
        private readonly ParityTrackedEnumerable owner;
        private int index = -1;

        public TrackedEnumerator(ParityTrackedEnumerable owner) => this.owner = owner;
        public string Current => owner.items[index];
        object IEnumerator.Current => Current;
        public bool MoveNext() => ++index < owner.items.Length;
        public void Reset() => index = -1;
        public void Dispose() => owner.DisposedCount++;
    }
}

// --- Shared template constants & generated partial methods ---

public static partial class GoParityTemplates
{
    // 1. Whitespace trimming
    public const string TrimExpr = "x {{- .A -}} y";
    public const string TrimComment = "a {{- /* ignore me */ -}} b";
    public const string TrimBlocks = "  {{- if .A -}}\r\n  [{{.A}}]\r\n  {{- else -}}\r\n  [none]\r\n  {{- end -}}  ";
    public const string TrimAdjacent = "  {{- .A -}}\t\n{{- .B -}}  ";
    public const string TrimRange = "start\n  {{- range . -}}\n  ({{.}})\n  {{- end -}}\nend";
    public const string TrimWithAndTemplate = "{{define \"t\"}}  {{- . -}}  {{end}}X  {{- with .A -}}  {{- template \"t\" . -}}  {{- end -}}  Y";

    // 2. Truthiness
    public const string TruthinessAll =
        "bool={{if .BoolVal}}T{{else}}F{{end}}," +
        "str={{if .StringVal}}T{{else}}F{{end}}," +
        "int={{if .IntVal}}T{{else}}F{{end}}," +
        "long={{if .LongVal}}T{{else}}F{{end}}," +
        "dbl={{if .DoubleVal}}T{{else}}F{{end}}," +
        "flt={{if .FloatVal}}T{{else}}F{{end}}," +
        "dec={{if .DecimalVal}}T{{else}}F{{end}}," +
        "short={{if .ShortVal}}T{{else}}F{{end}}," +
        "byte={{if .ByteVal}}T{{else}}F{{end}}," +
        "nint={{if .NullableInt}}T{{else}}F{{end}}," +
        "nbool={{if .NullableBool}}T{{else}}F{{end}}," +
        "arr={{if .ArrayVal}}T{{else}}F{{end}}," +
        "list={{if .ListVal}}T{{else}}F{{end}}," +
        "dict={{if .DictVal}}T{{else}}F{{end}}," +
        "enum={{if .EnumerableVal}}T{{else}}F{{end}}," +
        "raw={{if .RawVal}}T{{else}}F{{end}}," +
        "struct={{if .StructVal}}T{{else}}F{{end}}," +
        "obj={{if .ObjVal}}T{{else}}F{{end}}";

    public const string NestedWithRestore =
        "out={{.Outer}}|" +
        "{{with .Inner}}mid={{.Mid}}|{{with .Leaf}}leaf={{.}}{{else}}noLeaf={{.Mid}}{{end}}|afterInner={{.Mid}}{{else}}noInner={{.Outer}}{{end}}|" +
        "restored={{.Outer}}|" +
        "{{with .NoSuchProp}}bad{{else}}missing={{.Outer}}{{end}}";

    // 3. Paths, fields, indexers, keywords, dicts
    public const string DeepChain = "[{{.B.C.D.Leaf}}]";
    public const string FieldsAndNullableStruct = "{{.PublicField}}|{{.PublicIntField}}|{{.MaybeBox.Label}}";
    public const string ShadowedProp = "{{.Name}}|{{.Inherited}}";
    public const string InterfaceModel = "{{.Id}}:{{.DisplayName}}";
    public const string RootIndex = "{{.[0]}}-{{.[2]}}";
    public const string AllIndexers = "{{.Matrix[1][2]}}|{{.Arr[1]}}|{{.List[0]}}|{{.ReadOnlyList[1]}}|{{.NonGenericList[0]}}|{{.Custom[1]}}";
    public const string KeywordMembers = "{{.if}}|{{.end}}|{{.range}}|{{.true}}|{{.null}}|{{.class}}|{{.event}}|{{.object}}";
    public const string DictMembers = "{{.StrDict.K1}}|{{.StrDict.Miss}}|{{.IntDict.N1}}|{{.IntDict.Miss}}|{{.RoDict.R1}}|{{.RoDict.Miss}}|{{.Table.H1}}|{{.Table.Miss}}";

    // 4. Range
    public const string NestedRange =
        "{{range .Groups}}G={{.Name}}[{{with .Numbers}}{{range .}}{{if .}}{{.}},{{else}}Z,{{end}}{{end}}{{end}}];{{end}}" +
        "I=[{{range .Ints}}{{.}};{{end}}]" +
        "L=[{{range .Lazy}}{{.}};{{end}}]";
    public const string HashSetRange = "{{range .Set}}{{.}}{{end}}";

    // 5. Composition
    public const string ForwardRefAndNoPipeline =
        "before={{template \"later\" .}}|nilCall={{template \"checkNil\"}}|inline={{define \"hidden\"}}NO{{end}}ok" +
        "{{define \"later\"}}L:{{.A}}{{end}}" +
        "{{define \"checkNil\"}}{{if .}}HAS{{else}}NIL{{end}}{{end}}";

    public const string RedefineAndPartialBlockOverride =
        "{{define \"dup\"}}first{{end}}{{define \"dup\"}}second{{end}}" +
        "{{block \"head\" .}}H:{{.A}}{{end}}|{{block \"foot\" .}}F:{{.B}}{{end}}|{{template \"dup\"}}" +
        "{{define \"foot\"}}CUSTOM:{{.B}}{{end}}";

    public const string RecursiveTree =
        "{{define \"node\"}}{{.Name}}{{if .Children}}({{range .Children}}{{template \"node\" .}},{{end}}){{end}}{{end}}{{template \"node\" .}}";

    // 6. Functions
    public const string FuncAllPositions =
        "zero={{Zero}}|" +
        "lit={{FmtLit \"hi\" -5 10000000000 2.5 true false null}}|" +
        "expr={{Upper .Name}}|" +
        "nullArg={{SafeLen .Deep.B.C.D.Leaf}}|" +
        "if={{if Gt .Count 3}}big{{else}}small{{end}}|" +
        "with={{with Wrap .Name}}W:{{.}}{{else}}empty{{end}}|" +
        "range={{range Split .Name \",\"}}[{{.}}]{{end}}|" +
        "tpl={{define \"echo\"}}{{Upper .}}{{end}}{{template \"echo\" Upper .Name}}|" +
        "blk={{block \"b\" Wrap .Name}}B:{{.}}{{end}}|" +
        "raw={{MakeRaw .Html}}|" +
        "nil={{MakeNull}}";

    // 7. HTML escaping & literal torture
    public const string EscapingAndUtf8 =
        "txt={{.A}}|raw={{.B}}|utf8=æøåÆØÅ🚀日本語";

    public const string EscapingRawAndPlain =
        "esc={{.Html}}|raw={{MakeRaw .Html}}|utf8=æøå🚀";

    public const string LiteralTorture =
        "quote=\"hello\"\\backslash\r\nnewline\ttab{single}{ {{.A}} }end";

    public const string EmptyTemplate = "";

    // 8. New low-hanging fruits: else if / else with, range..else, break/continue, built-in funcs, string escapes
    public const string ElseIfChain =
        "{{if eq .Count 1}}one{{else if eq .Count 2}}two{{else if gt .Count 2}}many{{else}}zero-or-neg{{end}}";

    public const string ElseIfTrim =
        "  {{- if .A -}}\n  A:{{.A}}\n  {{- else if .B -}}\n  B:{{.B}}\n  {{- else -}}\n  NONE\n  {{- end -}}  ";

    public const string ElseWithChain =
        "out={{.Outer}}|{{with .Inner}}in={{.Mid}}{{else with .Outer}}fallback={{.}}{{else}}empty{{end}}|after={{.Outer}}";

    public const string RangeWithElse =
        "{{range .Groups}}[{{.Name}}]{{else}}EMPTY:{{len .Ints}}{{end}}";

    public const string RangeBreakContinue =
        "{{range .Ints}}{{if eq . 2}}{{continue}}{{end}}{{if eq . 4}}{{break}}{{end}}[{{.}}]{{end}}";

    public const string NestedRangeBreakInnerOnly =
        "{{range .Groups}}{{.Name}}:{{range .Numbers}}{{if eq . 0}}{{break}}{{end}}{{.}},{{end}};{{end}}";

    public const string RangeBreakDisposesLazy =
        "{{range .Lazy}}{{if eq . \"stop\"}}{{break}}{{end}}[{{.}}]{{end}}";

    public const string BuiltinComparisons =
        "eq2={{eq .IntVal 5}}|" +
        "eq3={{eq .IntVal 1 5 9}}|" +
        "eqMix={{eq .IntVal 5.0}}|" +
        "eqStr={{eq .StringVal \"ok\"}}|" +
        "eqNil={{eq .ObjVal null}}|" +
        "ne={{ne .IntVal 6}}|" +
        "lt={{lt .IntVal 10}}|" +
        "le={{le .IntVal 5}}|" +
        "gt={{gt .DoubleVal 2}}|" +
        "ge={{ge .StringVal \"ok\"}}|" +
        "notF={{not .BoolVal}}|" +
        "notT={{not .IntVal}}";

    public const string BuiltinAndOrLen =
        "and={{and .A .B}}|" +
        "or={{or .A .B \"fallback\"}}|" +
        "ifAnd={{if and .A .B}}Y{{else}}N{{end}}|" +
        "ifOr={{if or .A .B}}Y{{else}}N{{end}}|" +
        "lenA={{len .A}}";

    public const string BuiltinLenTypes =
        "str={{len .StringVal}}|arr={{len .ArrayVal}}|list={{len .ListVal}}|dict={{len .DictVal}}|enum={{len .EnumerableVal}}|raw={{len .RawVal}}|nil={{len .ObjVal}}";

    public const string StringEscapesInAction =
        "eq={{if eq .A \"a\\\"b\\\\c\\nd\\te\"}}MATCH{{else}}NO{{end}}|out={{or .B \"quote:\\\"ok\\\"\\t\\\\done\"}}";

    // Static helpers (matching FuncMap registrations in tests)
    public static string Zero() => "Z0";
    public static string FmtLit(string s, int i, long l, double d, bool t, bool f, string? n) =>
        $"{s}:{i}:{l}:{d.ToString(System.Globalization.CultureInfo.InvariantCulture)}:{t}:{f}:{(n == null ? "NULL" : n)}";
    public static string Upper(string s) => s.ToUpperInvariant();
    public static int SafeLen(string? s) => s?.Length ?? -1;
    public static bool Gt(int a, int b) => a > b;
    public static string Wrap(string s) => string.IsNullOrEmpty(s) ? "" : $"<{s}>";
    public static string[] Split(string s, string sep) => s.Split(new[] { sep }, StringSplitOptions.None);
    public static RawHtml MakeRaw(string s) => new RawHtml(s);
    public static string? MakeNull() => null;

    public static FuncMap CreateParityFuncMap() => new FuncMap()
        .Add<string>(nameof(Zero), Zero)
        .AddVariadic(nameof(FmtLit), args => FmtLit(
            (string)args[0]!,
            Convert.ToInt32(args[1]),
            Convert.ToInt64(args[2]),
            Convert.ToDouble(args[3]),
            (bool)args[4]!,
            (bool)args[5]!,
            (string?)args[6]))
        .Add<string, string>(nameof(Upper), Upper)
        .Add<string?, int>(nameof(SafeLen), SafeLen)
        .Add<int, int, bool>(nameof(Gt), Gt)
        .Add<string, string>(nameof(Wrap), Wrap)
        .Add<string, string, string[]>(nameof(Split), Split)
        .Add<string, RawHtml>(nameof(MakeRaw), MakeRaw)
        .Add<string?>(nameof(MakeNull), MakeNull);

    // Generated partial methods
    [GoTemplate(Inline = TrimExpr)] public static partial string GenTrimExpr(ParityPair m);
    [GoTemplate(Inline = TrimComment)] public static partial string GenTrimComment(ParityPair m);
    [GoTemplate(Inline = TrimBlocks)] public static partial string GenTrimBlocks(ParityPair m);
    [GoTemplate(Inline = TrimAdjacent)] public static partial string GenTrimAdjacent(ParityPair m);
    [GoTemplate(Inline = TrimRange)] public static partial string GenTrimRange(string[] items);
    [GoTemplate(Inline = TrimWithAndTemplate)] public static partial string GenTrimWithAndTemplate(ParityPair m);

    [GoTemplate(Inline = TruthinessAll)] public static partial string GenTruthinessAll(ParityTruthinessModel m);
    [GoTemplate(Inline = NestedWithRestore)] public static partial string GenNestedWithRestore(ParityWithChain m);

    [GoTemplate(Inline = DeepChain)] public static partial string GenDeepChain(ParityDeepA? m);
    [GoTemplate(Inline = FieldsAndNullableStruct)] public static partial string GenFieldsAndNullableStruct(ParityFieldsAndStruct m);
    [GoTemplate(Inline = ShadowedProp)] public static partial string GenShadowedProp(ParityDerivedShadow m);
    [GoTemplate(Inline = InterfaceModel)] public static partial string GenInterfaceModel(IParityDerivedUser m);
    [GoTemplate(Inline = RootIndex)] public static partial string GenRootIndex(string[] m);
    [GoTemplate(Inline = AllIndexers)] public static partial string GenAllIndexers(ParityIndexersModel m);
    [GoTemplate(Inline = KeywordMembers)] public static partial string GenKeywordMembers(ParityKeywordMembers m);
    [GoTemplate(Inline = DictMembers)] public static partial string GenDictMembers(ParityDictsModel m);

    [GoTemplate(Inline = NestedRange)] public static partial string GenNestedRange(ParityRangeModel m);
    [GoTemplate(Inline = HashSetRange)] public static partial string GenHashSetRange(ParityRangeModel m);

    [GoTemplate(Inline = ForwardRefAndNoPipeline)] public static partial string GenForwardRefAndNoPipeline(ParityPair m);
    [GoTemplate(Inline = RedefineAndPartialBlockOverride)] public static partial string GenRedefineAndPartialBlockOverride(ParityPair m);
    [GoTemplate(Inline = RecursiveTree, MaxExecutionDepth = 10)] public static partial string GenRecursiveTree(ParityTreeNode m);

    [GoTemplate(Inline = FuncAllPositions, AutoEscapeHtml = true)] public static partial string GenFuncAllPositionsHtml(ParityFuncModel m);
    [GoTemplate(Inline = FuncAllPositions, AutoEscapeHtml = false)] public static partial string GenFuncAllPositionsPlain(ParityFuncModel m);

    [GoTemplate(Inline = EscapingAndUtf8, AutoEscapeHtml = true)] public static partial string GenEscapingAndUtf8(ParityPair m);
    [GoTemplate(Inline = EscapingRawAndPlain, AutoEscapeHtml = true)] public static partial string GenEscapingRawAndPlain(ParityFuncModel m);
    [GoTemplate(Inline = LiteralTorture)] public static partial string GenLiteralTorture(ParityPair m);
    [GoTemplate(Inline = EmptyTemplate)] public static partial string GenEmptyTemplate();

    [GoTemplate(Inline = ElseIfChain)] public static partial string GenElseIfChain(ParityFuncModel m);
    [GoTemplate(Inline = ElseIfTrim)] public static partial string GenElseIfTrim(ParityPair m);
    [GoTemplate(Inline = ElseWithChain)] public static partial string GenElseWithChain(ParityWithChain m);
    [GoTemplate(Inline = RangeWithElse)] public static partial string GenRangeWithElse(ParityRangeModel m);
    [GoTemplate(Inline = RangeBreakContinue)] public static partial string GenRangeBreakContinue(ParityRangeModel m);
    [GoTemplate(Inline = NestedRangeBreakInnerOnly)] public static partial string GenNestedRangeBreakInnerOnly(ParityRangeModel m);
    [GoTemplate(Inline = RangeBreakDisposesLazy)] public static partial string GenRangeBreakDisposesLazy(ParityRangeModel m);
    [GoTemplate(Inline = BuiltinComparisons)] public static partial string GenBuiltinComparisons(ParityTruthinessModel m);
    [GoTemplate(Inline = BuiltinAndOrLen)] public static partial string GenBuiltinAndOrLen(ParityPair m);
    [GoTemplate(Inline = BuiltinLenTypes)] public static partial string GenBuiltinLenTypes(ParityTruthinessModel m);
    [GoTemplate(Inline = StringEscapesInAction)] public static partial string GenStringEscapesInAction(ParityPair m);
}

[TestFixture]
public class GoParityTests
{
    private static void AssertParity<T>(
        string templateText,
        T model,
        Func<T, string> generated,
        string expected,
        bool autoEscapeHtml = false,
        FuncMap? funcs = null,
        int maxExecutionDepth = TemplateOptions.DefaultMaxExecutionDepth)
    {
        var opts = new TemplateOptions
        {
            AutoEscapeHtml = autoEscapeHtml,
            Funcs = funcs,
            MaxExecutionDepth = maxExecutionDepth
        };
        var runtime = new Template(opts);
        runtime.Parse("main", templateText);

        var rtResult = runtime.ExecuteTemplate("main", model!);
        var genResult = generated(model);

        Assert.That(rtResult, Is.EqualTo(expected), "Runtime output differed from expected");
        Assert.That(genResult, Is.EqualTo(expected), "Generated output differed from expected");
        Assert.That(genResult, Is.EqualTo(rtResult), "Generated output differed from runtime output");
    }

    // --- 1. Whitespace Trimming ---

    [Test]
    public void TrimWhitespaceMatchesBetweenRuntimeAndGenerator()
    {
        AssertParity(GoParityTemplates.TrimExpr, new ParityPair { A = "MID" }, GoParityTemplates.GenTrimExpr, "xMIDy");
        AssertParity(GoParityTemplates.TrimComment, new ParityPair(), GoParityTemplates.GenTrimComment, "ab");
        AssertParity(GoParityTemplates.TrimBlocks, new ParityPair { A = "ok" }, GoParityTemplates.GenTrimBlocks, "[ok]");
        AssertParity(GoParityTemplates.TrimBlocks, new ParityPair { A = "" }, GoParityTemplates.GenTrimBlocks, "[none]");
        AssertParity(GoParityTemplates.TrimAdjacent, new ParityPair { A = "1", B = "2" }, GoParityTemplates.GenTrimAdjacent, "12");
        AssertParity(GoParityTemplates.TrimRange, new[] { "a", "b", "c" }, GoParityTemplates.GenTrimRange, "start(a)(b)(c)end");
        AssertParity(GoParityTemplates.TrimWithAndTemplate, new ParityPair { A = "Z" }, GoParityTemplates.GenTrimWithAndTemplate, "XZY");
    }

    // --- 2. Truthiness Matrix ---

    [Test]
    public void TruthinessAllFalsyValuesMatch()
    {
        var allFalse = new ParityTruthinessModel
        {
            BoolVal = false,
            StringVal = "",
            IntVal = 0,
            LongVal = 0L,
            DoubleVal = 0.0,
            FloatVal = 0f,
            DecimalVal = 0m,
            ShortVal = 0,
            ByteVal = 0,
            NullableInt = 0,      // Nullable<int>(0) must be falsy!
            NullableBool = false, // Nullable<bool>(false) must be falsy!
            ArrayVal = Array.Empty<int>(),
            ListVal = new List<string>(),
            DictVal = new Dictionary<string, int>(),
            EnumerableVal = Enumerable.Empty<int>(),
            RawVal = new RawHtml(""),
            StructVal = default,  // non-numeric struct is truthy in Go/C#
            ObjVal = null
        };

        AssertParity(
            GoParityTemplates.TruthinessAll,
            allFalse,
            GoParityTemplates.GenTruthinessAll,
            "bool=F,str=F,int=F,long=F,dbl=F,flt=F,dec=F,short=F,byte=F,nint=F,nbool=F,arr=F,list=F,dict=F,enum=F,raw=F,struct=T,obj=F");

        // Also test null Nullable<T> and null collections
        var allNull = new ParityTruthinessModel
        {
            StringVal = null,
            NullableInt = null,
            NullableBool = null,
            ArrayVal = null,
            ListVal = null,
            DictVal = null,
            EnumerableVal = null,
            ObjVal = null
        };

        AssertParity(
            GoParityTemplates.TruthinessAll,
            allNull,
            GoParityTemplates.GenTruthinessAll,
            "bool=F,str=F,int=F,long=F,dbl=F,flt=F,dec=F,short=F,byte=F,nint=F,nbool=F,arr=F,list=F,dict=F,enum=F,raw=F,struct=T,obj=F");
    }

    [Test]
    public void TruthinessAllTruthyValuesMatch()
    {
        static IEnumerable<int> YieldOne() { yield return 1; }

        var allTrue = new ParityTruthinessModel
        {
            BoolVal = true,
            StringVal = " ", // single space is truthy
            IntVal = -1,
            LongVal = 1L,
            DoubleVal = 0.001,
            FloatVal = -0.5f,
            DecimalVal = 0.01m,
            ShortVal = 1,
            ByteVal = 1,
            NullableInt = -5,
            NullableBool = true,
            ArrayVal = new[] { 0 },
            ListVal = new List<string> { "" },
            DictVal = new Dictionary<string, int> { ["k"] = 0 },
            EnumerableVal = YieldOne(),
            RawVal = new RawHtml(" "),
            StructVal = new ParityStruct("s"),
            ObjVal = new object()
        };

        AssertParity(
            GoParityTemplates.TruthinessAll,
            allTrue,
            GoParityTemplates.GenTruthinessAll,
            "bool=T,str=T,int=T,long=T,dbl=T,flt=T,dec=T,short=T,byte=T,nint=T,nbool=T,arr=T,list=T,dict=T,enum=T,raw=T,struct=T,obj=T");
    }

    [Test]
    public void NestedWithScopeRestorationAndMissingFieldMatch()
    {
        var full = new ParityWithChain { Outer = "O", Inner = new ParityWithInner { Mid = "M", Leaf = "L" } };
        AssertParity(GoParityTemplates.NestedWithRestore, full, GoParityTemplates.GenNestedWithRestore,
            "out=O|mid=M|leaf=L|afterInner=M|restored=O|missing=O");

        var noLeaf = new ParityWithChain { Outer = "O", Inner = new ParityWithInner { Mid = "M", Leaf = "" } };
        AssertParity(GoParityTemplates.NestedWithRestore, noLeaf, GoParityTemplates.GenNestedWithRestore,
            "out=O|mid=M|noLeaf=M|afterInner=M|restored=O|missing=O");

        var noInner = new ParityWithChain { Outer = "O", Inner = null };
        AssertParity(GoParityTemplates.NestedWithRestore, noInner, GoParityTemplates.GenNestedWithRestore,
            "out=O|noInner=O|restored=O|missing=O");
    }

    // --- 3. Paths, Fields, Indexers, Keywords, Dictionaries ---

    [Test]
    public void DeepNullPropagationAtEveryHopMatches()
    {
        var full = new ParityDeepA { B = new ParityDeepB { C = new ParityDeepC { D = new ParityDeepD { Leaf = "OK" } } } };
        AssertParity(GoParityTemplates.DeepChain, full, GoParityTemplates.GenDeepChain, "[OK]");

        AssertParity(GoParityTemplates.DeepChain, new ParityDeepA { B = new ParityDeepB { C = new ParityDeepC { D = null } } }, GoParityTemplates.GenDeepChain, "[]");
        AssertParity(GoParityTemplates.DeepChain, new ParityDeepA { B = new ParityDeepB { C = null } }, GoParityTemplates.GenDeepChain, "[]");
        AssertParity(GoParityTemplates.DeepChain, new ParityDeepA { B = null }, GoParityTemplates.GenDeepChain, "[]");

        // Top-level null root with field access must throw TemplateExecutionException in both
        var runtime = new Template();
        runtime.Parse("main", GoParityTemplates.DeepChain);
        Assert.Throws<TemplateExecutionException>(() => runtime.ExecuteTemplate("main", null));
        Assert.Throws<TemplateExecutionException>(() => GoParityTemplates.GenDeepChain(null));
    }

    [Test]
    public void PublicFieldsNullableStructShadowingAndInterfacesMatch()
    {
        AssertParity(
            GoParityTemplates.FieldsAndNullableStruct,
            new ParityFieldsAndStruct { PublicField = "F", PublicIntField = 9, MaybeBox = new ParityStruct("BOX") },
            GoParityTemplates.GenFieldsAndNullableStruct,
            "F|9|BOX");

        AssertParity(
            GoParityTemplates.FieldsAndNullableStruct,
            new ParityFieldsAndStruct { PublicField = "F", PublicIntField = 0, MaybeBox = null },
            GoParityTemplates.GenFieldsAndNullableStruct,
            "F|0|");

        AssertParity(GoParityTemplates.ShadowedProp, new ParityDerivedShadow(), GoParityTemplates.GenShadowedProp, "derived|fromBase");
        AssertParity<IParityDerivedUser>(
            GoParityTemplates.InterfaceModel,
            new ParityUserImpl { Id = "42", DisplayName = "Ada" },
            GoParityTemplates.GenInterfaceModel,
            "42:Ada");
    }

    [Test]
    public void RootAndNestedIndexersMatch()
    {
        AssertParity(GoParityTemplates.RootIndex, new[] { "x", "y", "z" }, GoParityTemplates.GenRootIndex, "x-z");

        var model = new ParityIndexersModel
        {
            Matrix = new[] { new[] { 1, 2, 3 }, new[] { 4, 5, 6 } },
            Arr = new[] { "a0", "a1" },
            List = new List<string> { "l0", "l1" },
            ReadOnlyList = new[] { "r0", "r1" },
            NonGenericList = new ArrayList { "ng0", "ng1" },
            Custom = new ParityCustomIndexer("c0", "c1")
        };

        AssertParity(GoParityTemplates.AllIndexers, model, GoParityTemplates.GenAllIndexers, "6|a1|l0|r1|ng0|c1");
    }

    [Test]
    public void TemplateAndCSharpKeywordMemberNamesMatch()
    {
        var model = new ParityKeywordMembers
        {
            @if = "1",
            @end = "2",
            range = "3",
            @true = "4",
            @null = "5",
            @class = "6",
            @event = "7",
            @object = "8"
        };

        AssertParity(GoParityTemplates.KeywordMembers, model, GoParityTemplates.GenKeywordMembers, "1|2|3|4|5|6|7|8");
    }

    [Test]
    public void DictionariesMatchBetweenRuntimeAndGenerator()
    {
        var model = new ParityDictsModel
        {
            StrDict = new Dictionary<string, string> { ["K1"] = "V1" },
            IntDict = new Dictionary<string, int> { ["N1"] = 7 },
            RoDict = new ReadOnlyDictionary<string, string>(new Dictionary<string, string> { ["R1"] = "RV1" }),
            Table = new Hashtable { ["H1"] = "HV1" }
        };

        // Note: check missing key on Dictionary<string, int> explicitly (runtime returns null -> "", generator returns default(int) -> "0"!)
        // Let's assert exact parity here to verify whether runtime and generator agree!
        AssertParity(GoParityTemplates.DictMembers, model, GoParityTemplates.GenDictMembers, "V1||7||RV1||HV1|");
    }

    // --- 4. Range ---

    [Test]
    public void NestedRangeNullRangeLazyDisposalAndHashSetMatch()
    {
        var trackedRt = new ParityTrackedEnumerable("p", "q");
        var trackedGen = new ParityTrackedEnumerable("p", "q");

        var rtModel = new ParityRangeModel
        {
            Groups = new List<ParityRangeGroup>
            {
                new() { Name = "A", Numbers = new List<int> { 1, 0, 2 } },
                new() { Name = "Empty", Numbers = new List<int>() },
                new() { Name = "Null", Numbers = null }
            },
            Ints = new[] { 10, 20 },
            Lazy = trackedRt
        };
        var genModel = new ParityRangeModel
        {
            Groups = rtModel.Groups,
            Ints = rtModel.Ints,
            Lazy = trackedGen
        };

        var rt = new Template();
        rt.Parse("main", GoParityTemplates.NestedRange);
        var rtOut = rt.ExecuteTemplate("main", rtModel);
        var genOut = GoParityTemplates.GenNestedRange(genModel);

        const string expected = "G=A[1,Z,2,];G=Empty[];G=Null[];I=[10;20;]L=[p;q;]";
        Assert.That(rtOut, Is.EqualTo(expected));
        Assert.That(genOut, Is.EqualTo(expected));
        Assert.That(trackedRt.EnumeratorCreatedCount, Is.EqualTo(1));
        Assert.That(trackedRt.DisposedCount, Is.EqualTo(1));
        Assert.That(trackedGen.EnumeratorCreatedCount, Is.EqualTo(1));
        Assert.That(trackedGen.DisposedCount, Is.EqualTo(1));

        // Single-element HashSet (deterministic order)
        AssertParity(GoParityTemplates.HashSetRange, new ParityRangeModel { Set = new HashSet<string> { "only" } }, GoParityTemplates.GenHashSetRange, "only");
        AssertParity(GoParityTemplates.HashSetRange, new ParityRangeModel { Set = null }, GoParityTemplates.GenHashSetRange, "");
    }

    // --- 5. Composition ---

    [Test]
    public void ForwardReferencesNoPipelineRedefineAndPartialBlockOverrideMatch()
    {
        AssertParity(
            GoParityTemplates.ForwardRefAndNoPipeline,
            new ParityPair { A = "hello" },
            GoParityTemplates.GenForwardRefAndNoPipeline,
            "before=L:hello|nilCall=NIL|inline=ok");

        AssertParity(
            GoParityTemplates.RedefineAndPartialBlockOverride,
            new ParityPair { A = "top", B = "bot" },
            GoParityTemplates.GenRedefineAndPartialBlockOverride,
            "H:top|CUSTOM:bot|second");
    }

    [Test]
    public void RecursiveTreeTraversalAndDepthLimitMatch()
    {
        var tree = new ParityTreeNode
        {
            Name = "root",
            Children = new List<ParityTreeNode>
            {
                new() { Name = "a", Children = new List<ParityTreeNode> { new() { Name = "a1" } } },
                new() { Name = "b" }
            }
        };

        AssertParity(
            GoParityTemplates.RecursiveTree,
            tree,
            GoParityTemplates.GenRecursiveTree,
            "root(a(a1,),b,)",
            maxExecutionDepth: 10);

        // Cycle must trigger TemplateExecutionException in both
        var cycle = new ParityTreeNode { Name = "loop" };
        cycle.Children = new List<ParityTreeNode> { cycle };

        var rt = new Template(new TemplateOptions { MaxExecutionDepth = 10 });
        rt.Parse("main", GoParityTemplates.RecursiveTree);
        Assert.Throws<TemplateExecutionException>(() => rt.ExecuteTemplate("main", cycle));
        Assert.Throws<TemplateExecutionException>(() => GoParityTemplates.GenRecursiveTree(cycle));
    }

    // --- 6. Functions ---

    [Test]
    public void FunctionsInAllTemplatePositionsMatch()
    {
        var funcs = GoParityTemplates.CreateParityFuncMap();
        var model = new ParityFuncModel
        {
            Name = "a,b",
            Count = 5,
            Deep = new ParityDeepA { B = null },
            Html = "<b>bold</b>"
        };

        const string expectedHtml =
            "zero=Z0|lit=hi:-5:10000000000:2.5:True:False:NULL|expr=A,B|nullArg=-1|if=big|with=W:&lt;a,b&gt;|range=[a][b]|tpl=A,B|blk=B:&lt;a,b&gt;|raw=<b>bold</b>|nil=";

        AssertParity(
            GoParityTemplates.FuncAllPositions,
            model,
            GoParityTemplates.GenFuncAllPositionsHtml,
            expectedHtml,
            autoEscapeHtml: true,
            funcs: funcs);

        const string expectedPlain =
            "zero=Z0|lit=hi:-5:10000000000:2.5:True:False:NULL|expr=A,B|nullArg=-1|if=big|with=W:<a,b>|range=[a][b]|tpl=A,B|blk=B:<a,b>|raw=<b>bold</b>|nil=";

        AssertParity(
            GoParityTemplates.FuncAllPositions,
            model,
            GoParityTemplates.GenFuncAllPositionsPlain,
            expectedPlain,
            autoEscapeHtml: false,
            funcs: funcs);
    }

    // --- 7. HTML Escaping & Literal Torture ---

    [Test]
    public void HtmlEscapingDoubleEscapingUtf8AndTrickyLiteralsMatch()
    {
        AssertParity(
            GoParityTemplates.EscapingAndUtf8,
            new ParityPair { A = "<a href=\"x\" title='y'>&amp;</a>", B = "plain" },
            GoParityTemplates.GenEscapingAndUtf8,
            "txt=&lt;a href=&quot;x&quot; title=&#39;y&#39;&gt;&amp;amp;&lt;/a&gt;|raw=plain|utf8=æøåÆØÅ🚀日本語",
            autoEscapeHtml: true);

        AssertParity(
            GoParityTemplates.EscapingRawAndPlain,
            new ParityFuncModel { Html = "<div class='x'>&</div>" },
            GoParityTemplates.GenEscapingRawAndPlain,
            "esc=&lt;div class=&#39;x&#39;&gt;&amp;&lt;/div&gt;|raw=<div class='x'>&</div>|utf8=æøå🚀",
            autoEscapeHtml: true,
            funcs: GoParityTemplates.CreateParityFuncMap());

        AssertParity(
            GoParityTemplates.LiteralTorture,
            new ParityPair { A = "OK" },
            GoParityTemplates.GenLiteralTorture,
            "quote=\"hello\"\\backslash\r\nnewline\ttab{single}{ OK }end");

        var rtEmpty = new Template();
        rtEmpty.Parse("empty", GoParityTemplates.EmptyTemplate);
        Assert.That(rtEmpty.ExecuteTemplate("empty", null), Is.EqualTo(""));
        Assert.That(GoParityTemplates.GenEmptyTemplate(), Is.EqualTo(""));
    }

    // --- 8. Low-hanging fruit features: else if, else with, range..else, break/continue, built-ins, string escapes ---

    [Test]
    public void ElseIfAndElseWithChainsMatch()
    {
        AssertParity(GoParityTemplates.ElseIfChain, new ParityFuncModel { Count = 0 }, GoParityTemplates.GenElseIfChain, "zero-or-neg");
        AssertParity(GoParityTemplates.ElseIfChain, new ParityFuncModel { Count = 1 }, GoParityTemplates.GenElseIfChain, "one");
        AssertParity(GoParityTemplates.ElseIfChain, new ParityFuncModel { Count = 2 }, GoParityTemplates.GenElseIfChain, "two");
        AssertParity(GoParityTemplates.ElseIfChain, new ParityFuncModel { Count = 9 }, GoParityTemplates.GenElseIfChain, "many");

        AssertParity(GoParityTemplates.ElseIfTrim, new ParityPair { A = "1", B = "2" }, GoParityTemplates.GenElseIfTrim, "A:1");
        AssertParity(GoParityTemplates.ElseIfTrim, new ParityPair { A = "", B = "2" }, GoParityTemplates.GenElseIfTrim, "B:2");
        AssertParity(GoParityTemplates.ElseIfTrim, new ParityPair { A = "", B = "" }, GoParityTemplates.GenElseIfTrim, "NONE");

        AssertParity(
            GoParityTemplates.ElseWithChain,
            new ParityWithChain { Outer = "O", Inner = new ParityWithInner { Mid = "M" } },
            GoParityTemplates.GenElseWithChain,
            "out=O|in=M|after=O");
        AssertParity(
            GoParityTemplates.ElseWithChain,
            new ParityWithChain { Outer = "O", Inner = null },
            GoParityTemplates.GenElseWithChain,
            "out=O|fallback=O|after=O");
        AssertParity(
            GoParityTemplates.ElseWithChain,
            new ParityWithChain { Outer = "", Inner = null },
            GoParityTemplates.GenElseWithChain,
            "out=|empty|after=");
    }

    [Test]
    public void RangeWithElseMatchesOnNonEmptyEmptyAndNull()
    {
        AssertParity(
            GoParityTemplates.RangeWithElse,
            new ParityRangeModel { Groups = new List<ParityRangeGroup> { new() { Name = "G1" }, new() { Name = "G2" } }, Ints = new[] { 1, 2 } },
            GoParityTemplates.GenRangeWithElse,
            "[G1][G2]");

        AssertParity(
            GoParityTemplates.RangeWithElse,
            new ParityRangeModel { Groups = new List<ParityRangeGroup>(), Ints = new[] { 1, 2, 3 } },
            GoParityTemplates.GenRangeWithElse,
            "EMPTY:3");

        AssertParity(
            GoParityTemplates.RangeWithElse,
            new ParityRangeModel { Groups = null, Ints = new[] { 1 } },
            GoParityTemplates.GenRangeWithElse,
            "EMPTY:1");
    }

    [Test]
    public void RangeBreakAndContinueMatchIncludingDisposal()
    {
        AssertParity(
            GoParityTemplates.RangeBreakContinue,
            new ParityRangeModel { Ints = new[] { 1, 2, 3, 4, 5 } },
            GoParityTemplates.GenRangeBreakContinue,
            "[1][3]");

        AssertParity(
            GoParityTemplates.NestedRangeBreakInnerOnly,
            new ParityRangeModel
            {
                Groups = new List<ParityRangeGroup>
                {
                    new() { Name = "A", Numbers = new List<int> { 1, 0, 2 } },
                    new() { Name = "B", Numbers = new List<int> { 3, 4 } }
                }
            },
            GoParityTemplates.GenNestedRangeBreakInnerOnly,
            "A:1,;B:3,4,;");

        // Early break must still dispose lazy enumerators in both engines!
        var trackedRt = new ParityTrackedEnumerable("a", "b", "stop", "never");
        var trackedGen = new ParityTrackedEnumerable("a", "b", "stop", "never");
        var rt = new Template();
        rt.Parse("main", GoParityTemplates.RangeBreakDisposesLazy);

        Assert.That(rt.ExecuteTemplate("main", new ParityRangeModel { Lazy = trackedRt }), Is.EqualTo("[a][b]"));
        Assert.That(GoParityTemplates.GenRangeBreakDisposesLazy(new ParityRangeModel { Lazy = trackedGen }), Is.EqualTo("[a][b]"));
        Assert.That(trackedRt.DisposedCount, Is.EqualTo(1));
        Assert.That(trackedGen.DisposedCount, Is.EqualTo(1));
    }

    [Test]
    public void BuiltinFunctionsEqNeComparisonsAndOrNotLenMatch()
    {
        static IEnumerable<int> YieldThree() { yield return 10; yield return 20; yield return 30; }

        var model = new ParityTruthinessModel
        {
            IntVal = 5,
            DoubleVal = 2.5,
            StringVal = "ok",
            BoolVal = false,
            ObjVal = null,
            ArrayVal = new[] { 1, 2 },
            ListVal = new List<string> { "a", "b", "c", "d" },
            DictVal = new Dictionary<string, int> { ["x"] = 1 },
            EnumerableVal = YieldThree(),
            RawVal = new RawHtml("hello")
        };

        AssertParity(
            GoParityTemplates.BuiltinComparisons,
            model,
            GoParityTemplates.GenBuiltinComparisons,
            "eq2=True|eq3=True|eqMix=True|eqStr=True|eqNil=True|ne=True|lt=True|le=True|gt=True|ge=True|notF=True|notT=False");

        AssertParity(
            GoParityTemplates.BuiltinAndOrLen,
            new ParityPair { A = "first", B = "second" },
            GoParityTemplates.GenBuiltinAndOrLen,
            "and=second|or=first|ifAnd=Y|ifOr=Y|lenA=5");

        AssertParity(
            GoParityTemplates.BuiltinAndOrLen,
            new ParityPair { A = "", B = "second" },
            GoParityTemplates.GenBuiltinAndOrLen,
            "and=|or=second|ifAnd=N|ifOr=Y|lenA=0");

        AssertParity(
            GoParityTemplates.BuiltinAndOrLen,
            new ParityPair { A = "", B = "" },
            GoParityTemplates.GenBuiltinAndOrLen,
            "and=|or=fallback|ifAnd=N|ifOr=N|lenA=0");

        AssertParity(
            GoParityTemplates.BuiltinLenTypes,
            model,
            GoParityTemplates.GenBuiltinLenTypes,
            "str=2|arr=2|list=4|dict=1|enum=3|raw=5|nil=0");
    }

    [Test]
    public void StringEscapeSequencesInActionsMatch()
    {
        AssertParity(
            GoParityTemplates.StringEscapesInAction,
            new ParityPair { A = "a\"b\\c\nd\te", B = "" },
            GoParityTemplates.GenStringEscapesInAction,
            "eq=MATCH|out=quote:\"ok\"\t\\done");
    }

    // --- 9. Error / Diagnostic Parity Matrix ---

    private static IEnumerable<TestCaseData> InvalidSyntaxCases()
    {
        yield return new TestCaseData("{{if .}}unclosed").SetName("UnclosedIf");
        yield return new TestCaseData("{{range .}}unclosed").SetName("UnclosedRange");
        yield return new TestCaseData("{{with .}}unclosed").SetName("UnclosedWith");
        yield return new TestCaseData("{{define \"x\"}}unclosed").SetName("UnclosedDefine");
        yield return new TestCaseData("{{block \"x\" .}}unclosed").SetName("UnclosedBlock");
        yield return new TestCaseData("{{end}}").SetName("StrayEndAtRoot");
        yield return new TestCaseData("{{else}}").SetName("StrayElseAtRoot");
        yield return new TestCaseData("{{if .}}a{{else}}b{{else}}c{{end}}").SetName("DuplicateElse");
        yield return new TestCaseData("{{define \"x\"}}a{{else}}b{{end}}").SetName("ElseInDefine");
        yield return new TestCaseData("{{range .}}a{{else if .}}b{{end}}").SetName("ElseIfInRange");
        yield return new TestCaseData("{{if .}}a{{else with .}}b{{end}}").SetName("ElseWithInIf");
        yield return new TestCaseData("{{break}}").SetName("BreakOutsideRange");
        yield return new TestCaseData("{{continue}}").SetName("ContinueOutsideRange");
        yield return new TestCaseData("{{range .}}a{{else}}{{break}}{{end}}").SetName("BreakInsideRangeElse");
        yield return new TestCaseData("{{range .}}{{define \"inner\"}}{{break}}{{end}}{{end}}").SetName("BreakInsideNestedDefine");
        yield return new TestCaseData("{{.A..B}}").SetName("DoubleDotPath");
        yield return new TestCaseData("{{.A[-1]}}").SetName("NegativeIndex");
        yield return new TestCaseData("{{.A[x]}}").SetName("NonNumericIndex");
        yield return new TestCaseData("{{.A B}}").SetName("SpaceInPath");
        yield return new TestCaseData("{{.A-B}}").SetName("DashInPath");
        yield return new TestCaseData("hello {{.A").SetName("UnterminatedAction");
        yield return new TestCaseData("{{template \"unterminated}}").SetName("UnterminatedString");
        yield return new TestCaseData("{{/* unterminated comment}}").SetName("UnterminatedComment");
    }

    private static ImmutableArray<Diagnostic> RunGeneratorOnInline(string templateText, string modelType = "ParityPair")
    {
        var escaped = SymbolDisplay.FormatLiteral(templateText, quote: true);
        var source = $$"""
            using GosharpTemplate;
            using GosharpTemplate.Tests;
            public static partial class ParityDiagViews
            {
                [GoTemplate(Inline = {{escaped}})]
                public static partial string Render({{modelType}} model);
            }
            """;

        var tree = CSharpSyntaxTree.ParseText(source);
        var refs = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Template).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(ParityPair).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(StringBuilder).Assembly.Location),
        };
        var runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        foreach (var asmName in new[] { "System.Runtime.dll", "netstandard.dll", "System.Collections.dll" })
        {
            var path = Path.Combine(runtimeDir, asmName);
            if (File.Exists(path))
                refs.Add(MetadataReference.CreateFromFile(path));
        }

        var compilation = CSharpCompilation.Create(
            "ParityDiagTest",
            new[] { tree },
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new GoTemplateGenerator());
        driver = driver.RunGenerators(compilation);
        return driver.GetRunResult().Diagnostics;
    }

    [TestCaseSource(nameof(InvalidSyntaxCases))]
    public void InvalidSyntaxFailsInBothRuntimeAndGenerator(string invalidTemplate)
    {
        var rt = new Template();
        Assert.Throws<TemplateParseException>(() => rt.Parse("bad", invalidTemplate),
            $"Runtime did not throw TemplateParseException for: {invalidTemplate}");

        var diagnostics = RunGeneratorOnInline(invalidTemplate);
        Assert.That(diagnostics.Select(d => d.Id), Contains.Item("GST002"),
            $"Generator did not emit GST002 for: {invalidTemplate}");
    }

    [Test]
    public void MissingTemplateAndMemberAndNonEnumerableFailInBothEngines()
    {
        // Missing template target
        var rt1 = new Template();
        rt1.Parse("main", "{{template \"doesNotExist\" .}}");
        Assert.Throws<TemplateExecutionException>(() => rt1.ExecuteTemplate("main", new ParityPair()));
        Assert.That(RunGeneratorOnInline("{{template \"doesNotExist\" .}}").Select(d => d.Id), Contains.Item("GST003"));

        // Missing member
        var rt2 = new Template();
        rt2.Parse("main", "{{.NoSuchField}}");
        Assert.Throws<TemplateExecutionException>(() => rt2.ExecuteTemplate("main", new ParityPair()));
        Assert.That(RunGeneratorOnInline("{{.NoSuchField}}").Select(d => d.Id), Contains.Item("GST004"));

        // Non-enumerable range
        var rt3 = new Template();
        rt3.Parse("main", "{{range .}}{{.}}{{end}}");
        Assert.Throws<TemplateExecutionException>(() => rt3.ExecuteTemplate("main", 123));
        Assert.That(RunGeneratorOnInline("{{range .}}{{.}}{{end}}", modelType: "int").Select(d => d.Id), Contains.Item("GST005"));
    }
}
