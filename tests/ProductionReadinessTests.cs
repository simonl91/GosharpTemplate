using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Dynamic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GosharpTemplate.Tests;

public class ProductionReadinessTests
{
    private sealed class Address
    {
        public string? Street { get; set; }
        public string[]? Lines { get; set; }
    }

    private sealed class Customer
    {
        public string? Name { get; set; }
        public Address? Address { get; set; }
        public DateTime? CreatedAt { get; set; }
    }

    private sealed class Order
    {
        public Customer[]? Customers { get; set; }
    }

    private class BaseItem
    {
        public object Value => "base";
    }

    private sealed class DerivedItem : BaseItem
    {
        public new string Value => "derived";
    }

    private sealed class TrackingEnumerable : IEnumerable<string>
    {
        private readonly string[] items;
        private readonly Action<int>? onYield;
        public int DisposeCount { get; private set; }
        public int YieldedCount { get; private set; }

        public TrackingEnumerable(string[] items, Action<int>? onYield = null)
        {
            this.items = items;
            this.onYield = onYield;
        }

        public IEnumerator<string> GetEnumerator() => new TrackingEnumerator(this);
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private sealed class TrackingEnumerator : IEnumerator<string>
        {
            private readonly TrackingEnumerable owner;
            private int index = -1;

            public TrackingEnumerator(TrackingEnumerable owner) => this.owner = owner;

            public string Current => owner.items[index];
            object IEnumerator.Current => Current;

            public bool MoveNext()
            {
                index++;
                if (index >= owner.items.Length)
                    return false;
                owner.YieldedCount++;
                owner.onYield?.Invoke(index);
                return true;
            }

            public void Reset() => index = -1;
            public void Dispose() => owner.DisposeCount++;
        }
    }

    // --- P0-1: Recursion and nesting depth limits ---

    [Test]
    public void DirectTemplateRecursionThrowsTemplateExecutionException()
    {
        var template = new Template(new TemplateOptions { MaxExecutionDepth = 20 });
        template.Parse("root", @"{{define ""a""}}{{template ""a"" .}}{{end}}{{template ""a"" .}}");

        var ex = Assert.Throws<TemplateExecutionException>(() => template.ExecuteTemplate("root", null!));
        Assert.That(ex!.Message, Does.Contain("execution depth"));
        Assert.That(ex.TemplateName, Is.EqualTo("a"));
    }

    [Test]
    public void MutualTemplateRecursionThrowsTemplateExecutionException()
    {
        var template = new Template(new TemplateOptions { MaxExecutionDepth = 20 });
        template.Parse("root",
            @"{{define ""a""}}{{template ""b"" .}}{{end}}{{define ""b""}}{{template ""a"" .}}{{end}}{{template ""a"" .}}");

        Assert.That(() => template.ExecuteTemplate("root", null!),
            Throws.TypeOf<TemplateExecutionException>().With.Message.Contains("execution depth"));
    }

    [Test]
    public void BlockSelfRecursionThrowsTemplateExecutionException()
    {
        var template = new Template(new TemplateOptions { MaxExecutionDepth = 15 });
        template.Parse("root", @"{{block ""loop"" .}}{{template ""loop"" .}}{{end}}");

        Assert.That(() => template.ExecuteTemplate("root", null!),
            Throws.TypeOf<TemplateExecutionException>().With.Message.Contains("execution depth"));
    }

    [Test]
    public void SequentialTemplateCallsInRangeDoNotHitExecutionDepthLimit()
    {
        var template = new Template(new TemplateOptions { MaxExecutionDepth = 3 });
        template.Parse("root", @"{{define ""item""}}[{{.}}]{{end}}{{range .}}{{template ""item"" .}}{{end}}");

        var items = Enumerable.Range(1, 50).ToArray();
        var result = template.ExecuteTemplate("root", items);

        Assert.That(result, Is.EqualTo(string.Concat(items.Select(i => $"[{i}]"))));
    }

    [Test]
    public void DeepParseNestingThrowsTemplateParseException()
    {
        var template = new Template(new TemplateOptions { MaxParseDepth = 5 });
        var open = string.Concat(Enumerable.Repeat("{{if .}}", 6));
        var close = string.Concat(Enumerable.Repeat("{{end}}", 6));

        var ex = Assert.Throws<TemplateParseException>(() => template.Parse("deep", open + "x" + close));
        Assert.That(ex!.Message, Does.Contain("nesting depth"));
        Assert.That(ex.TemplateName, Is.EqualTo("deep"));
    }

    [Test]
    public void ParseNestingAtExactLimitSucceeds()
    {
        var template = new Template(new TemplateOptions { MaxParseDepth = 5 });
        var open = string.Concat(Enumerable.Repeat("{{if .}}", 5));
        var close = string.Concat(Enumerable.Repeat("{{end}}", 5));

        template.Parse("ok", open + "x" + close);
        Assert.That(template.ExecuteTemplate("ok", true), Is.EqualTo("x"));
    }

    [Test]
    public void InvalidOptionsThrowArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Template(new TemplateOptions { MaxParseDepth = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Template(new TemplateOptions { MaxParseDepth = -1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Template(new TemplateOptions { MaxExecutionDepth = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Template(new TemplateOptions { MaxExecutionDepth = -5 }));
    }

    [Test]
    public void MutatingOptionsAfterConstructionDoesNotAffectTemplate()
    {
        var options = new TemplateOptions { AutoEscapeHtml = true, MaxParseDepth = 2, MaxExecutionDepth = 5 };
        var template = new Template(options);
        options.AutoEscapeHtml = false;
        options.MaxParseDepth = 100;
        options.MaxExecutionDepth = 100;

        template.Parse("root", "{{.}}");
        Assert.That(template.ExecuteTemplate("root", "<b>x</b>"), Is.EqualTo("&lt;b&gt;x&lt;/b&gt;"));
        Assert.Throws<TemplateParseException>(() =>
            template.Parse("deep", "{{if .}}{{if .}}{{if .}}x{{end}}{{end}}{{end}}"));
    }

    // --- P0-2: Atomic Parse and ParseFiles rollback ---

    [Test]
    public void FailedParseDoesNotLeavePartialDefinesOrOverrideExistingTemplates()
    {
        var template = new Template();
        template.Parse("base", @"{{define ""greeting""}}hello{{end}}");

        Assert.Throws<TemplateParseException>(() =>
            template.Parse("broken", @"{{define ""leaked""}}oops{{end}}{{define ""greeting""}}corrupted{{end}}{{if .X}}unclosed"));

        Assert.That(template.ExecuteTemplate("greeting", null!), Is.EqualTo("hello"));
        Assert.Throws<TemplateExecutionException>(() => template.ExecuteTemplate("leaked", null!));
        Assert.Throws<TemplateExecutionException>(() => template.ExecuteTemplate("broken", null!));
    }

    [Test]
    public void FailedParseFilesRollsBackEarlierFilesInBatch()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "gosharp_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var goodFile = Path.Combine(tempDir, "good.html");
            var badFile = Path.Combine(tempDir, "bad.html");
            File.WriteAllText(goodFile, @"{{define ""fromGood""}}ok{{end}}");
            File.WriteAllText(badFile, @"{{if .X}}missing end");

            var template = new Template();
            Assert.Throws<TemplateParseException>(() => template.ParseFiles(goodFile, badFile));

            Assert.Throws<TemplateExecutionException>(() => template.ExecuteTemplate("fromGood", null!));
            Assert.Throws<TemplateExecutionException>(() => template.ExecuteTemplate("good.html", null!));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    // --- P0-3: Block overriding and template redefinition ---

    [Test]
    public void DefineOverridesBlockInBaseTemplate()
    {
        var template = new Template();
        template.Parse("base", @"<head>{{block ""title"" .}}<title>Default: {{.Name}}</title>{{end}}</head>");
        Assert.That(template.ExecuteTemplate("base", new { Name = "Home" }),
            Is.EqualTo("<head><title>Default: Home</title></head>"));

        template.Parse("page", @"{{define ""title""}}<title>Custom: {{.Name}}</title>{{end}}");
        Assert.That(template.ExecuteTemplate("base", new { Name = "Home" }),
            Is.EqualTo("<head><title>Custom: Home</title></head>"));
        Assert.That(template.ExecuteTemplate("title", new { Name = "Home" }),
            Is.EqualTo("<title>Custom: Home</title>"));
    }

    [Test]
    public void LaterDefineOverridesEarlierDefine()
    {
        var template = new Template();
        template.Parse("v1", @"{{define ""header""}}v1{{end}}{{template ""header"" .}}");
        template.Parse("v2", @"{{define ""header""}}v2{{end}}");

        Assert.That(template.ExecuteTemplate("v1", null!), Is.EqualTo("v2"));
        Assert.That(template.ExecuteTemplate("header", null!), Is.EqualTo("v2"));
    }

    [Test]
    public void ReparsingRootTemplateReplacesPreviousRoot()
    {
        var template = new Template();
        template.Parse("page", "first");
        template.Parse("page", "second");

        Assert.That(template.ExecuteTemplate("page", null!), Is.EqualTo("second"));
    }

    // --- P0-4: Null-safe nested property paths ---

    [Test]
    public void NullIntermediatePropertyDoesNotThrowNullReferenceException()
    {
        var template = new Template();
        template.Parse("expr", "[{{.Address.Street}}]");
        template.Parse("if", "{{if .Address.Street}}yes{{else}}no{{end}}");
        template.Parse("with", "{{with .Address.Street}}[{{.}}]{{else}}none{{end}}");
        template.Parse("range", "{{range .Address.Lines}}[{{.}}]{{end}}");

        var customerWithoutAddress = new Customer { Name = "Alice", Address = null };
        var customerWithAddress = new Customer
        {
            Name = "Bob",
            Address = new Address { Street = "Main St", Lines = ["L1", "L2"] }
        };

        Assert.That(template.ExecuteTemplate("expr", customerWithoutAddress), Is.EqualTo("[]"));
        Assert.That(template.ExecuteTemplate("if", customerWithoutAddress), Is.EqualTo("no"));
        Assert.That(template.ExecuteTemplate("with", customerWithoutAddress), Is.EqualTo("none"));
        Assert.That(template.ExecuteTemplate("range", customerWithoutAddress), Is.EqualTo(""));

        Assert.That(template.ExecuteTemplate("expr", customerWithAddress), Is.EqualTo("[Main St]"));
        Assert.That(template.ExecuteTemplate("if", customerWithAddress), Is.EqualTo("yes"));
        Assert.That(template.ExecuteTemplate("with", customerWithAddress), Is.EqualTo("[Main St]"));
        Assert.That(template.ExecuteTemplate("range", customerWithAddress), Is.EqualTo("[L1][L2]"));
    }

    [Test]
    public void NullArrayOrNullElementInNestedPathDoesNotThrow()
    {
        var template = new Template();
        template.Parse("root", "[{{.Customers[0].Name}}]");

        Assert.That(template.ExecuteTemplate("root", new Order { Customers = null }), Is.EqualTo("[]"));
        Assert.That(template.ExecuteTemplate("root", new Order { Customers = [null!] }), Is.EqualTo("[]"));
        Assert.That(template.ExecuteTemplate("root", new Order { Customers = [new Customer { Name = "Ada" }] }),
            Is.EqualTo("[Ada]"));
    }

    [Test]
    public void NullableStructIntermediatePropertyAccessWorksSafely()
    {
        var template = new Template();
        template.Parse("root", "[{{.CreatedAt.Year}}]");

        Assert.That(template.ExecuteTemplate("root", new Customer { CreatedAt = null }), Is.EqualTo("[]"));
        Assert.That(template.ExecuteTemplate("root", new Customer { CreatedAt = new DateTime(2026, 5, 1) }),
            Is.EqualTo("[2026]"));
    }

    // --- P0-5: HTML auto-escaping and RawHtml ---

    [Test]
    public void HtmlTemplateEscapesUnsafeCharactersAndPreservesUtf8()
    {
        var template = Template.CreateHtml();
        template.Parse("page", @"<p title=""{{.Attr}}"">{{.Body}}</p>");

        var result = template.ExecuteTemplate("page", new
        {
            Attr = @"a""b'c&d",
            Body = "<script>alert('xss' & \"test\")</script> Oslo øæå"
        });

        Assert.That(result, Is.EqualTo(
            @"<p title=""a&quot;b&#39;c&amp;d"">&lt;script&gt;alert(&#39;xss&#39; &amp; &quot;test&quot;)&lt;/script&gt; Oslo øæå</p>"));
    }

    [Test]
    public void RawHtmlBypassesAutoEscapingAndRespectsTruthiness()
    {
        var template = Template.CreateHtml();
        template.Parse("page", "{{if .Content}}{{.Content}}{{else}}empty{{end}}|{{.Escaped}}");

        var withContent = template.ExecuteTemplate("page", new
        {
            Content = new RawHtml("<strong>bold</strong>"),
            Escaped = "<strong>bold</strong>"
        });
        var withEmpty = template.ExecuteTemplate("page", new
        {
            Content = new RawHtml(""),
            Escaped = "ok"
        });

        Assert.That(withContent, Is.EqualTo("<strong>bold</strong>|&lt;strong&gt;bold&lt;/strong&gt;"));
        Assert.That(withEmpty, Is.EqualTo("empty|ok"));
    }

    [Test]
    public void DefaultTemplateDoesNotEscapeHtml()
    {
        var template = new Template();
        template.Parse("page", "{{.}}");

        Assert.That(template.ExecuteTemplate("page", "<b>hi</b>"), Is.EqualTo("<b>hi</b>"));
    }

    // --- P0-6: Input validation on public API ---

    [Test]
    public void PublicApiRejectsNullAndEmptyArguments()
    {
        var template = new Template();
        template.Parse("ok", "hi");

        Assert.Throws<ArgumentNullException>(() => template.Parse(null!, "hi"));
        Assert.Throws<ArgumentException>(() => template.Parse("", "hi"));
        Assert.Throws<ArgumentNullException>(() => template.Parse("a", null!));

        Assert.Throws<ArgumentNullException>(() => template.ParseFiles(null!));
        Assert.Throws<ArgumentException>(() => template.ParseFiles(""));
        Assert.Throws<ArgumentException>(() => template.ParseFiles((string)null!));
        Assert.Throws<FileNotFoundException>(() => template.ParseFiles("definitely_missing_template_file.html"));

        Assert.Throws<ArgumentNullException>(() => template.ExecuteTemplate(null!, null!));
        Assert.Throws<ArgumentException>(() => template.ExecuteTemplate("", null!));
        Assert.Throws<ArgumentNullException>(() => template.ExecuteTemplate("ok", null!, (TextWriter)null!));
        Assert.Throws<ArgumentNullException>(() => template.ExecuteTemplate("ok", null!, (StringBuilder)null!));

        var errResult = template.ExecuteTemplateErr(null!, null!);
        Assert.That(errResult.Result, Is.Null);
        Assert.That(errResult.Error, Is.Not.Null.And.Not.Empty);
    }

    // --- P1-7: Strict identifier & indexer parsing/compilation ---

    [TestCase("{{.First-Name}}")]
    [TestCase("{{.Foo Bar}}")]
    [TestCase("{{.Foo..Bar}}")]
    [TestCase("{{.Foo.}}")]
    [TestCase("{{.Foo .Bar}}")]
    [TestCase("{{. .}}")]
    [TestCase("{{.Items[x]}}")]
    [TestCase("{{.Items[]}}")]
    [TestCase("{{.Items[0}}")]
    [TestCase("{{.Items]0[}}")]
    [TestCase("{{.Items[0]foo}}")]
    [TestCase("{{.Foo - -}}")]
    [TestCase("{{.Items[-1]}}")]
    public void MalformedIdentifierPathsThrowTemplateParseException(string badTemplate)
    {
        var template = new Template();
        Assert.Throws<TemplateParseException>(() => template.Parse("bad", badTemplate));
    }

    [Test]
    public void KeywordNamesAreAllowedAsPropertyNamesAfterDot()
    {
        var template = new Template();
        template.Parse("kw", "{{.range}}-{{.template}}-{{.end}}-{{.if}}-{{.else}}-{{.with}}-{{.block}}-{{.define}}");

        var data = new
        {
            range = "r",
            template = "t",
            end = "e",
            @if = "i",
            @else = "el",
            with = "w",
            block = "b",
            define = "d"
        };

        Assert.That(template.ExecuteTemplate("kw", data), Is.EqualTo("r-t-e-i-el-w-b-d"));
    }

    [Test]
    public void IndexingSupportsListReadOnlyListArrayListRootAndJaggedArrays()
    {
        var template = new Template();
        template.Parse("list", "{{.Customers[1].Name}}");
        template.Parse("roList", "{{.Items[0]}}");
        template.Parse("arrayList", "{{.Items[1]}}");
        template.Parse("rootIdx", "{{.[1]}}");
        template.Parse("rootObjIdx", "{{.[0].Name}}");
        template.Parse("jagged", "{{.Matrix[1][2]}}");

        var customers = new List<Customer>
        {
            new() { Name = "First" },
            new() { Name = "Second" }
        };
        Assert.That(template.ExecuteTemplate("list", new { Customers = customers }), Is.EqualTo("Second"));

        var ro = new ReadOnlyCollection<string>(["alpha", "beta"]);
        Assert.That(template.ExecuteTemplate("roList", new { Items = ro }), Is.EqualTo("alpha"));

        var al = new ArrayList { "zero", "one" };
        Assert.That(template.ExecuteTemplate("arrayList", new { Items = al }), Is.EqualTo("one"));

        Assert.That(template.ExecuteTemplate("rootIdx", new List<string> { "a", "b", "c" }), Is.EqualTo("b"));
        Assert.That(template.ExecuteTemplate("rootObjIdx", customers), Is.EqualTo("First"));

        var matrix = new[] { new[] { 1, 2, 3 }, new[] { 4, 5, 6 } };
        Assert.That(template.ExecuteTemplate("jagged", new { Matrix = matrix }), Is.EqualTo("6"));
    }

    [Test]
    public void OutOfBoundsIndexThrowsTemplateExecutionExceptionWithContext()
    {
        var template = new Template();
        template.Parse("oob", "{{.Items[5]}}");

        var ex = Assert.Throws<TemplateExecutionException>(() =>
            template.ExecuteTemplate("oob", new { Items = new List<string> { "a", "b" } }));

        Assert.That(ex!.TemplateName, Is.EqualTo("oob"));
        Assert.That(ex.Expression, Is.EqualTo(".Items[5]"));
    }

    [Test]
    public void ShadowedDerivedPropertyResolvesWithoutAmbiguousMatch()
    {
        var template = new Template();
        template.Parse("shadow", "{{.Value}}");

        Assert.That(template.ExecuteTemplate("shadow", new DerivedItem()), Is.EqualTo("derived"));
    }

    // --- P1-8: Culture-invariant formatting ---

    [Test]
    public void FormattingDefaultsToInvariantCultureAndHonorsCustomFormatProvider()
    {
        var originalCulture = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("nb-NO");

            var invariantTemplate = new Template();
            invariantTemplate.Parse("num", "{{.Price}}");
            Assert.That(invariantTemplate.ExecuteTemplate("num", new { Price = 12.5 }), Is.EqualTo("12.5"));

            var localizedTemplate = new Template(new TemplateOptions
            {
                FormatProvider = CultureInfo.GetCultureInfo("nb-NO")
            });
            localizedTemplate.Parse("num", "{{.Price}}");
            Assert.That(localizedTemplate.ExecuteTemplate("num", new { Price = 12.5 }), Is.EqualTo("12,5"));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = originalCulture;
        }
    }

    // --- P1-9: Streaming range & enumerator disposal + negative lookup caching ---

    [Test]
    public void RangeStreamsItemsLazilyAndDisposesEnumerator()
    {
        var template = new Template();
        template.Parse("stream", "{{range .}}[{{.}}]{{end}}");

        using var writer = new StringWriter();
        var observedLengths = new List<int>();
        var seq = new TrackingEnumerable(["a", "b", "c"], _ => observedLengths.Add(writer.GetStringBuilder().Length));

        template.ExecuteTemplate("stream", seq, writer);

        Assert.That(writer.ToString(), Is.EqualTo("[a][b][c]"));
        Assert.That(seq.DisposeCount, Is.EqualTo(1));
        // Item 1 should be fetched only after item 0 ("[a]") was already written
        Assert.That(observedLengths, Is.EqualTo(new[] { 0, 3, 6 }));
    }

    [Test]
    public void RangeDisposesEnumeratorWhenExceptionOccursMidLoop()
    {
        var template = new Template();
        template.Parse("fail", "{{range .}}{{.Missing}}{{end}}");

        var seq = new TrackingEnumerable(["a", "b", "c"]);
        Assert.Throws<TemplateExecutionException>(() => template.ExecuteTemplate("fail", seq));

        Assert.That(seq.DisposeCount, Is.EqualTo(1));
        Assert.That(seq.YieldedCount, Is.EqualTo(1));
    }

    [Test]
    public void NestedRangesPreserveOrder()
    {
        var template = new Template();
        template.Parse("nested", "{{range .}}[{{range .}}{{.}}{{end}}]{{end}}");

        var data = new[] { new[] { 1, 2 }, new[] { 3, 4, 5 } };
        Assert.That(template.ExecuteTemplate("nested", data), Is.EqualTo("[12][345]"));
    }

    [Test]
    public void WithMissingMemberCachesNegativeLookupAcrossManyItems()
    {
        var template = new Template();
        template.Parse("w", "{{range .}}{{with .Missing}}{{.}}{{else}}-{{end}}{{end}}");

        var items = Enumerable.Range(0, 200).Select(i => new { Id = i }).ToArray();
        var result = template.ExecuteTemplate("w", items);
        Assert.That(result, Is.EqualTo(new string('-', 200)));
    }

    // --- P1-10: Structured exception properties & named tuple ---

    [Test]
    public void ParseExceptionReportsTemplateNameLineAndColumn()
    {
        var template = new Template();
        var ex = Assert.Throws<TemplateParseException>(() =>
            template.Parse("myView", "line1\nline2 {{end}}"));

        Assert.That(ex!.TemplateName, Is.EqualTo("myView"));
        Assert.That(ex.Line, Is.EqualTo(2));
        Assert.That(ex.Column, Is.GreaterThan(0));
    }

    [Test]
    public void ExecutionExceptionReportsInnerTemplateNameAndExpression()
    {
        var template = new Template();
        template.Parse("outer", @"{{define ""inner""}}{{.DoesNotExist}}{{end}}{{template ""inner"" .}}");

        var ex = Assert.Throws<TemplateExecutionException>(() =>
            template.ExecuteTemplate("outer", new { Name = "ok" }));

        Assert.That(ex!.TemplateName, Is.EqualTo("inner"));
        Assert.That(ex.Expression, Is.EqualTo(".DoesNotExist"));
    }

    [Test]
    public void ExecuteTemplateErrReturnsNamedTuple()
    {
        var template = new Template();
        template.Parse("ok", "hello {{.}}");

        var success = template.ExecuteTemplateErr("ok", "world");
        Assert.That(success.Result, Is.EqualTo("hello world"));
        Assert.That(success.Error, Is.Null);

        var failure = template.ExecuteTemplateErr("missing", "world");
        Assert.That(failure.Result, Is.Null);
        Assert.That(failure.Error, Does.Contain("missing"));
    }

    // --- P1-11: Thread-safety under concurrent Parse and ExecuteTemplate ---

    [Test]
    public void ConcurrentParseAndExecuteRemainsThreadSafe()
    {
        var template = new Template();
        template.Parse("page", "v0:{{.}}");

        using var cts = new CancellationTokenSource();
        var writerTask = Task.Run(() =>
        {
            for (var i = 1; i <= 200; i++)
            {
                template.Parse("page", $"v{i}:{{{{.}}}}");
                if (i % 10 == 0)
                {
                    try { template.Parse("page", "{{if .}}broken"); } catch (TemplateParseException) { }
                }
            }
            cts.Cancel();
        });

        var readerTasks = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            while (!cts.IsCancellationRequested)
            {
                var output = template.ExecuteTemplate("page", "ok");
                Assert.That(output, Does.Match(@"^v\d+:ok$"));
            }
        })).ToArray();

        Task.WaitAll(readerTasks.Append(writerTask).ToArray());
    }

    // --- P1-12: Streaming output overloads & Dictionary / ExpandoObject support ---

    [Test]
    public void StreamingTextWriterAndStringBuilderOverloadsMatchStringOutput()
    {
        var template = Template.CreateHtml();
        template.Parse("doc", "<h1>{{.Title}}</h1><ul>{{range .Items}}<li>{{.}}</li>{{end}}</ul>");

        var model = new { Title = "A & B", Items = new[] { "<one>", "two" } };
        var expected = template.ExecuteTemplate("doc", model);

        var sb = new StringBuilder();
        template.ExecuteTemplate("doc", model, sb);
        Assert.That(sb.ToString(), Is.EqualTo(expected));

        using var sw = new StringWriter();
        template.ExecuteTemplate("doc", model, sw);
        Assert.That(sw.ToString(), Is.EqualTo(expected));
    }

    [Test]
    public void DictionaryAndExpandoObjectDataAreSupported()
    {
        var template = new Template();
        template.Parse("dict",
            "{{.Title}}|{{.Nested.City}}|{{.Customers[0].Name}}|{{if .Missing}}yes{{else}}no{{end}}|{{with .Missing}}x{{else}}absent{{end}}");

        var dictModel = new Dictionary<string, object?>
        {
            ["Title"] = "Hello",
            ["Nested"] = new Dictionary<string, object?> { ["City"] = "Oslo" },
            ["Customers"] = new List<Customer> { new() { Name = "Ada" } }
        };

        Assert.That(template.ExecuteTemplate("dict", dictModel), Is.EqualTo("Hello|Oslo|Ada|no|absent"));

        // Strongly-typed Dictionary<string, string>, ReadOnlyDictionary, and Hashtable
        template.Parse("kv", "{{.A}}-{{.B}}");
        Assert.That(template.ExecuteTemplate("kv", new Dictionary<string, string> { ["A"] = "1", ["B"] = "2" }),
            Is.EqualTo("1-2"));
        Assert.That(template.ExecuteTemplate("kv",
                new ReadOnlyDictionary<string, int>(new Dictionary<string, int> { ["A"] = 10, ["B"] = 20 })),
            Is.EqualTo("10-20"));
        Assert.That(template.ExecuteTemplate("kv", new Hashtable { ["A"] = "x", ["B"] = "y" }),
            Is.EqualTo("x-y"));

        // ExpandoObject
        dynamic expando = new ExpandoObject();
        expando.Title = "Dyn";
        expando.Nested = new ExpandoObject();
        expando.Nested.City = "Bergen";
        expando.Customers = new[] { new Customer { Name = "Linus" } };

        Assert.That(template.ExecuteTemplate("dict", (object)expando), Is.EqualTo("Dyn|Bergen|Linus|no|absent"));
    }

    // --- Zero-alloc TryFormat & unboxed value writers ---

    private readonly struct CustomPoint
    {
        public int X { get; }
        public int Y { get; }
        public CustomPoint(int x, int y) { X = x; Y = y; }
        public override string ToString() => $"({X},{Y})";
    }

    private sealed class AllPrimitivesModel
    {
        public byte B { get; set; }
        public sbyte SB { get; set; }
        public short S { get; set; }
        public ushort US { get; set; }
        public int I { get; set; }
        public uint UI { get; set; }
        public long L { get; set; }
        public ulong UL { get; set; }
        public float F { get; set; }
        public double D { get; set; }
        public decimal M { get; set; }
        public bool Flag { get; set; }
        public char Ch { get; set; }
        public DateTime Dt { get; set; }
        public DateTimeOffset Dto { get; set; }
        public TimeSpan Ts { get; set; }
        public Guid Id { get; set; }
        public int? NullableInt { get; set; }
        public int? NullInt { get; set; }
        public CustomPoint? NullableStruct { get; set; }
        public CustomPoint? NullStruct { get; set; }
        public RawHtml Raw { get; set; }
    }

    [Test]
    public void AllPrimitivesAndNullablesFormatIdenticallyToToString()
    {
        var dt = new DateTime(2025, 6, 15, 12, 30, 45, DateTimeKind.Utc);
        var dto = new DateTimeOffset(2025, 6, 15, 12, 30, 45, TimeSpan.FromHours(2));
        var ts = new TimeSpan(1, 2, 3, 4);
        var guid = new Guid("12345678-9abc-def0-1234-56789abcdef0");

        var model = new AllPrimitivesModel
        {
            B = 250,
            SB = -42,
            S = -1234,
            US = 54321,
            I = -123456,
            UI = 3000000000u,
            L = -9000000000000L,
            UL = 18000000000000000000UL,
            F = 1.5f,
            D = 3.25,
            M = 99.95m,
            Flag = true,
            Ch = '<',
            Dt = dt,
            Dto = dto,
            Ts = ts,
            Id = guid,
            NullableInt = 77,
            NullInt = null,
            NullableStruct = new CustomPoint(3, 4),
            NullStruct = null,
            Raw = new RawHtml("<b>raw</b>")
        };

        var tplText = "{{.B}}|{{.SB}}|{{.S}}|{{.US}}|{{.I}}|{{.UI}}|{{.L}}|{{.UL}}|{{.F}}|{{.D}}|{{.M}}|{{.Flag}}|{{.Ch}}|{{.Dt}}|{{.Dto}}|{{.Ts}}|{{.Id}}|{{.NullableInt}}|{{.NullInt}}|{{.NullableStruct}}|{{.NullStruct}}|{{.Raw}}";
        var inv = CultureInfo.InvariantCulture;
        var expectedPlain = string.Join("|",
            model.B.ToString(inv),
            model.SB.ToString(inv),
            model.S.ToString(inv),
            model.US.ToString(inv),
            model.I.ToString(inv),
            model.UI.ToString(inv),
            model.L.ToString(inv),
            model.UL.ToString(inv),
            model.F.ToString(inv),
            model.D.ToString(inv),
            model.M.ToString(inv),
            model.Flag.ToString(),
            model.Ch.ToString(),
            model.Dt.ToString(inv),
            model.Dto.ToString(inv),
            model.Ts.ToString(null, inv),
            model.Id.ToString(),
            "77",
            "",
            "(3,4)",
            "",
            "<b>raw</b>");

        var plain = new Template();
        plain.Parse("all", tplText);
        Assert.That(plain.ExecuteTemplate("all", model), Is.EqualTo(expectedPlain));

        // TextWriter path
        using var sw = new StringWriter();
        plain.ExecuteTemplate("all", model, sw);
        Assert.That(sw.ToString(), Is.EqualTo(expectedPlain));

        // HTML auto-escaping escapes '<' char but preserves RawHtml
        var html = Template.CreateHtml();
        html.Parse("all", tplText);
        var expectedHtml = expectedPlain.Replace("|<|", "|&lt;|");
        Assert.That(html.ExecuteTemplate("all", model), Is.EqualTo(expectedHtml));

        // Dictionary<string, object?> boxed path hits WriteObjectValue TryFormat
        var dict = new Dictionary<string, object?>
        {
            ["B"] = model.B, ["SB"] = model.SB, ["S"] = model.S, ["US"] = model.US,
            ["I"] = model.I, ["UI"] = model.UI, ["L"] = model.L, ["UL"] = model.UL,
            ["F"] = model.F, ["D"] = model.D, ["M"] = model.M, ["Flag"] = model.Flag,
            ["Ch"] = model.Ch, ["Dt"] = model.Dt, ["Dto"] = model.Dto, ["Ts"] = model.Ts,
            ["Id"] = model.Id, ["NullableInt"] = model.NullableInt, ["NullInt"] = model.NullInt,
            ["NullableStruct"] = model.NullableStruct, ["NullStruct"] = model.NullStruct, ["Raw"] = model.Raw
        };
        Assert.That(plain.ExecuteTemplate("all", dict), Is.EqualTo(expectedPlain));
        Assert.That(html.ExecuteTemplate("all", dict), Is.EqualTo(expectedHtml));
    }

    [Test]
    public void CustomFormatProviderStillAppliesHtmlEscapingToFormattedValues()
    {
        var nfi = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
        nfi.NegativeSign = "<neg>";

        var template = Template.CreateHtml(new TemplateOptions { FormatProvider = nfi });
        template.Parse("num", "{{.Val}}");

        Assert.That(template.ExecuteTemplate("num", new { Val = -42 }), Is.EqualTo("&lt;neg&gt;42"));
    }

    [Test]
    public void StreamingValueTypeRenderingDoesNotAllocatePerItem()
    {
        var template = Template.CreateHtml();
        template.Parse("rows", "{{range .}}{{.I}}-{{.D}}-{{.Flag}}-{{.Ch}}-{{.Id}}-{{.NullableInt}}\n{{end}}");

        var rows = Enumerable.Range(0, 500).Select(i => new AllPrimitivesModel
        {
            I = i,
            D = i * 1.5,
            Flag = i % 2 == 0,
            Ch = 'A',
            Id = new Guid(i, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1),
            NullableInt = i % 2 == 0 ? i : null
        }).ToList();

        // Warm up expression compilation and caches
        template.ExecuteTemplate("rows", rows, TextWriter.Null);

        var before = GC.GetAllocatedBytesForCurrentThread();
        template.ExecuteTemplate("rows", rows, TextWriter.Null);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // 500 items x 6 value fields = 3,000 value expressions; O(1) traversal overhead only (~1.8 KB)
        Assert.That(allocated, Is.LessThan(4096), $"Expected O(1) allocation (<4096 B), got {allocated} B");
    }

    // --- P2-13: Lexer & NBSP trimming & ParseFile edge cases ---

    [Test]
    public void TrimMarkersOnlyTrimAsciiWhitespaceAndPreserveNbsp()
    {
        var template = new Template();
        template.Parse("nbsp", "A \u00A0 {{- . -}} \u00A0 B");
        Assert.That(template.ExecuteTemplate("nbsp", "X"), Is.EqualTo("A \u00A0X\u00A0 B"));
    }

    [Test]
    public void UnterminatedCommentAtEofReportsUnterminatedComment()
    {
        var template = new Template();
        var ex = Assert.Throws<TemplateParseException>(() => template.Parse("eof", "{{/*"));
        Assert.That(ex!.Message, Does.Contain("Unterminated Comment"));
    }

    [Test]
    public void LexerErrorLineAndColumnAccurateAtNewlineAndEof()
    {
        var template = new Template();
        // Error on line 2 at EOF (length 0) should report Line == 2 and non-negative column span
        var ex = Assert.Throws<TemplateParseException>(() => template.Parse("lines", "line1\n{{.A"));
        Assert.That(ex!.Line, Is.EqualTo(2));
        Assert.That(ex.Column, Is.GreaterThanOrEqualTo(1));
        Assert.That(ex.Message, Does.Not.Contain("1-0"));
    }

    [Test]
    public void ParseFileRegistersTemplateUnderExplicitNameWithoutCollisions()
    {
        var dirA = Path.Combine(Path.GetTempPath(), "gosharp_pf_a_" + Guid.NewGuid().ToString("N"));
        var dirB = Path.Combine(Path.GetTempPath(), "gosharp_pf_b_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dirA);
        Directory.CreateDirectory(dirB);
        try
        {
            var fileA = Path.Combine(dirA, "index.html");
            var fileB = Path.Combine(dirB, "index.html");
            File.WriteAllText(fileA, "A:{{.}}");
            File.WriteAllText(fileB, "B:{{.}}");

            var template = new Template();
            template.ParseFile("admin/index.html", fileA);
            template.ParseFile("public/index.html", fileB);

            Assert.That(template.ExecuteTemplate("admin/index.html", "1"), Is.EqualTo("A:1"));
            Assert.That(template.ExecuteTemplate("public/index.html", "2"), Is.EqualTo("B:2"));
        }
        finally
        {
            if (Directory.Exists(dirA)) Directory.Delete(dirA, recursive: true);
            if (Directory.Exists(dirB)) Directory.Delete(dirB, recursive: true);
        }
    }
}
