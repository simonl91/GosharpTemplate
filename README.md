# GosharpTemplate

A lightweight, fast, dependency-free Go-style templating library for C# — offering both a **runtime template engine** and a **bundled Roslyn source generator** (`[GoTemplate]`) with zero-reflection Release codegen and instant Debug file hot-reload.

It is NOT a goal to implement every feature in Go's `text/template` / `html/template`. Views/templates should stay simple and readable.

![Example 1](https://raw.githubusercontent.com/simonl91/GosharpTemplates/refs/heads/main/img/usage_example.png)

![Result 1](https://raw.githubusercontent.com/simonl91/GosharpTemplates/refs/heads/main/img/usage_example_result.png)

## Supported Features
- **`{{-` / `-}}`** ASCII whitespace trimming (preserves `&nbsp;` / `\u00A0`)
- **`define`**, **`block`**, and **`template`**
  - `{{template "name" .}}` passes data, `{{template "name"}}` passes `null` (like Go)
- **Data access & indexers**
  - `.Title`, `.Address.Street`, `.Items[0].Name`, `.[0]`, `.Matrix[1][2]`, `IDictionary<string, T>`, `ExpandoObject`, null-propagating intermediate hops
- **Control flow**
  - `{{if}}` / `{{else if}}` / `{{else}}` / `{{end}}` (Go truthiness: `null`, `false`, `0`, `""`, empty collections, and empty `RawHtml` are falsy)
  - `{{with}}` / `{{else with}}` / `{{else}}` / `{{end}}` (missing fields cleanly fall into `{{else}}`)
  - `{{range}}` / `{{else}}` / `{{end}}`, plus `{{break}}` and `{{continue}}`
- **Built-in Go functions**
  - `eq`, `ne`, `lt`, `le`, `gt`, `ge`, `not`, `and`, `or`, `len`
- **Custom functions**
  - Runtime: fluent typed `FuncMap` via `TemplateOptions.Funcs` (e.g. `{{upper .Title}}`)
  - Source-generated: any `static` method on the containing `partial` class
- **String escape sequences** in action literals (`\"`, `\\`, `\n`, `\r`, `\t`, `\'`, `\0`)
- **Streaming output**: `ExecuteTemplate(name, data, TextWriter)` and `ExecuteTemplate(name, data, StringBuilder)` overloads using zero-alloc `TryFormat` writers

## Runtime vs Static (`[GoTemplate]`) Templates

### Runtime Engine
```csharp
var template = Template.CreateHtml();
template.ParseFiles("layout.html", "page.html");
template.ExecuteTemplate("layout.html", model, textWriter);
```
Best when templates are loaded dynamically at runtime (DB, plugins, user files). Thread-safe: `ExecuteTemplate` reads lock-free from immutable snapshots.

### Static Source-Generated Templates (with Dev Hot-Reload)
Add your `.html` files as `<AdditionalFiles Include="Templates\**\*.html" />` and declare `static partial` methods:
```csharp
public static partial class Views
{
    private static string Upper(string s) => s.ToUpperInvariant();

    [GoTemplate("layout.html", "page.html", Entry = "layout.html", AutoEscapeHtml = true)]
    public static partial void RenderPage(PageModel model, TextWriter writer);
}
```
- **Release / NativeAOT:** Compiles directly to zero-reflection, zero-allocation C# with compile-time diagnostics (`GST001`–`GST007`) for template syntax errors and property typos.
- **Debug Hot-Reload:** Set `TemplateHotReload.Enabled = true` in development to re-parse modified `.html` files on disk automatically without rebuilding. All hot-reload code is stripped via `#if DEBUG` in Release builds.

## HTML Escaping
By default, `new Template()` renders values unescaped (similar to Go's `text/template`).
For HTML rendering with untrusted data, use `Template.CreateHtml()`, `new Template(new TemplateOptions { AutoEscapeHtml = true })`, or `[GoTemplate(..., AutoEscapeHtml = true)]`, which HTML-encodes `&`, `<`, `>`, `"`, and `'` in interpolated values while preserving UTF-8 characters.
Wrap trusted pre-sanitized HTML fragments in `new RawHtml(html)` to bypass auto-escaping.

## Documentation for AI Agents & Contributors
See [AGENTS.md](AGENTS.md) for a concise reference comparing runtime vs static templates, Go template differences, diagnostics, and recipes.

## Contribute
This is a hobby/learning project with limited maintenance time. If you are missing features or want to contribute, please open an issue or PR.
