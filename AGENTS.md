# GosharpTemplate — Agent Guide

This repository contains **GosharpTemplate**, a lightweight, dependency-free Go-style templating library for C# with two execution modes sharing one template syntax and formatting runtime:

1. **Runtime Engine (`GosharpTemplate.Template`)** — parses templates at runtime and compiles expression-tree value writers on first use.
2. **Static Source Generator (`[GoTemplate]` in `GosharpTemplate.Generators`)** — compiles `.html`/`.tmpl` files or inline templates into strongly-typed C# at build time, with optional `#if DEBUG` file hot-reload.

---

## 1. Runtime vs Static Templates

| Aspect | Runtime (`new Template` / `Template.CreateHtml`) | Static (`[GoTemplate]` Source Generator) |
| --- | --- | --- |
| **Best for** | Dynamic templates loaded at runtime (DB, plugins, user uploads) | Static application templates (web views, emails, reports) |
| **Reflection / NativeAOT** | Uses `System.Reflection` + `Expression.Compile()` | **Zero reflection**, NativeAOT & trimmer safe in `Release` |
| **Validation** | Parse errors at `Parse()`; member/template typos at `ExecuteTemplate()` | Compile-time IDE/build errors (`GST001`–`GST007`) |
| **Streaming perf (`TextWriter`)** | Fast, `O(1)` (~1.7 KB) per-call overhead, 0 B/row | **~2–3x faster**, **0 B/op** total |
| **Dev hot-reload** | Instant (`ParseFiles` on demand) | Instant in `Debug` when `TemplateHotReload.Enabled = true` (`#if DEBUG` stripped in `Release`) |
| **Custom functions** | `TemplateOptions.Funcs` (`FuncMap`) | Any `static` method on the containing `partial` class |
| **Dynamic models** | Supports `IDictionary<string, T>`, `IDictionary`, `ExpandoObject`, nested `object` | Supports concrete types, interfaces, `IDictionary<string, T>`, `IReadOnlyDictionary<string, T>`, `IDictionary`; nested `object.Prop` is a compile error (`GST004`) |

### Hybrid Dev/Prod Pattern (Recommended for Web Apps)
Use `[GoTemplate("layout.html", "page.html", ...)]` for your views and turn on hot-reload only in development:
```csharp
#if DEBUG
if (app.Environment.IsDevelopment())
{
    TemplateHotReload.Enabled = true;
}
#endif
```
- While iterating on HTML in `Debug`, edits on disk take effect immediately with **no rebuild or restart**.
- In `Release` / CI, `#if DEBUG` is stripped completely and the zero-reflection compiled C# runs.

---

## 2. Differences from Go `text/template` and `html/template`

### Supported Go Features
- Whitespace trimming `{{-` and `-}}` (trims Go's ASCII whitespace `' '`, `'\t'`, `'\r'`, `'\n'`; preserves `\u00A0` NBSP).
- `{{define "name"}}`, `{{block "name" expr}}`, `{{template "name"}}` (passes `null`) and `{{template "name" expr}}`.
- Member & index paths: `.`, `.A.B`, `.Items[0].Name`, `.[0]`, `.Matrix[1][2]`, public properties & fields, arrays, `IList<T>`, `IReadOnlyList<T>`, `IList`, custom `this[int]`, `IDictionary<string, T>`.
- `{{if}}` / `{{else if}}` / `{{else}}` / `{{end}}`, `{{with}}` / `{{else with}}` / `{{else}}` / `{{end}}`, `{{range}}` / `{{else}}` / `{{end}}`, `{{break}}`, `{{continue}}`.
- Comments `{{/* ... */}}`.
- String literal escapes in actions: `\"`, `\\`, `\n`, `\r`, `\t`, `\'`, `\0`.
- Built-in functions: `eq`, `ne`, `lt`, `le`, `gt`, `ge`, `not`, `and`, `or`, `len`.
- Custom functions: `FuncMap` (runtime) and static methods on the partial class (source generator).

### Intentional Behavioral Differences vs Go
- **Null / missing dictionary keys render as empty string `""`**, NOT Go's `<no value>`.
- **Booleans format as C# `"True"` / `"False"`**, NOT Go's `"true"` / `"false"`.
- **Numbers & dates use `CultureInfo.InvariantCulture`** by default (configurable via `TemplateOptions.FormatProvider` in runtime).
- **HTML escaping is text/attribute encoding, not context-aware:** `AutoEscapeHtml = true` / `Template.CreateHtml()` escapes `&`, `<`, `>`, `"`, `'` (preserving UTF-8). Unlike Go's `html/template`, it does **not** parse JS/CSS/URL contexts — do not interpolate untrusted values into `href="..."`, `onclick="..."`, or `<script>` blocks without validating/encoding for that context.
- **Trusted raw HTML:** wrap in `new RawHtml(html)` (instead of Go's `template.HTML`). An empty `RawHtml("")` is falsy in `if`/`with`.
- **Intermediate null propagation:** `.A.B.C` returns `""` cleanly if `A` or `B` is `null` (top-level `null` root with `.Field` throws `TemplateExecutionException`).
- **Missing fields in `{{with}}`:** `{{with .MissingField}}` silently takes the `{{else}}` branch in both runtime and generator (matching Go's map/struct optional feel); `{{.MissingField}}` outside `with` is an error (`TemplateExecutionException` / `GST004`).

### Not Implemented (Do Not Emit in Templates)
- Pipe chaining (`{{.Name | upper}}`) — write `{{upper .Name}}` instead.
- Parenthesized sub-expressions (`{{if (eq .A .B)}}`) — write `{{if eq .A .B}}` instead; for complex logic, write a helper function.
- Template variables (`{{$x := .A}}`, `{{range $i, $v := .Items}}`, `$.Root`).
- `printf`, `print`, `println`, `html`, `urlquery`, `js`, `call`, `index` built-ins (use `.[i]` / `.Items[i]` for indexing or add a custom helper).
- Method calls on model objects (`{{.User.GetFullName}}`) — expose a property or pass a helper function.

---

## 3. Usage Quick Reference

### Runtime Engine
```csharp
var funcs = new FuncMap()
    .Add<string, string>("upper", s => s.ToUpperInvariant());

var template = Template.CreateHtml(new TemplateOptions
{
    Funcs = funcs,
    MaxParseDepth = 256,
    MaxExecutionDepth = 1000,
    FormatProvider = CultureInfo.InvariantCulture
});

template.ParseFiles("layout.html", "page.html"); // atomic batch load
// Or avoid filename collisions across directories:
template.ParseFile("admin/index.html", "Views/Admin/index.html");

// Prefer streaming overloads to avoid allocating intermediate/final strings:
template.ExecuteTemplate("layout.html", model, textWriter);
template.ExecuteTemplate("layout.html", model, stringBuilder);
string html = template.ExecuteTemplate("layout.html", model);
```

### Static `[GoTemplate]` Generator
1. Add template files to `.csproj`:
   ```xml
   <ItemGroup>
     <AdditionalFiles Include="Templates\**\*.html" />
   </ItemGroup>
   ```
2. Declare `static partial` methods (supported signatures: `string (TModel)`, `string ()`, `void (TModel, TextWriter|StringBuilder)`, `void (TextWriter|StringBuilder)`):
   ```csharp
   public static partial class Views
   {
       private static string Upper(string s) => s.ToUpperInvariant();

       [GoTemplate("layout.html", "page.html", Entry = "layout.html", AutoEscapeHtml = true)]
       public static partial void RenderPage(PageModel model, TextWriter writer);

       [GoTemplate(Inline = "Hello {{Upper .Name}}!", AutoEscapeHtml = true)]
       public static partial string RenderHello(User user);
   }
   ```
3. Generator diagnostics:
   - `GST001`: File not found in `AdditionalFiles`
   - `GST002`: Template lex/parse error (with template line/column)
   - `GST003`: Entry or `{{template "name"}}` definition not found
   - `GST004`: Member or indexer not found on static model type
   - `GST005`: `{{range}}` target does not implement `IEnumerable`
   - `GST006`: Invalid `[GoTemplate]` partial method signature
   - `GST007`: Function not found (or wrong arity) as a static method or built-in

---

## 4. Repository Layout & Build Commands

- `src/GosharpTemplate.csproj` — Core library (`netstandard2.1`, zero external dependencies, `<Nullable>enable</Nullable>`). Bundles the generator under `analyzers/dotnet/cs/` when packed.
- `generators/GosharpTemplate.Generators.csproj` — Roslyn `IIncrementalGenerator` (`netstandard2.0`), links `src/Lexer.cs` directly.
- `tests/GosharpTemplate.Tests.csproj` — NUnit suite (`net8.0`) including runtime tests, generator tests, hot-reload tests, and Go parity tests (`GoParityTests.cs`).
- `perf/GoSharpTemplates.Perf.csproj` — Performance harness (`net9.0`).

```bash
dotnet build GosharpTemplate.sln -c Release -warnaserror
dotnet test GosharpTemplate.sln -c Debug
dotnet test GosharpTemplate.sln -c Release
dotnet pack src/GosharpTemplate.csproj -c Release
```
