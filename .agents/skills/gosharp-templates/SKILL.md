---
name: gosharp-templates
description: Write, migrate, debug, and optimize GosharpTemplate templates in C#. Explains when to use runtime Template vs compile-time [GoTemplate] source generator (with Debug hot-reload), differences from Go's text/template and html/template, HTML escaping rules, and generator diagnostics (GST001-GST007).
---

# Using GosharpTemplate

## Choosing Runtime vs Static (`[GoTemplate]`)

- **Default to static `[GoTemplate]`** for application views/emails/reports whose `.html` files live in the repo:
  - Compile-time type checking of every `{{.Prop}}`, `{{range}}`, `{{template}}`, and helper call (`GST001`–`GST007`).
  - Zero reflection, NativeAOT safe, 0 B/op when streaming to `TextWriter` or a reused `StringBuilder`, ~2–3x faster than runtime.
  - Keep instant HTML iteration in dev by setting `TemplateHotReload.Enabled = true` inside `#if DEBUG` (stripped completely in `Release`).
- **Use runtime `Template` / `Template.CreateHtml()`** only when templates come from external/dynamic sources at runtime (database, user uploads, plugin directories) or when models are deeply dynamic (`ExpandoObject` / nested `Dictionary<string, object>`).

## Static Template Setup

1. Register `.html` files as `AdditionalFiles` in `.csproj`:
   ```xml
   <ItemGroup>
     <AdditionalFiles Include="Templates\**\*.html" />
   </ItemGroup>
   ```
2. Declare `static partial` render methods on a `partial` class:
   ```csharp
   using GosharpTemplate;

   public static partial class Views
   {
       // Static methods on the same class are callable directly from templates (zero reflection)
       private static string Upper(string s) => s.ToUpperInvariant();

       [GoTemplate("layout.html", "page.html", Entry = "layout.html", AutoEscapeHtml = true)]
       public static partial void RenderPage(PageModel model, TextWriter writer);

       [GoTemplate("layout.html", "page.html", Entry = "layout.html", AutoEscapeHtml = true)]
       public static partial string RenderPage(PageModel model);
   }
   ```
   - Valid signatures: `static partial string M([TModel])`, `static partial void M([TModel,] TextWriter)`, `static partial void M([TModel,] StringBuilder)`.
   - Order of `Files` matters: later files override `{{block}}`/`{{define}}` definitions from earlier files.
   - For inline snippets, use `[GoTemplate(Inline = "...")]`.
   - Note: Debug hot-reload calls the runtime engine, which does **not** automatically register static helper methods from the partial class into `FuncMap` — keep hot-reloadable templates to built-ins + model properties, or disable hot-reload (`HotReload = false`) on methods that rely on custom static helpers.

## Runtime Template Setup

```csharp
var template = Template.CreateHtml(new TemplateOptions
{
    Funcs = new FuncMap().Add<string, string>("upper", s => s.ToUpperInvariant()),
    FormatProvider = CultureInfo.InvariantCulture
});

template.ParseFiles("Templates/layout.html", "Templates/page.html");
// Use ParseFile(name, path) when loading same-named files from different directories:
template.ParseFile("admin/index.html", "Templates/Admin/index.html");

// Prefer TextWriter or reused StringBuilder over ExecuteTemplate -> string:
template.ExecuteTemplate("layout.html", model, textWriter);
```

`Template` is thread-safe: `ExecuteTemplate` reads lock-free from an immutable snapshot, while `Parse`/`ParseFiles` are serialized and transactional (a failed parse leaves previously parsed templates intact).

## Template Syntax & Differences from Go

### Supported
- Actions: `{{.}}`, `{{.A.B}}`, `{{.Items[0].Name}}`, `{{.[0]}}`, `{{.Matrix[1][2]}}`
- Trimming: `{{-` / `-}}` trims ASCII whitespace (`' '`, `'\t'`, `'\r'`, `'\n'`) only; `\u00A0` (NBSP) is preserved
- Control flow: `{{if}}` / `{{else if}}` / `{{else}}` / `{{end}}`, `{{with}}` / `{{else with}}` / `{{else}}` / `{{end}}`, `{{range}}` / `{{else}}` / `{{end}}`, `{{break}}`, `{{continue}}`
- Composition: `{{define "name"}}`, `{{block "name" expr}}`, `{{template "name"}}` (passes `null`), `{{template "name" expr}}`
- Built-in functions: `eq` (2+ args), `ne`, `lt`, `le`, `gt`, `ge`, `not`, `and` (value-returning), `or` (value-returning, great for defaults: `{{or .Nick .Name "Anon"}}`), `len`
- Action string escapes: `\"`, `\\`, `\n`, `\r`, `\t`, `\'`, `\0`
- Comments: `{{/* ... */}}`

### Key Gotchas vs Go `text/template` / `html/template`
1. **No pipes (`|`), no parens `(...)`, no `$` variables:**
   - Do NOT write `{{.Name | upper}}` → write `{{upper .Name}}`.
   - Do NOT write `{{if (eq .A .B)}}` → write `{{if eq .A .B}}`.
   - Do NOT write `{{$i, $v := .Items}}` or `$.Root` → pass needed outer fields on the item model or via a helper.
2. **No method calls on models:** `{{.User.FullName()}}` is invalid; use properties, fields, or a helper function.
3. **Output differences:** `null` and missing dictionary keys render `""` (not `<no value>`); `bool` renders `"True"` / `"False"` (not `"true"` / `"false"`).
4. **HTML escaping is NOT context-aware:** `AutoEscapeHtml = true` / `Template.CreateHtml()` encodes `&`, `<`, `>`, `"`, `'` only. Wrap trusted HTML in `new RawHtml(html)` (empty `RawHtml` is falsy). Never interpolate untrusted data directly into `<script>`, `style`, or `href="javascript:..."` without dedicated validation/encoding.
5. **Truthiness:** `null`, `false`, numeric `0`, `""`, empty collections/enumerables, `Nullable<T>` with `null` or falsy value, and `new RawHtml("")` are falsy.

## Troubleshooting Generator Diagnostics

| Code | Meaning & Fix |
| --- | --- |
| `GST001` | File not in `AdditionalFiles` — add `<AdditionalFiles Include="..." />` in `.csproj` |
| `GST002` | Template syntax error — check template line/column in message (common cause: `{{` inside literal text, unclosed block, `\|` pipe, or `$` variable) |
| `GST003` | Unknown entry or `{{template "name"}}` — verify `Entry` property or `{{define "name"}}` spelling |
| `GST004` | Member/indexer not found on static model type — fix typo or change model type (`{{with .Optional}}` suppresses this) |
| `GST005` | `{{range}}` target does not implement `IEnumerable` |
| `GST006` | Method must be `static partial` with a supported signature (`string` or `void` + `TextWriter`/`StringBuilder`) |
| `GST007` | Unknown function or wrong arity — add a matching `static` method on the containing `partial` class or check built-in arg count |
