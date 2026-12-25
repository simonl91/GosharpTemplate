using System;
using System.Collections.Generic;
using System.Linq;

namespace GosharpTemplate.Tests;

public class FuncMapTests
{
    [Test]
    public void SupportsZeroThroughFiveArgAndVariadicFunctions()
    {
        var funcs = new FuncMap()
            .Add("zero", () => "Z")
            .Add("one", (string a) => a.ToUpperInvariant())
            .Add("two", (int a, int b) => a + b)
            .Add("three", (int a, int b, int c) => a + b + c)
            .Add("four", (int a, int b, int c, int d) => a + b + c + d)
            .Add("five", (int a, int b, int c, int d, int e) => a + b + c + d + e)
            .AddVariadic("join", args => string.Join(",", args));

        var template = new Template(new TemplateOptions { Funcs = funcs });
        template.Parse("all",
            "{{zero}}|{{one .Name}}|{{two 1 2}}|{{three 1 2 3}}|{{four 1 2 3 4}}|{{five 1 2 3 4 5}}|{{join \"a\" .N true}}");

        var result = template.ExecuteTemplate("all", new { Name = "ada", N = 7 });
        Assert.That(result, Is.EqualTo("Z|ADA|3|6|10|15|a,7,True"));
    }

    [Test]
    public void SupportsLiteralsIncludingNegativeNumbersFloatsBooleansAndNull()
    {
        var funcs = new FuncMap()
            .Add("sum", (double a, double b) => a + b)
            .Add("pick", (bool cond, string? a, string? b) => cond ? (a ?? "NONE") : (b ?? "NONE"));

        var template = new Template(new TemplateOptions { Funcs = funcs });
        template.Parse("lit",
            "{{sum -5 2.5}}|{{sum -1.25 -0.75}}|{{pick true \"yes\" \"no\"}}|{{pick false \"yes\" null}}|{{pick true nil \"x\"}}");

        Assert.That(template.ExecuteTemplate("lit", null!), Is.EqualTo("-2.5|-2|yes|NONE|NONE"));
    }

    [Test]
    public void WorksInIfWithRangeTemplateAndBlockActions()
    {
        var funcs = new FuncMap()
            .Add("eq", (object? a, object? b) => Equals(a, b))
            .Add("upper", (string s) => s.ToUpperInvariant())
            .Add("find", (IEnumerable<string> items, string target) => items.FirstOrDefault(x => x == target))
            .Add("reverse", (IEnumerable<string> items) => items.Reverse().ToArray());

        var template = new Template(new TemplateOptions { Funcs = funcs });
        template.Parse("actions",
            @"{{if eq .Role ""admin""}}ADMIN{{else}}USER{{end}}|" +
            @"{{with find .Items ""b""}}[{{.}}]{{else}}miss{{end}}|" +
            @"{{with find .Items ""z""}}[{{.}}]{{else}}miss{{end}}|" +
            @"{{range reverse .Items}}{{.}}{{end}}|" +
            @"{{define ""tag""}}<{{.}}>{{end}}{{template ""tag"" upper .Role}}|" +
            @"{{block ""hdr"" upper .Role}}[{{.}}]{{end}}");

        var result = template.ExecuteTemplate("actions", new { Role = "admin", Items = new[] { "a", "b", "c" } });
        Assert.That(result, Is.EqualTo("ADMIN|[b]|miss|cba|<ADMIN>|[ADMIN]"));
    }

    [Test]
    public void WhitespaceTrimmingWorksWithFunctionCallsAndNegativeNumbers()
    {
        var funcs = new FuncMap().Add("add", (int a, int b) => a + b);
        var template = new Template(new TemplateOptions { Funcs = funcs });
        template.Parse("trim", "A   {{- add -5 8 -}}   B");

        Assert.That(template.ExecuteTemplate("trim", null!), Is.EqualTo("A3B"));
    }

    [Test]
    public void AutoEscapeHtmlEscapesFuncOutputExceptRawHtml()
    {
        var funcs = new FuncMap()
            .Add("unsafe", (string s) => $"<b>{s}</b>")
            .Add("safe", (string s) => new RawHtml($"<b>{s}</b>"));

        var template = Template.CreateHtml(new TemplateOptions { Funcs = funcs });
        template.Parse("esc", "{{unsafe .}}|{{safe .}}");

        Assert.That(template.ExecuteTemplate("esc", "hi"), Is.EqualTo("&lt;b&gt;hi&lt;/b&gt;|<b>hi</b>"));
    }

    [Test]
    public void SupportsNumericWideningAndNullableValueTypes()
    {
        var funcs = new FuncMap()
            .Add("scale", (double x, decimal factor) => x * (double)factor)
            .Add("opt", (int? n) => n.HasValue ? n.Value.ToString() : "empty");

        var template = new Template(new TemplateOptions { Funcs = funcs });
        template.Parse("conv", "{{scale 4 2}}|{{opt 9}}|{{opt null}}");

        Assert.That(template.ExecuteTemplate("conv", null!), Is.EqualTo("8|9|empty"));
    }

    [Test]
    public void LiteralKeywordsStillWorkAsFieldNamesAfterDot()
    {
        var template = new Template();
        template.Parse("kw", "{{.true}}-{{.false}}-{{.null}}-{{.nil}}");

        var data = new { @true = "T", @false = "F", @null = "N", nil = "NIL" };
        Assert.That(template.ExecuteTemplate("kw", data), Is.EqualTo("T-F-N-NIL"));
    }

    [Test]
    public void UndefinedFunctionFailsAtParseTimeAndRollsBack()
    {
        var template = new Template();
        template.Parse("ok", "good");

        var ex = Assert.Throws<TemplateParseException>(() =>
            template.Parse("bad", "line1\n{{missingFunc .Name}}"));

        Assert.That(ex!.TemplateName, Is.EqualTo("bad"));
        Assert.That(ex.Line, Is.EqualTo(2));
        Assert.That(ex.Message, Does.Contain("missingFunc"));
        Assert.That(template.ExecuteTemplate("ok", null!), Is.EqualTo("good"));
        Assert.Throws<TemplateExecutionException>(() => template.ExecuteTemplate("bad", null!));
    }

    [Test]
    public void WrongArityTypeMismatchAndUserExceptionsThrowTemplateExecutionException()
    {
        var funcs = new FuncMap()
            .Add("add", (int a, int b) => a + b)
            .Add<string>("boom", () => throw new InvalidOperationException("kaboom"));

        var template = new Template(new TemplateOptions { Funcs = funcs });
        template.Parse("arity", "{{add 1}}");
        template.Parse("type", "{{add \"x\" 2}}");
        template.Parse("nullVal", "{{add null 2}}");
        template.Parse("err", "{{boom}}");

        var arityEx = Assert.Throws<TemplateExecutionException>(() => template.ExecuteTemplate("arity", null!));
        Assert.That(arityEx!.TemplateName, Is.EqualTo("arity"));
        Assert.That(arityEx.Expression, Is.EqualTo("add"));
        Assert.That(arityEx.Message, Does.Contain("expects 2"));

        var typeEx = Assert.Throws<TemplateExecutionException>(() => template.ExecuteTemplate("type", null!));
        Assert.That(typeEx!.TemplateName, Is.EqualTo("type"));
        Assert.That(typeEx.Message, Does.Contain("Argument 1"));

        var nullEx = Assert.Throws<TemplateExecutionException>(() => template.ExecuteTemplate("nullVal", null!));
        Assert.That(nullEx!.Message, Does.Contain("cannot be null"));

        var errEx = Assert.Throws<TemplateExecutionException>(() => template.ExecuteTemplate("err", null!));
        Assert.That(errEx!.TemplateName, Is.EqualTo("err"));
        Assert.That(errEx.Expression, Is.EqualTo("boom"));
        Assert.That(errEx.InnerException, Is.TypeOf<InvalidOperationException>());
    }

    [Test]
    public void FuncMapValidationAndSnapshotIsolation()
    {
        var funcs = new FuncMap();
        Assert.Throws<ArgumentNullException>(() => funcs.Add(null!, () => 1));
        Assert.Throws<ArgumentNullException>(() => funcs.Add("ok", (Func<int>)null!));
        Assert.Throws<ArgumentException>(() => funcs.Add("", () => 1));
        Assert.Throws<ArgumentException>(() => funcs.Add("1bad", () => 1));
        Assert.Throws<ArgumentException>(() => funcs.Add("bad-name", () => 1));
        Assert.Throws<ArgumentException>(() => funcs.Add("if", () => 1));
        Assert.Throws<ArgumentException>(() => funcs.Add("true", () => 1));
        Assert.Throws<ArgumentException>(() => funcs.Add("null", () => 1));

        funcs.Add("greet", () => "v1");
        var template = new Template(new TemplateOptions { Funcs = funcs });

        // Mutating FuncMap after Template creation must not affect the template
        funcs.Add("greet", () => "v2");
        funcs.Add("later", () => "x");

        template.Parse("t", "{{greet}}");
        Assert.That(template.ExecuteTemplate("t", null!), Is.EqualTo("v1"));
        Assert.Throws<TemplateParseException>(() => template.Parse("t2", "{{later}}"));
    }
}
