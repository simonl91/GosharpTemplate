# GosharpTemplate
This is a lightweight, fast, easy to use, dependency free, Go-style templating library.
It is NOT a goal to implement all the features in available in Go Templates.
I do NOT think views/templates should be full of logic. Keep It Simple.

![Example 1](https://raw.githubusercontent.com/simonl91/GosharpTemplate/refs/heads/main/img/usage_example.png)

![Result 1](https://raw.githubusercontent.com/simonl91/GosharpTemplate/refs/heads/main/img/usage_example_result.png)

## Supported features so far:
- '-' to trim whitespace
- define
- block
- template
    - ```{{template "name" .}}``` passes data, ```{{template "name"}}``` passes null (like Go)
- pipelines
    - Data member access ex: 
      ```.Title```, ```.Address.Street```, ```.Items[0].Name```
    - Custom functions via `FuncMap` (passed through `TemplateOptions.Funcs`), ex:
      ```{{upper .Title}}```, ```{{if eq .Role "admin"}}...{{end}}```
- with
    - Like if, the else branch runs for empty values (see below)
- range
    - continue and break is NOT implemented yet
- Simple if statements 
    - Condition is a single data member, false if empty like in Go:
      null, false, 0, "" or an empty collection
    - {{else if}} is currently not supported, use nested ifs if needed

## Injection / HTML Escaping
By default, `new Template()` renders values unescaped (similar to Go's `text/template`).
For HTML rendering with untrusted data, use `Template.CreateHtml()` (or `new Template(new TemplateOptions { AutoEscapeHtml = true })`), which HTML-encodes `&`, `<`, `>`, `"`, and `'` in interpolated values.
Trusted pre-sanitized HTML fragments can bypass auto-escaping by wrapping them in `new RawHtml(html)`.

## Contribute
This is a hobby/learning project, and i have limited time to work on this.
If you are missing any features, or want to contribute please let me know by making a PR or an issue.
