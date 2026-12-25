using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using GosharpTemplate;
using GosharpTemplate.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace GosharpTemplate.Tests;

public sealed record GenCustomer(string Name, string Address, string City, string Zip, string EMail, string Phone);

public sealed record GenTableItem(int Id, string Name, bool Valid, string Description, int Count, double Price, GenCustomer Customer);

public sealed record GenPageModel(string Title, string Body);

public sealed record GenPerson(string Name, int Age, string? Nickname, GenAddress? Address, int[] Scores, List<string> Tags);

public sealed record GenAddress(string City, int? Floor);

public sealed record GenDualContainer(GenPerson Primary, GenAddress Secondary);

public sealed class GenRecNode
{
    public string Name { get; set; } = "";
    public GenRecNode? Next { get; set; }
}

public static partial class GeneratedTemplates
{
    private static string Upper(string s) => s.ToUpperInvariant();
    private static int Add(int a, int b) => a + b;
    private static bool IsAdult(int age) => age >= 18;
    private static string Tag() => "v2";

    [GoTemplate("List.html", Entry = "table")]
    public static partial string RenderTable(List<GenTableItem> items);

    [GoTemplate("List.html", Entry = "table")]
    public static partial void RenderTable(List<GenTableItem> items, StringBuilder output);

    [GoTemplate("List.html", Entry = "table")]
    public static partial void RenderTable(List<GenTableItem> items, TextWriter writer);

    [GoTemplate("base.html", "content.html", Entry = "base.html", AutoEscapeHtml = true)]
    public static partial string RenderPage(GenPageModel model);

    [GoTemplate("base.html", Entry = "base.html")]
    public static partial string RenderDefaultPage(GenPageModel model);

    [GoTemplate(
        Inline = "Name={{.Name}};Age={{.Age}};Nick={{.Nickname}};City={{.Address.City}};Floor={{.Address.Floor}};Score0={{.Scores[0]}};Tag1={{.Tags[1]}}",
        AutoEscapeHtml = true)]
    public static partial string RenderPerson(GenPerson person);

    [GoTemplate(
        Inline = "{{if .Age}}hasAge{{else}}noAge{{end}}|{{with .Nickname}}nick={{.}}{{else}}noNick{{end}}|{{with .DoesNotExist}}bad{{else}}missingOk:{{.Name}}{{end}}|{{range .Tags}}[{{.}}]{{end}}")]
    public static partial string RenderControlFlow(GenPerson person);

    [GoTemplate(
        Inline = "{{define \"show\"}}({{.}}){{end}}{{template \"show\" .Primary.Name}}-{{template \"show\" .Primary.Age}}-{{template \"show\" .Secondary.City}}-{{template \"show\"}}")]
    public static partial string RenderPolymorphicTemplateCalls(GenDualContainer container);

    [GoTemplate(
        Inline = "{{Tag}}|{{Upper .Name}}|{{Add .Age 10}}|{{if IsAdult .Age}}adult{{else}}minor{{end}}")]
    public static partial string RenderWithHelperFuncs(GenPerson person);

    [GoTemplate(
        Inline = "{{.Safe}}|{{.Unsafe}}|{{.Ch}}",
        AutoEscapeHtml = true)]
    public static partial string RenderEscaping(GenEscapeModel model);

    [GoTemplate(
        Inline = "{{.A}}|{{.B}}|{{.Zero}}|{{.Missing}}")]
    public static partial string RenderDictionary(Dictionary<string, int> data);

    [GoTemplate(
        Inline = "{{define \"walk\"}}{{.Name}}{{if .Next}}->{{template \"walk\" .Next}}{{end}}{{end}}{{template \"walk\" .}}",
        MaxExecutionDepth = 5)]
    public static partial string RenderRecursive(GenRecNode node);
}

public sealed record GenEscapeModel(RawHtml Safe, string Unsafe, char Ch);

[TestFixture]
public class GeneratorTests
{
    private static List<GenTableItem> CreateItems(int n)
    {
        var rng = new Random(42);
        var items = new List<GenTableItem>(n);
        for (var i = 1; i <= n; i++)
        {
            items.Add(new GenTableItem(
                i,
                $"Item{i}",
                i % 2 == 0,
                $"Description {i}",
                i % 100,
                rng.NextDouble() * 1000.0,
                new GenCustomer($"Customer {i}", $"Customer Street {i}", $"City{i}", $"{i}", $"Cust.omer{i}@email.com", $"{i}")));
        }
        return items;
    }

    [Test]
    public void GeneratedListHtmlMatchesRuntimeEngineBitForBit()
    {
        var items = CreateItems(50);

        var runtime = new Template();
        runtime.ParseFiles(Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "perf", "List.html")));
        var expected = runtime.ExecuteTemplate("table", items);

        Assert.That(GeneratedTemplates.RenderTable(items), Is.EqualTo(expected));

        var sb = new StringBuilder();
        GeneratedTemplates.RenderTable(items, sb);
        Assert.That(sb.ToString(), Is.EqualTo(expected));

        using var sw = new StringWriter();
        GeneratedTemplates.RenderTable(items, sw);
        Assert.That(sw.ToString(), Is.EqualTo(expected));
    }

    [Test]
    public void GeneratedStreamingTextWriterAllocatesZeroBytes()
    {
        var items = CreateItems(500);

        // Warm up JIT
        GeneratedTemplates.RenderTable(items, TextWriter.Null);

        var before = GC.GetAllocatedBytesForCurrentThread();
        GeneratedTemplates.RenderTable(items, TextWriter.Null);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.That(allocated, Is.EqualTo(0), $"Expected 0 B allocated, got {allocated} B");
    }

    [Test]
    public void MultiFileBlockDefineOverrideAndAutoEscapeWork()
    {
        var page = new GenPageModel("A & B", "<script>alert(1)</script>");

        var overridden = GeneratedTemplates.RenderPage(page);
        Assert.That(overridden, Is.EqualTo(
            "<!DOCTYPE html><html><head><title>A &amp; B</title></head><body><p>&lt;script&gt;alert(1)&lt;/script&gt;</p></body></html>"));

        var defaultPage = GeneratedTemplates.RenderDefaultPage(page);
        Assert.That(defaultPage, Is.EqualTo(
            "<!DOCTYPE html><html><head><title>Default Title</title></head><body>Default Body</body></html>"));
    }

    [Test]
    public void PathsNullPropagationIndexersAndEscapingWork()
    {
        var p1 = new GenPerson("Ada & Bob", 36, "A", new GenAddress("Oslo", 4), new[] { 10, 20 }, new List<string> { "x", "y" });
        Assert.That(
            GeneratedTemplates.RenderPerson(p1),
            Is.EqualTo("Name=Ada &amp; Bob;Age=36;Nick=A;City=Oslo;Floor=4;Score0=10;Tag1=y"));

        // Intermediate null Address propagates cleanly without NRE
        var p2 = new GenPerson("Linus", 55, null, null, new[] { 99 }, new List<string> { "a", "b" });
        Assert.That(
            GeneratedTemplates.RenderPerson(p2),
            Is.EqualTo("Name=Linus;Age=55;Nick=;City=;Floor=;Score0=99;Tag1=b"));

        // Out-of-range indexer throws TemplateExecutionException
        var p3 = new GenPerson("Bad", 1, null, null, Array.Empty<int>(), new List<string> { "only-one" });
        Assert.Throws<TemplateExecutionException>(() => GeneratedTemplates.RenderPerson(p3));
    }

    [Test]
    public void ControlFlowIfWithMissingMemberAndRangeWork()
    {
        var p1 = new GenPerson("Ada", 30, "Ace", null, Array.Empty<int>(), new List<string> { "a", "b" });
        Assert.That(
            GeneratedTemplates.RenderControlFlow(p1),
            Is.EqualTo("hasAge|nick=Ace|missingOk:Ada|[a][b]"));

        var p2 = new GenPerson("Zero", 0, "", null, Array.Empty<int>(), new List<string>());
        Assert.That(
            GeneratedTemplates.RenderControlFlow(p2),
            Is.EqualTo("noAge|noNick|missingOk:Zero|"));
    }

    [Test]
    public void MonomorphizedTemplateCallsWithMultipleTypesWork()
    {
        var container = new GenDualContainer(
            new GenPerson("Ada", 36, null, null, Array.Empty<int>(), new List<string>()),
            new GenAddress("Bergen", 2));

        Assert.That(
            GeneratedTemplates.RenderPolymorphicTemplateCalls(container),
            Is.EqualTo("(Ada)-(36)-(Bergen)-()"));
    }

    [Test]
    public void StaticHelperFunctionsWorkWithoutReflectionOrBoxing()
    {
        var adult = new GenPerson("ada", 25, null, null, Array.Empty<int>(), new List<string>());
        Assert.That(GeneratedTemplates.RenderWithHelperFuncs(adult), Is.EqualTo("v2|ADA|35|adult"));

        var minor = new GenPerson("bob", 12, null, null, Array.Empty<int>(), new List<string>());
        Assert.That(GeneratedTemplates.RenderWithHelperFuncs(minor), Is.EqualTo("v2|BOB|22|minor"));
    }

    [Test]
    public void RawHtmlAndCharEscapingWork()
    {
        var model = new GenEscapeModel(new RawHtml("<b>ok</b>"), "<i>no</i>", '<');
        Assert.That(GeneratedTemplates.RenderEscaping(model), Is.EqualTo("<b>ok</b>|&lt;i&gt;no&lt;/i&gt;|&lt;"));
    }

    [Test]
    public void StronglyTypedDictionaryWorksWithoutReflection()
    {
        var dict = new Dictionary<string, int> { ["A"] = 7, ["B"] = 42, ["Zero"] = 0 };
        Assert.That(GeneratedTemplates.RenderDictionary(dict), Is.EqualTo("7|42|0|"));
    }

    [Test]
    public void RecursiveTemplateEnforcesMaxExecutionDepth()
    {
        var a = new GenRecNode { Name = "A" };
        var b = new GenRecNode { Name = "B" };
        a.Next = b;
        Assert.That(GeneratedTemplates.RenderRecursive(a), Is.EqualTo("A->B"));

        // Cycle triggers MaxExecutionDepth = 5
        b.Next = a;
        var ex = Assert.Throws<TemplateExecutionException>(() => GeneratedTemplates.RenderRecursive(a));
        Assert.That(ex!.Message, Does.Contain("Maximum template execution depth"));
    }

#if DEBUG
    [Test]
    public void DevHotReloadPicksUpDiskEditsWithoutRebuilding()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "gosharp_hotreload_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var basePath = Path.Combine(tempDir, "base.html");
            var contentPath = Path.Combine(tempDir, "content.html");
            File.WriteAllText(basePath, "HOT1:{{block \"title\" .}}def{{end}}:{{block \"body\" .}}def{{end}}");
            File.WriteAllText(contentPath, "{{define \"title\"}}{{.Title}}{{end}}{{define \"body\"}}{{.Body}}{{end}}");

            TemplateHotReload.ClearCache();
            TemplateHotReload.BaseDirectory = tempDir;
            TemplateHotReload.Enabled = true;

            var model = new GenPageModel("T", "B");
            Assert.That(GeneratedTemplates.RenderPage(model), Is.EqualTo("HOT1:T:B"));

            // Edit HTML file on disk (advance mtime explicitly to avoid filesystem timestamp granularity)
            File.WriteAllText(basePath, "HOT2:{{block \"title\" .}}def{{end}}!{{block \"body\" .}}def{{end}}");
            File.SetLastWriteTimeUtc(basePath, DateTime.UtcNow.AddSeconds(2));

            Assert.That(GeneratedTemplates.RenderPage(model), Is.EqualTo("HOT2:T!B"));

            // Disabling hot-reload immediately returns to the compiled generated C# path
            TemplateHotReload.Enabled = false;
            Assert.That(GeneratedTemplates.RenderPage(model), Is.EqualTo(
                "<!DOCTYPE html><html><head><title>T</title></head><body><p>B</p></body></html>"));
        }
        finally
        {
            TemplateHotReload.Enabled = false;
            TemplateHotReload.BaseDirectory = null;
            TemplateHotReload.ClearCache();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
#endif

    // --- Roslyn CSharpGeneratorDriver compile-time diagnostic tests ---

    private static ImmutableArray<Diagnostic> RunGenerator(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var refs = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Template).Assembly.Location),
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
            "GeneratorDiagnosticTest",
            new[] { tree },
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new GoTemplateGenerator());
        driver = driver.RunGenerators(compilation);
        return driver.GetRunResult().Diagnostics;
    }

    [Test]
    public void GeneratorReportsDiagnosticForMemberTypoAtCompileTime()
    {
        var diagnostics = RunGenerator("""
            using GosharpTemplate;
            public class User { public string Name { get; set; } = ""; }
            public static partial class Views
            {
                [GoTemplate(Inline = "Hello {{.Nmae}}")]
                public static partial string Render(User user);
            }
            """);

        Assert.That(diagnostics.Select(d => d.Id), Contains.Item("GST004"));
    }

    [Test]
    public void GeneratorReportsDiagnosticForSyntaxErrorAtCompileTime()
    {
        var diagnostics = RunGenerator("""
            using GosharpTemplate;
            public static partial class Views
            {
                [GoTemplate(Inline = "{{if .}}unclosed")]
                public static partial string Render(bool flag);
            }
            """);

        Assert.That(diagnostics.Select(d => d.Id), Contains.Item("GST002"));
    }

    [Test]
    public void GeneratorReportsDiagnosticForNonEnumerableRangeAtCompileTime()
    {
        var diagnostics = RunGenerator("""
            using GosharpTemplate;
            public static partial class Views
            {
                [GoTemplate(Inline = "{{range .}}{{.}}{{end}}")]
                public static partial string Render(int count);
            }
            """);

        Assert.That(diagnostics.Select(d => d.Id), Contains.Item("GST005"));
    }

    [Test]
    public void GeneratorReportsDiagnosticForMissingTemplateFileAndMissingFunction()
    {
        var missingFile = RunGenerator("""
            using GosharpTemplate;
            public static partial class Views
            {
                [GoTemplate("does-not-exist.html")]
                public static partial string Render(string s);
            }
            """);
        Assert.That(missingFile.Select(d => d.Id), Contains.Item("GST001"));

        var missingFunc = RunGenerator("""
            using GosharpTemplate;
            public static partial class Views
            {
                [GoTemplate(Inline = "{{Nope .}}")]
                public static partial string Render(string s);
            }
            """);
        Assert.That(missingFunc.Select(d => d.Id), Contains.Item("GST007"));
    }
}
