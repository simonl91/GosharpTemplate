using GosharpTemplate;
using System.Text.RegularExpressions;

namespace GosharpTemplate.Tests;

public class Tests
{
    private const string easyBlockTemplate =
        @"{{block ""title"" . }}<h1>{{if .IsTrue }}{{ .PageTitle }}{{else}}its false{{end}}</h1>{{end}}";

    private const string easyDefineTemplate =
        @"{{define ""title"" }}<h1>{{if .IsTrue }}{{ .PageTitle }}{{else}}its false{{end}}</h1>{{end}}";


    [SetUp]
    public void Setup()
    {
    }

    [Test]
    public void ExampleTest()
    {
        var template = new Template();
        template.Parse("foo", @"{{define ""T""}}Hello, {{.FirstName}} {{.LastName}}!{{end}}");
        var data = new { FirstName = "John", LastName = "Johnson" };
        var result = template.ExecuteTemplate("T", data);
        Assert.That(result, 
            Is.EqualTo("Hello, John Johnson!"));
    }

    private static string TestAsset(params string[] parts)
    {
        var all = new string[parts.Length + 1];
        all[0] = TestContext.CurrentContext.TestDirectory;
        Array.Copy(parts, 0, all, 1, parts.Length);
        return Path.Combine(all);
    }

    struct WithPageData
    {
        public string? Title;
        public string? OtherTitle;
    }
    [Test]
    public void Example2Test()
    {
        var template = new Template();
        template.ParseFiles(TestAsset("TestFiles", "TextFile1.txt"));
        var result = template.ExecuteTemplate("TextFile1.txt",
            new 
            {
                Name = "Aunt Mildred",
                Gift = "bone china tea set",
                Attended = true 
            }
        );
        Assert.That(result,
            Is.EqualTo(@"Dear Aunt Mildred,

It was a pleasure to see you at the wedding.
Thank you for the lovely bone china tea set.

Best wishes,
Josie"
        ));
    }

    [Test]
    public void WithTest()
    {
        var template = new Template();
        template.ParseFiles(TestAsset("TestFiles", "with.html"));
        var withTitle = template.ExecuteTemplate("titles",
            new WithPageData
            {
                Title = "Title",
                OtherTitle = "OtherTitle"
            }
        );
        var withOtherTitle = template.ExecuteTemplate("titles",
            new WithPageData
            {
                Title = null,
                OtherTitle = "OtherTitle"
            }
        );
        var withoutTitle = template.ExecuteTemplate("titles",
            new WithPageData
            {
                Title = null
            }
        );

        var template2 = new Template();
        template2.Parse("test",
            @"{{with .}}
                  {{range .}}
                      {{.}}
                      <p>Unreachable</p>
                  {{end}}
              {{end}}");
        var passNullToWithDirectly =
            template2.ExecuteTemplate("test", null);

        List<string> data = ["option1", "option2"];
        var testWithAnonymousType = template.ExecuteTemplate("selectOptions", new { Items = data.Select((x, i)=> new { Id = i, Name = x }).ToList() });


        Assert.That(withTitle,
            Is.EqualTo("<h1>Title</h1>"));
        Assert.That(withOtherTitle,
            Is.EqualTo("<h1>OtherTitle</h1>"));
        Assert.That(withoutTitle,
            Is.EqualTo("<h1>Nothing</h1>"));
        Assert.That(passNullToWithDirectly,
            Is.EqualTo(""));
        Assert.That(testWithAnonymousType, Does.Contain("<option></option>"));
        Assert.That(testWithAnonymousType, Does.Contain("option1"));
        Assert.That(testWithAnonymousType, Does.Contain("id=\"1\""));
        Assert.That(testWithAnonymousType, Does.Contain("option2"));
    }

    [Test]
    public void TestArrayAccess()
    {
        var data = new {
            Customers = new[] {
                new { Name = "Customer0" },
                new { Name = "Customer1" },
                new { Name = "Customer2" }
            }
        };
        var templString = @"{{.Customers[2].Name}}";
        var template = new Template();
        template.Parse("root", templString);
        var result = template.ExecuteTemplate("root", data);
        Assert.That(result,
            Is.EqualTo("Customer2"));
    }

    [Test]
    public void TestSmallBlockTemplate()
    {
        var data = new
        {
            IsTrue = true,
            PageTitle = "This is a title"
        };
        var template = new Template();
        template.Parse("root", easyBlockTemplate);
        var result = template.ExecuteTemplate("title", data);
        var result2 = template.ExecuteTemplate("root", data);
        Assert.That(result,
            Is.EqualTo("<h1>This is a title</h1>"));
        Assert.That(result,
            Is.EqualTo(result2));
    }

    [Test]
    public void TestSmallDefineTemplate()
    {
        var data = new
        {
            IsTrue = true,
            PageTitle = "This is a title"
        };
        var template = new Template();
        template.Parse("root", easyDefineTemplate);
        var result = template.ExecuteTemplate("title", data);
        var result2 = template.ExecuteTemplate("root", data);
        Assert.That(result,
            Is.EqualTo("<h1>This is a title</h1>"));
        Assert.That(result2,
            Is.EqualTo(""));
    }

    [Test]
    public void TestRangeSequence()
    {
        var template = new Template();
        template.Parse("table", @"
            <table>
                <tbody>
                {{range .}}
                    {{template ""row"" .}}
                {{end}}
                </tbody>
            </table>
            {{define ""row""}}
                <tr>
                    <td>{{.Number}}</td>
                    <td>{{.Name}}</td>
                </tr>
            {{end}}"
        );

        var data = new[]
        {
            new { Number = 1, Name = "Item1" },
            new { Number = 2, Name = "Item2" },
            new { Number = 3, Name = "Item3" },
            new { Number = 4, Name = "Item4" },
            new { Number = 5, Name = "Item5" },
            new { Number = 6, Name = "Item6" },
            new { Number = 7, Name = "Item7" },
            new { Number = 8, Name = "Item8" },
            new { Number = 9, Name = "Item9" },
            new { Number = 10, Name = "Item10" },
            new { Number = 11, Name = "Item11" },
            new { Number = 12, Name = "Item12" },
            new { Number = 13, Name = "Item13" },
            new { Number = 14, Name = "Item14" },
            new { Number = 15, Name = "Item15" },
            new { Number = 16, Name = "Item16" },
            new { Number = 17, Name = "Item17" },
            new { Number = 18, Name = "Item18" },
            new { Number = 19, Name = "Item19" },
            new { Number = 20, Name = "Item20" },
            new { Number = 21, Name = "Item21" },
            new { Number = 22, Name = "Item22" },
            new { Number = 23, Name = "Item23" },
            new { Number = 24, Name = "Item24" },
            new { Number = 25, Name = "Item25" },
            new { Number = 26, Name = "Item26" },
            new { Number = 27, Name = "Item27" },
            new { Number = 28, Name = "Item28" },
            new { Number = 29, Name = "Item29" },
            new { Number = 30, Name = "Item30" },
            new { Number = 31, Name = "Item31" },
            new { Number = 32, Name = "Item32" },
        };

        var result = template.ExecuteTemplate("table", data);
        var numberPattern = @"\b\d+\b";
        var matches = Regex.Matches(result, numberPattern);
        Assert.That(matches.Count, Is.EqualTo(32));
        for (int i = 0; i < matches.Count; i++)
        {
            Assert.That(matches[i].Value,
                Is.EqualTo((i+1).ToString()));
        }
    }

    [Test]
    public void TestPlainHtmlAndEmpty()
    {
        var template = new Template();
        template.Parse("plain", "just html, no actions");
        template.Parse("empty", "");
        Assert.That(template.ExecuteTemplate("plain", null!), Is.EqualTo("just html, no actions"));
        Assert.That(template.ExecuteTemplate("empty", null!), Is.EqualTo(""));
    }

    [TestCase("abc {{ ")]
    [TestCase("abc {{ .Foo")]
    [TestCase("{{template \"abc")]
    public void TestUnterminatedActionAtEof(string text)
    {
        var template = new Template();
        Assert.Throws<TemplateParseException>(() => template.Parse("root", text));
    }

    [TestCase("{{define \"x\"}}a{{else}}b{{end}}")]
    [TestCase("{{if .}}a{{else}}b{{else}}c{{end}}")]
    [TestCase("a{{end}}b")]
    [TestCase("{{if .X}}a")]
    public void TestMisplacedElseAndEnd(string text)
    {
        var template = new Template();
        Assert.That(() => template.Parse("root", text), Throws.TypeOf<TemplateParseException>());
    }

    [Test]
    public void TestNullValues()
    {
        var template = new Template();
        template.Parse("expr", "[{{.Name}}]");
        template.Parse("if", "{{if .B}}y{{else}}n{{end}}");
        template.Parse("range", "{{range .}}[{{.}}]{{end}}");
        Assert.That(template.ExecuteTemplate("expr", new { Name = (string?)null }), Is.EqualTo("[]"));
        Assert.That(template.ExecuteTemplate("if", new { B = (bool?)null }), Is.EqualTo("n"));
        Assert.That(template.ExecuteTemplate("range", new[] { "a", null, "b" }), Is.EqualTo("[a][][b]"));
        Assert.That(template.ExecuteTemplate("range", null!), Is.EqualTo(""));
    }

    [Test]
    public void TestInvalidArrayIndex()
    {
        var template = new Template();
        Assert.Throws<TemplateParseException>(() => template.Parse("root", "{{.Items[x]}}"));
    }

    [Test]
    public void TestParseAfterFailedParse()
    {
        var template = new Template();
        Assert.Throws<TemplateParseException>(() => template.Parse("bad", "{{\"abc"));
        template.Parse("good", "hi");
        Assert.That(template.ExecuteTemplate("good", null!), Is.EqualTo("hi"));
    }

    [Test]
    public void TestCommentStartingWithSlash()
    {
        var template = new Template();
        template.Parse("root", "a{{/*/ x */}}b");
        Assert.That(template.ExecuteTemplate("root", null!), Is.EqualTo("ab"));
    }

    // Go's definition of empty: null, false, 0, "" and empty collections are false
    private static readonly object?[][] truthinessCases =
    [
        [null, false],
        [false, false], [true, true],
        [0, false], [1, true], [-1, true],
        [0L, false], [0u, false], [(byte)0, false], [0.0, false], [0.5, true], [0m, false],
        ["", false], ["a", true],
        [new int[0], false], [new[] { 1 }, true],
        [new List<string>(), false], [new List<string> { "a" }, true],
        [new HashSet<int>(), false], [new HashSet<int> { 1 }, true],
        [Enumerable.Range(0, 3).Where(x => x > 5), false], [Enumerable.Range(0, 3).Where(x => x > 1), true],
        [new object(), true],
    ];

    [TestCaseSource(nameof(truthinessCases))]
    public void TestIfAndWithTruthiness(object? value, bool expected)
    {
        var template = new Template();
        template.Parse("if", "{{if .Value}}true{{else}}false{{end}}");
        template.Parse("with", "{{with .Value}}true{{else}}false{{end}}");
        var data = new { Value = value };
        var want = expected ? "true" : "false";
        Assert.That(template.ExecuteTemplate("if", data), Is.EqualTo(want));
        Assert.That(template.ExecuteTemplate("with", data), Is.EqualTo(want));
    }

    [Test]
    public void TestTemplateCallWithoutDataPassesNull()
    {
        var template = new Template();
        template.Parse("root",
            @"{{define ""t""}}{{with .}}[{{.}}]{{else}}none{{end}}{{end}}{{template ""t""}} {{template ""t"" .}}");
        Assert.That(template.ExecuteTemplate("root", "x"), Is.EqualTo("none [x]"));
    }

    [Test]
    public void TestFieldAccessOnNullData()
    {
        var template = new Template();
        template.Parse("root", @"{{define ""t""}}{{.Name}}{{end}}{{template ""t""}}");
        Assert.That(() => template.ExecuteTemplate("root", new { Name = "x" }),
            Throws.TypeOf<TemplateExecutionException>().With.Message.Contains(".Name"));
    }

    [Test]
    public void TestConcurrentExecute()
    {
        var template = new Template();
        template.Parse("root", "{{range .}}{{.Number}},{{end}}");
        var data = Enumerable.Range(0, 200).Select(i => new { Number = i }).ToArray();
        var expected = string.Concat(data.Select(x => $"{x.Number},"));
        var results = new string[2000];
        Parallel.For(0, results.Length, i => results[i] = template.ExecuteTemplate("root", data));
        Assert.That(results, Is.All.EqualTo(expected));
    }

    [Test]
    public void TestTodoAppHtml()
    {
        var template = new Template();
        template.ParseFiles(TestAsset("TestTodoApp", "index.html"), TestAsset("TestTodoApp", "todo.html"));

        var data = new
        {
            PageTitle = "This is the title",
            Items = new[] {
                new { Done = true, Text = "Item1"},
                new { Done = false, Text = "Item2"},
                new { Done = false, Text = "Item3"},
                new { Done = true, Text = "Item4"},
                new { Done = true, Text = "Item1"},
                new { Done = false, Text = "Item2"},
                new { Done = false, Text = "Item3"},
                new { Done = true, Text = "Item4"},
                new { Done = true, Text = "Item1"},
                new { Done = false, Text = "Item2"},
                new { Done = false, Text = "Item3"},
                new { Done = true, Text = "Item4"},
                new { Done = true, Text = "Item1"},
                new { Done = false, Text = "Item2"},
            }
        };

        var result = template.ExecuteTemplate("layout", data);
        Assert.That(result, Is.EqualTo(@"
<!DOCTYPE html>
<html>

<head>
    <meta charset=""utf8"" />
    <meta name=""viewport"" content=""width=device-width, initial-scale=1"" />
    <title> This is the title </title>
    <link rel=""stylesheet"" href=""assets/site.css"">
</head>

<body>
    <section class=""app"">
        
<section class=""app"">
    <header class=""header"">
        <h1>This is the title</h1>
    </header>
    <section class=""create"" data-todo=""create"">
        <input placeholder=""Write something!"" autofocus class=""new-item"" data-todo=""new"" />
        <hr />
    </section>
    <section class=""main"" data-todo=""main"">
        <ul class=""list"" data-todo=""list"">
            
            <li class=""item"">
<div class=""view"">
    <input data-todo=""toggle"" class=""toggle"" type=""checkbox""  checked >
    <label data-todo=""label"">Item1</label>
    <button class=""destroy"" data-todo=""destroy""></button>
    <input class=""edit"" data-todo=""edit"" value=""Item1"">
</div>
</li>
            
            <li class=""item"">
<div class=""view"">
    <input data-todo=""toggle"" class=""toggle"" type=""checkbox"" >
    <label data-todo=""label"">Item2</label>
    <button class=""destroy"" data-todo=""destroy""></button>
    <input class=""edit"" data-todo=""edit"" value=""Item2"">
</div>
</li>
            
            <li class=""item"">
<div class=""view"">
    <input data-todo=""toggle"" class=""toggle"" type=""checkbox"" >
    <label data-todo=""label"">Item3</label>
    <button class=""destroy"" data-todo=""destroy""></button>
    <input class=""edit"" data-todo=""edit"" value=""Item3"">
</div>
</li>
            
            <li class=""item"">
<div class=""view"">
    <input data-todo=""toggle"" class=""toggle"" type=""checkbox""  checked >
    <label data-todo=""label"">Item4</label>
    <button class=""destroy"" data-todo=""destroy""></button>
    <input class=""edit"" data-todo=""edit"" value=""Item4"">
</div>
</li>
            
            <li class=""item"">
<div class=""view"">
    <input data-todo=""toggle"" class=""toggle"" type=""checkbox""  checked >
    <label data-todo=""label"">Item1</label>
    <button class=""destroy"" data-todo=""destroy""></button>
    <input class=""edit"" data-todo=""edit"" value=""Item1"">
</div>
</li>
            
            <li class=""item"">
<div class=""view"">
    <input data-todo=""toggle"" class=""toggle"" type=""checkbox"" >
    <label data-todo=""label"">Item2</label>
    <button class=""destroy"" data-todo=""destroy""></button>
    <input class=""edit"" data-todo=""edit"" value=""Item2"">
</div>
</li>
            
            <li class=""item"">
<div class=""view"">
    <input data-todo=""toggle"" class=""toggle"" type=""checkbox"" >
    <label data-todo=""label"">Item3</label>
    <button class=""destroy"" data-todo=""destroy""></button>
    <input class=""edit"" data-todo=""edit"" value=""Item3"">
</div>
</li>
            
            <li class=""item"">
<div class=""view"">
    <input data-todo=""toggle"" class=""toggle"" type=""checkbox""  checked >
    <label data-todo=""label"">Item4</label>
    <button class=""destroy"" data-todo=""destroy""></button>
    <input class=""edit"" data-todo=""edit"" value=""Item4"">
</div>
</li>
            
            <li class=""item"">
<div class=""view"">
    <input data-todo=""toggle"" class=""toggle"" type=""checkbox""  checked >
    <label data-todo=""label"">Item1</label>
    <button class=""destroy"" data-todo=""destroy""></button>
    <input class=""edit"" data-todo=""edit"" value=""Item1"">
</div>
</li>
            
            <li class=""item"">
<div class=""view"">
    <input data-todo=""toggle"" class=""toggle"" type=""checkbox"" >
    <label data-todo=""label"">Item2</label>
    <button class=""destroy"" data-todo=""destroy""></button>
    <input class=""edit"" data-todo=""edit"" value=""Item2"">
</div>
</li>
            
            <li class=""item"">
<div class=""view"">
    <input data-todo=""toggle"" class=""toggle"" type=""checkbox"" >
    <label data-todo=""label"">Item3</label>
    <button class=""destroy"" data-todo=""destroy""></button>
    <input class=""edit"" data-todo=""edit"" value=""Item3"">
</div>
</li>
            
            <li class=""item"">
<div class=""view"">
    <input data-todo=""toggle"" class=""toggle"" type=""checkbox""  checked >
    <label data-todo=""label"">Item4</label>
    <button class=""destroy"" data-todo=""destroy""></button>
    <input class=""edit"" data-todo=""edit"" value=""Item4"">
</div>
</li>
            
            <li class=""item"">
<div class=""view"">
    <input data-todo=""toggle"" class=""toggle"" type=""checkbox""  checked >
    <label data-todo=""label"">Item1</label>
    <button class=""destroy"" data-todo=""destroy""></button>
    <input class=""edit"" data-todo=""edit"" value=""Item1"">
</div>
</li>
            
            <li class=""item"">
<div class=""view"">
    <input data-todo=""toggle"" class=""toggle"" type=""checkbox"" >
    <label data-todo=""label"">Item2</label>
    <button class=""destroy"" data-todo=""destroy""></button>
    <input class=""edit"" data-todo=""edit"" value=""Item2"">
</div>
</li>
            
        </ul>
    </section>
</section>

    </section>
    <script type=""module"" src=""assets/app.js""></script>
</body>

</html>
"));
    }

}


