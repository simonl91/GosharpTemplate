using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace GosharpTemplate.Generators
{
    [Generator(LanguageNames.CSharp)]
    public sealed class GoTemplateGenerator : IIncrementalGenerator
    {
        private const string GoTemplateAttributeMetadataName = "GosharpTemplate.GoTemplateAttribute";

        private sealed class AdditionalFileData : IEquatable<AdditionalFileData>
        {
            public string FullPath { get; }
            public string NormalizedPath { get; }
            public string FileName { get; }
            public string Content { get; }

            public AdditionalFileData(string fullPath, string content)
            {
                FullPath = fullPath;
                NormalizedPath = fullPath.Replace('\\', '/');
                FileName = Path.GetFileName(fullPath);
                Content = content;
            }

            public bool Equals(AdditionalFileData? other) =>
                other != null && FullPath == other.FullPath && Content == other.Content;

            public override bool Equals(object? obj) => Equals(obj as AdditionalFileData);

            public override int GetHashCode()
            {
                unchecked
                {
                    return ((FullPath?.GetHashCode() ?? 0) * 397) ^ (Content?.GetHashCode() ?? 0);
                }
            }
        }

        private sealed class MethodTarget
        {
            public IMethodSymbol Method { get; }
            public Location Location { get; }
            public string[] Files { get; }
            public string? Inline { get; }
            public string? Entry { get; }
            public bool AutoEscapeHtml { get; }
            public int MaxExecutionDepth { get; }
            public bool HotReload { get; }

            public MethodTarget(
                IMethodSymbol method,
                Location location,
                string[] files,
                string? inline,
                string? entry,
                bool autoEscapeHtml,
                int maxExecutionDepth,
                bool hotReload)
            {
                Method = method;
                Location = location;
                Files = files;
                Inline = inline;
                Entry = entry;
                AutoEscapeHtml = autoEscapeHtml;
                MaxExecutionDepth = maxExecutionDepth;
                HotReload = hotReload;
            }
        }

        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var additionalFiles = context.AdditionalTextsProvider
                .Select(static (file, ct) =>
                {
                    var text = file.GetText(ct)?.ToString() ?? string.Empty;
                    return new AdditionalFileData(file.Path, text);
                })
                .Collect();

            var targets = context.SyntaxProvider
                .ForAttributeWithMetadataName(
                    GoTemplateAttributeMetadataName,
                    predicate: static (node, _) => node is MethodDeclarationSyntax,
                    transform: static (ctx, _) => ExtractTarget(ctx))
                .Where(static t => t != null)
                .Select(static (t, _) => t!)
                .Collect();

            var combined = targets.Combine(additionalFiles).Combine(context.CompilationProvider);

            context.RegisterSourceOutput(combined, static (spc, pair) =>
            {
                var (methodTargets, files) = pair.Left;
                var compilation = pair.Right;
                if (methodTargets.IsDefaultOrEmpty)
                    return;

                Execute(spc, compilation, methodTargets, files);
            });
        }

        private static MethodTarget? ExtractTarget(GeneratorAttributeSyntaxContext ctx)
        {
            if (!(ctx.TargetSymbol is IMethodSymbol method))
                return null;

            var attr = ctx.Attributes.FirstOrDefault();
            if (attr == null)
                return null;

            var files = Array.Empty<string>();
            if (attr.ConstructorArguments.Length == 1)
            {
                var arg = attr.ConstructorArguments[0];
                if (arg.Kind == TypedConstantKind.Array && !arg.Values.IsDefault)
                {
                    files = arg.Values
                        .Select(v => v.Value as string)
                        .Where(s => !string.IsNullOrWhiteSpace(s))
                        .Select(s => s!)
                        .ToArray();
                }
            }

            string? inline = null;
            string? entry = null;
            var autoEscape = false;
            var maxDepth = 1000;
            var hotReload = true;

            foreach (var named in attr.NamedArguments)
            {
                switch (named.Key)
                {
                    case "Inline":
                        inline = named.Value.Value as string;
                        break;
                    case "Entry":
                        entry = named.Value.Value as string;
                        break;
                    case "AutoEscapeHtml":
                        if (named.Value.Value is bool b) autoEscape = b;
                        break;
                    case "MaxExecutionDepth":
                        if (named.Value.Value is int d) maxDepth = d;
                        break;
                    case "HotReload":
                        if (named.Value.Value is bool hr) hotReload = hr;
                        break;
                }
            }

            var location = ctx.TargetNode.GetLocation();
            return new MethodTarget(method, location, files, inline, entry, autoEscape, maxDepth, hotReload);
        }

        private static void Execute(
            SourceProductionContext spc,
            Compilation compilation,
            ImmutableArray<MethodTarget> targets,
            ImmutableArray<AdditionalFileData> files)
        {
            var grouped = targets.GroupBy(t => t.Method.ContainingType, SymbolEqualityComparer.Default);
            var hintCounter = 0;

            foreach (var group in grouped)
            {
                if (!(group.Key is INamedTypeSymbol containingType))
                    continue;

                var emitter = new TypeEmitter(spc, compilation, containingType, files);
                foreach (var target in group)
                {
                    emitter.EmitMethod(target);
                }

                var source = emitter.BuildSource();
                if (source != null)
                {
                    var safeName = SanitizeIdentifier(containingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
                    var hintName = $"{safeName}_{hintCounter++}.GoTemplate.g.cs";
                    spc.AddSource(hintName, source);
                }
            }
        }

        private static string SanitizeIdentifier(string name)
        {
            var sb = new StringBuilder(name.Length);
            for (var i = 0; i < name.Length; i++)
            {
                var c = name[i];
                sb.Append(char.IsLetterOrDigit(c) ? c : '_');
            }
            return sb.ToString();
        }

        private enum OutputKind
        {
            ReturnString,
            StringBuilderParam,
            TextWriterParam
        }

        private sealed class TypeEmitter
        {
            private readonly SourceProductionContext spc;
            private readonly Compilation compilation;
            private readonly INamedTypeSymbol containingType;
            private readonly ImmutableArray<AdditionalFileData> allFiles;

            private readonly INamedTypeSymbol? stringBuilderSymbol;
            private readonly INamedTypeSymbol? textWriterSymbol;
            private readonly INamedTypeSymbol? rawHtmlSymbol;
            private readonly INamedTypeSymbol? iEnumerableGenericSymbol;
            private readonly INamedTypeSymbol? iEnumerableSymbol;
            private readonly INamedTypeSymbol? iCollectionGenericSymbol;
            private readonly INamedTypeSymbol? iReadOnlyCollectionGenericSymbol;
            private readonly INamedTypeSymbol? iCollectionSymbol;
            private readonly INamedTypeSymbol? iListGenericSymbol;
            private readonly INamedTypeSymbol? iReadOnlyListGenericSymbol;
            private readonly INamedTypeSymbol? iListSymbol;
            private readonly INamedTypeSymbol? iDictionaryGenericSymbol;
            private readonly INamedTypeSymbol? iReadOnlyDictionaryGenericSymbol;
            private readonly INamedTypeSymbol? iDictionarySymbol;

            private readonly StringBuilder membersBuilder = new StringBuilder();
            private readonly StringBuilder helpersBuilder = new StringBuilder();
            private bool hasAnyEmitted;
            private int tempCounter;
            private int methodCounter;

            public TypeEmitter(
                SourceProductionContext spc,
                Compilation compilation,
                INamedTypeSymbol containingType,
                ImmutableArray<AdditionalFileData> allFiles)
            {
                this.spc = spc;
                this.compilation = compilation;
                this.containingType = containingType;
                this.allFiles = allFiles;

                stringBuilderSymbol = compilation.GetTypeByMetadataName("System.Text.StringBuilder");
                textWriterSymbol = compilation.GetTypeByMetadataName("System.IO.TextWriter");
                rawHtmlSymbol = compilation.GetTypeByMetadataName("GosharpTemplate.RawHtml");
                iEnumerableGenericSymbol = compilation.GetTypeByMetadataName("System.Collections.Generic.IEnumerable`1");
                iEnumerableSymbol = compilation.GetTypeByMetadataName("System.Collections.IEnumerable");
                iCollectionGenericSymbol = compilation.GetTypeByMetadataName("System.Collections.Generic.ICollection`1");
                iReadOnlyCollectionGenericSymbol = compilation.GetTypeByMetadataName("System.Collections.Generic.IReadOnlyCollection`1");
                iCollectionSymbol = compilation.GetTypeByMetadataName("System.Collections.ICollection");
                iListGenericSymbol = compilation.GetTypeByMetadataName("System.Collections.Generic.IList`1");
                iReadOnlyListGenericSymbol = compilation.GetTypeByMetadataName("System.Collections.Generic.IReadOnlyList`1");
                iListSymbol = compilation.GetTypeByMetadataName("System.Collections.IList");
                iDictionaryGenericSymbol = compilation.GetTypeByMetadataName("System.Collections.Generic.IDictionary`2");
                iReadOnlyDictionaryGenericSymbol = compilation.GetTypeByMetadataName("System.Collections.Generic.IReadOnlyDictionary`2");
                iDictionarySymbol = compilation.GetTypeByMetadataName("System.Collections.IDictionary");
            }

            public void EmitMethod(MethodTarget target)
            {
                var method = target.Method;

                if (!method.IsStatic || !method.IsPartialDefinition)
                {
                    spc.ReportDiagnostic(Diagnostic.Create(
                        Diagnostics.InvalidMethodSignature,
                        target.Location,
                        $"Method '{method.Name}' decorated with [GoTemplate] must be 'static partial'"));
                    return;
                }

                if (method.TypeParameters.Length > 0)
                {
                    spc.ReportDiagnostic(Diagnostic.Create(
                        Diagnostics.InvalidMethodSignature,
                        target.Location,
                        $"Method '{method.Name}' decorated with [GoTemplate] cannot declare generic type parameters"));
                    return;
                }

                if (!TryClassifySignature(method, out var outputKind, out var modelParam, out var outputParam, out var sigError))
                {
                    spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.InvalidMethodSignature, target.Location, sigError));
                    return;
                }

                var sources = new List<(string Name, string Content)>();
                var resolvedPaths = new List<string>();
                var relativeNames = new List<string>();
                var isFileBased = target.Inline == null;

                if (target.Inline != null)
                {
                    sources.Add(("__inline", target.Inline));
                }
                else
                {
                    if (target.Files.Length == 0)
                    {
                        spc.ReportDiagnostic(Diagnostic.Create(
                            Diagnostics.InvalidMethodSignature,
                            target.Location,
                            $"[GoTemplate] on '{method.Name}' must specify at least one file or set Inline"));
                        return;
                    }

                    foreach (var requested in target.Files)
                    {
                        var found = FindAdditionalFile(requested);
                        if (found == null)
                        {
                            spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.TemplateFileNotFound, target.Location, requested));
                            return;
                        }
                        sources.Add((found.FileName, found.Content));
                        resolvedPaths.Add(found.FullPath);
                        relativeNames.Add(requested);
                    }
                }

                if (!TemplateAstParser.TryParse(sources, out var parsedSet, out var parseError) || parsedSet == null)
                {
                    spc.ReportDiagnostic(Diagnostic.Create(
                        Diagnostics.TemplateParseError,
                        target.Location,
                        parseError!.TemplateName,
                        parseError.Line,
                        parseError.Column,
                        parseError.Message));
                    return;
                }

                var entryName = string.IsNullOrEmpty(target.Entry) ? sources[0].Name : target.Entry!;
                if (!parsedSet.Templates.ContainsKey(entryName))
                {
                    spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.TemplateNotFound, target.Location, entryName));
                    return;
                }

                var methodIdx = methodCounter++;
                var specializations = new Dictionary<(string TemplateName, string TypeKey), string>();
                var helperPrefix = $"__Render_{SanitizeIdentifier(method.Name)}_{methodIdx}";
                var modelType = modelParam?.Type;
                var hadCodegenError = false;

                string GetOrEmitSpecialization(string tplName, ITypeSymbol? dotType)
                {
                    var typeKey = dotType == null
                        ? "<null>"
                        : dotType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                    var key = (tplName, typeKey);
                    if (specializations.TryGetValue(key, out var existing))
                        return existing;

                    if (!parsedSet.Templates.TryGetValue(tplName, out var bodyNodes))
                    {
                        spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.TemplateNotFound, target.Location, tplName));
                        hadCodegenError = true;
                        return "__Missing";
                    }

                    var helperName = $"{helperPrefix}_{SanitizeIdentifier(tplName)}_{specializations.Count}";
                    specializations[key] = helperName;

                    var dotTypeDisplay = dotType == null
                        ? "object?"
                        : GetTypeDisplay(dotType);

                    var sb = new StringBuilder();
                    sb.Append("        private static void ").Append(helperName).Append("<TOutput>(")
                      .Append(dotTypeDisplay).Append(" __dot, ref TOutput __output, global::System.IFormatProvider __provider, int __depth)")
                      .AppendLine();
                    sb.AppendLine("            where TOutput : struct, global::GosharpTemplate.ITemplateOutput");
                    sb.AppendLine("        {");
                    if (target.MaxExecutionDepth > 0)
                    {
                        sb.Append("            if (__depth > ").Append(target.MaxExecutionDepth).Append(") global::GosharpTemplate.TemplateRuntime.ThrowMaxExecutionDepth(")
                          .Append(EscapeString(tplName)).Append(", ").Append(target.MaxExecutionDepth).AppendLine(");");
                    }

                    EmitNodeList(
                        sb,
                        indent: "            ",
                        bodyNodes,
                        tplName,
                        dotVar: "__dot",
                        dotType: dotType,
                        autoEscape: target.AutoEscapeHtml,
                        targetLocation: target.Location,
                        getOrEmitSpecialization: GetOrEmitSpecialization,
                        onError: () => hadCodegenError = true);

                    sb.AppendLine("        }");
                    sb.AppendLine();

                    helpersBuilder.Append(sb);
                    return helperName;
                }

                var entryHelper = GetOrEmitSpecialization(entryName, modelType);
                if (hadCodegenError)
                    return;

                hasAnyEmitted = true;

                // Emit optional #if DEBUG hot-reload metadata arrays (stripped in Release!)
                var emitHotReload = isFileBased && target.HotReload;
                var pathsField = $"s_HotReloadPaths_{methodIdx}";
                var namesField = $"s_HotReloadNames_{methodIdx}";
                if (emitHotReload)
                {
                    membersBuilder.AppendLine("#if DEBUG");
                    membersBuilder.Append("        private static readonly string[] ").Append(pathsField).Append(" = new string[] { ");
                    for (var i = 0; i < resolvedPaths.Count; i++)
                    {
                        if (i > 0) membersBuilder.Append(", ");
                        membersBuilder.Append(EscapeString(resolvedPaths[i]));
                    }
                    membersBuilder.AppendLine(" };");
                    membersBuilder.Append("        private static readonly string[] ").Append(namesField).Append(" = new string[] { ");
                    for (var i = 0; i < relativeNames.Count; i++)
                    {
                        if (i > 0) membersBuilder.Append(", ");
                        membersBuilder.Append(EscapeString(relativeNames[i]));
                    }
                    membersBuilder.AppendLine(" };");
                    membersBuilder.AppendLine("#endif");
                }

                // Emit partial method signature
                membersBuilder.Append("        ").Append(GetAccessibilityKeyword(method.DeclaredAccessibility))
                    .Append(" static partial ")
                    .Append(outputKind == OutputKind.ReturnString ? "string " : "void ")
                    .Append(EscapeIdentifier(method.Name)).Append('(');

                for (var i = 0; i < method.Parameters.Length; i++)
                {
                    if (i > 0) membersBuilder.Append(", ");
                    var p = method.Parameters[i];
                    membersBuilder.Append(GetTypeDisplay(p.Type)).Append(' ').Append(EscapeIdentifier(p.Name));
                }
                membersBuilder.AppendLine(")");
                membersBuilder.AppendLine("        {");

                var modelArgExpr = modelParam != null ? EscapeIdentifier(modelParam.Name) : "(object?)null";
                var cacheKey = $"{containingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}.{method.Name}#{methodIdx}";

                if (outputParam != null)
                {
                    var outName = EscapeIdentifier(outputParam.Name);
                    membersBuilder.Append("            if (").Append(outName).Append(" == null) throw new global::System.ArgumentNullException(")
                        .Append(EscapeString(outputParam.Name)).AppendLine(");");
                }

                if (emitHotReload)
                {
                    membersBuilder.AppendLine("#if DEBUG");
                    membersBuilder.AppendLine("            if (global::GosharpTemplate.TemplateHotReload.Enabled)");
                    membersBuilder.AppendLine("            {");
                    if (outputKind == OutputKind.ReturnString)
                    {
                        membersBuilder.Append("                return global::GosharpTemplate.TemplateRuntime.ExecuteHotReloadString(")
                            .Append(EscapeString(cacheKey)).Append(", ").Append(pathsField).Append(", ").Append(namesField).Append(", ")
                            .Append(EscapeString(entryName)).Append(", ").Append(target.AutoEscapeHtml ? "true" : "false").Append(", ")
                            .Append(target.MaxExecutionDepth).Append(", ").Append(modelArgExpr).AppendLine(");");
                    }
                    else
                    {
                        var outName = EscapeIdentifier(outputParam!.Name);
                        membersBuilder.Append("                global::GosharpTemplate.TemplateRuntime.ExecuteHotReload(")
                            .Append(EscapeString(cacheKey)).Append(", ").Append(pathsField).Append(", ").Append(namesField).Append(", ")
                            .Append(EscapeString(entryName)).Append(", ").Append(target.AutoEscapeHtml ? "true" : "false").Append(", ")
                            .Append(target.MaxExecutionDepth).Append(", ").Append(modelArgExpr).Append(", ").Append(outName).AppendLine(");");
                        membersBuilder.AppendLine("                return;");
                    }
                    membersBuilder.AppendLine("            }");
                    membersBuilder.AppendLine("#endif");
                }

                if (outputKind == OutputKind.ReturnString)
                {
                    membersBuilder.AppendLine("            var __sb = new global::System.Text.StringBuilder();");
                    membersBuilder.AppendLine("            var __output = new global::GosharpTemplate.StringBuilderOutput(__sb);");
                    membersBuilder.Append("            ").Append(entryHelper).Append('(').Append(modelArgExpr)
                        .AppendLine(", ref __output, global::System.Globalization.CultureInfo.InvariantCulture, 0);");
                    membersBuilder.AppendLine("            return __sb.ToString();");
                }
                else if (outputKind == OutputKind.StringBuilderParam)
                {
                    var outName = EscapeIdentifier(outputParam!.Name);
                    membersBuilder.Append("            var __output = new global::GosharpTemplate.StringBuilderOutput(").Append(outName).AppendLine(");");
                    membersBuilder.Append("            ").Append(entryHelper).Append('(').Append(modelArgExpr)
                        .AppendLine(", ref __output, global::System.Globalization.CultureInfo.InvariantCulture, 0);");
                }
                else
                {
                    var outName = EscapeIdentifier(outputParam!.Name);
                    membersBuilder.Append("            var __output = new global::GosharpTemplate.TextWriterOutput(").Append(outName).AppendLine(");");
                    membersBuilder.Append("            ").Append(entryHelper).Append('(').Append(modelArgExpr)
                        .AppendLine(", ref __output, global::System.Globalization.CultureInfo.InvariantCulture, 0);");
                }

                membersBuilder.AppendLine("        }");
                membersBuilder.AppendLine();
            }

            private void EmitNodeList(
                StringBuilder sb,
                string indent,
                List<AstNode> nodes,
                string currentTemplate,
                string dotVar,
                ITypeSymbol? dotType,
                bool autoEscape,
                Location targetLocation,
                Func<string, ITypeSymbol?, string> getOrEmitSpecialization,
                Action onError)
            {
                foreach (var node in nodes)
                {
                    switch (node)
                    {
                        case HtmlAstNode html:
                            sb.Append(indent).Append("__output.Write(").Append(EscapeString(html.Text)).AppendLine(");");
                            break;

                        case ExprAstNode exprNode:
                            EmitEvalExpr(
                                sb,
                                indent,
                                exprNode.Expr,
                                currentTemplate,
                                dotVar,
                                dotType,
                                allowMissing: false,
                                targetLocation,
                                onError,
                                onResolved: (valExpr, valType, isDefinitelyNull, innerIndent) =>
                                {
                                    if (!isDefinitelyNull)
                                        EmitWriteValue(sb, innerIndent, valExpr, valType, autoEscape);
                                });
                            break;

                        case IfAstNode ifNode:
                            {
                                var condVar = NextTemp("__if");
                                sb.Append(indent).Append("bool ").Append(condVar).AppendLine(" = false;");
                                EmitEvalExpr(
                                    sb,
                                    indent,
                                    ifNode.Condition,
                                    currentTemplate,
                                    dotVar,
                                    dotType,
                                    allowMissing: false,
                                    targetLocation,
                                    onError,
                                    onResolved: (valExpr, valType, isDefinitelyNull, innerIndent) =>
                                    {
                                        if (!isDefinitelyNull)
                                        {
                                            sb.Append(innerIndent).Append(condVar).Append(" = ")
                                              .Append(BuildTruthyExpression(valExpr, valType)).AppendLine(";");
                                        }
                                    });

                                sb.Append(indent).Append("if (").Append(condVar).AppendLine(")");
                                sb.Append(indent).AppendLine("{");
                                EmitNodeList(sb, indent + "    ", ifNode.TrueBranch, currentTemplate, dotVar, dotType, autoEscape, targetLocation, getOrEmitSpecialization, onError);
                                sb.Append(indent).AppendLine("}");
                                if (ifNode.FalseBranch.Count > 0)
                                {
                                    sb.Append(indent).AppendLine("else");
                                    sb.Append(indent).AppendLine("{");
                                    EmitNodeList(sb, indent + "    ", ifNode.FalseBranch, currentTemplate, dotVar, dotType, autoEscape, targetLocation, getOrEmitSpecialization, onError);
                                    sb.Append(indent).AppendLine("}");
                                }
                            }
                            break;

                        case WithAstNode withNode:
                            {
                                var hasElse = withNode.FalseBranch.Count > 0;
                                var matchedVar = hasElse ? NextTemp("__withOk") : null;
                                if (hasElse)
                                    sb.Append(indent).Append("bool ").Append(matchedVar).AppendLine(" = false;");
                                EmitEvalExpr(
                                    sb,
                                    indent,
                                    withNode.Target,
                                    currentTemplate,
                                    dotVar,
                                    dotType,
                                    allowMissing: true,
                                    targetLocation,
                                    onError,
                                    onResolved: (valExpr, valType, isDefinitelyNull, innerIndent) =>
                                    {
                                        if (!isDefinitelyNull)
                                        {
                                            var withValVar = NextTemp("__w");
                                            sb.Append(innerIndent).Append("var ").Append(withValVar).Append(" = ").Append(valExpr).AppendLine(";");
                                            sb.Append(innerIndent).Append("if (").Append(BuildTruthyExpression(withValVar, valType)).AppendLine(")");
                                            sb.Append(innerIndent).AppendLine("{");
                                            if (hasElse)
                                                sb.Append(innerIndent).Append("    ").Append(matchedVar).AppendLine(" = true;");
                                            EmitNodeList(sb, innerIndent + "    ", withNode.TrueBranch, currentTemplate, withValVar, valType, autoEscape, targetLocation, getOrEmitSpecialization, onError);
                                            sb.Append(innerIndent).AppendLine("}");
                                        }
                                    });

                                if (hasElse)
                                {
                                    sb.Append(indent).Append("if (!").Append(matchedVar).AppendLine(")");
                                    sb.Append(indent).AppendLine("{");
                                    EmitNodeList(sb, indent + "    ", withNode.FalseBranch, currentTemplate, dotVar, dotType, autoEscape, targetLocation, getOrEmitSpecialization, onError);
                                    sb.Append(indent).AppendLine("}");
                                }
                            }
                            break;

                        case BreakAstNode _:
                            sb.Append(indent).AppendLine("break;");
                            break;

                        case ContinueAstNode _:
                            sb.Append(indent).AppendLine("continue;");
                            break;

                        case RangeAstNode rangeNode:
                            {
                                var hasElse = rangeNode.ElseBranch.Count > 0;
                                var ranVar = hasElse ? NextTemp("__ran") : null;
                                if (hasElse)
                                    sb.Append(indent).Append("bool ").Append(ranVar).AppendLine(" = false;");

                                EmitEvalExpr(
                                    sb,
                                    indent,
                                    rangeNode.Sequence,
                                    currentTemplate,
                                    dotVar,
                                    dotType,
                                    allowMissing: false,
                                    targetLocation,
                                    onError,
                                    onResolved: (valExpr, valType, isDefinitelyNull, innerIndent) =>
                                    {
                                        if (isDefinitelyNull || valType == null)
                                            return;

                                        var seqVar = NextTemp("__seq");
                                        if (valType.SpecialType == SpecialType.System_Object)
                                        {
                                            sb.Append(innerIndent).Append("var ").Append(seqVar).Append(" = ").Append(valExpr).AppendLine(";");
                                            sb.Append(innerIndent).Append("if (").Append(seqVar).AppendLine(" != null)");
                                            sb.Append(innerIndent).AppendLine("{");
                                            sb.Append(innerIndent).Append("    if (!(").Append(seqVar).Append(" is global::System.Collections.IEnumerable ").Append(seqVar).AppendLine("_e))");
                                            sb.Append(innerIndent).Append("        throw new global::GosharpTemplate.TemplateExecutionException(")
                                              .Append(EscapeString($"'{rangeNode.Sequence.DisplayName}' needs to implement IEnumerable to be used in range expression."))
                                              .Append(", ").Append(EscapeString(currentTemplate)).Append(", ").Append(EscapeString(rangeNode.Sequence.DisplayName)).AppendLine(");");
                                            var itemVar = NextTemp("__item");
                                            sb.Append(innerIndent).Append("    foreach (var ").Append(itemVar).Append(" in ").Append(seqVar).AppendLine("_e)");
                                            sb.Append(innerIndent).AppendLine("    {");
                                            if (hasElse)
                                                sb.Append(innerIndent).Append("        ").Append(ranVar).AppendLine(" = true;");
                                            EmitNodeList(sb, innerIndent + "        ", rangeNode.Body, currentTemplate, itemVar, compilation.GetSpecialType(SpecialType.System_Object), autoEscape, targetLocation, getOrEmitSpecialization, onError);
                                            sb.Append(innerIndent).AppendLine("    }");
                                            sb.Append(innerIndent).AppendLine("}");
                                            return;
                                        }

                                        if (!TryGetEnumerableElementType(valType, out var elemType))
                                        {
                                            spc.ReportDiagnostic(Diagnostic.Create(
                                                Diagnostics.NotEnumerable,
                                                targetLocation,
                                                rangeNode.Sequence.DisplayName,
                                                valType.ToDisplayString()));
                                            onError();
                                            return;
                                        }

                                        sb.Append(innerIndent).Append("var ").Append(seqVar).Append(" = ").Append(valExpr).AppendLine(";");
                                        var needsNullCheck = !valType.IsValueType || IsNullableValueType(valType);
                                        var loopIndent = innerIndent;
                                        if (needsNullCheck)
                                        {
                                            sb.Append(innerIndent).Append("if (").Append(seqVar).AppendLine(" != null)");
                                            sb.Append(innerIndent).AppendLine("{");
                                            loopIndent = innerIndent + "    ";
                                        }

                                        var iterVar = NextTemp("__item");
                                        sb.Append(loopIndent).Append("foreach (var ").Append(iterVar).Append(" in ").Append(seqVar).AppendLine(")");
                                        sb.Append(loopIndent).AppendLine("{");
                                        if (hasElse)
                                            sb.Append(loopIndent).Append("    ").Append(ranVar).AppendLine(" = true;");
                                        EmitNodeList(sb, loopIndent + "    ", rangeNode.Body, currentTemplate, iterVar, elemType, autoEscape, targetLocation, getOrEmitSpecialization, onError);
                                        sb.Append(loopIndent).AppendLine("}");

                                        if (needsNullCheck)
                                        {
                                            sb.Append(innerIndent).AppendLine("}");
                                        }
                                    });

                                if (hasElse)
                                {
                                    sb.Append(indent).Append("if (!").Append(ranVar).AppendLine(")");
                                    sb.Append(indent).AppendLine("{");
                                    EmitNodeList(sb, indent + "    ", rangeNode.ElseBranch, currentTemplate, dotVar, dotType, autoEscape, targetLocation, getOrEmitSpecialization, onError);
                                    sb.Append(indent).AppendLine("}");
                                }
                            }
                            break;

                        case BlockAstNode blockNode:
                            {
                                var called = false;
                                EmitEvalExpr(
                                    sb,
                                    indent,
                                    blockNode.DataExpr,
                                    currentTemplate,
                                    dotVar,
                                    dotType,
                                    allowMissing: false,
                                    targetLocation,
                                    onError,
                                    onResolved: (valExpr, valType, isDefinitelyNull, innerIndent) =>
                                    {
                                        called = true;
                                        var helper = getOrEmitSpecialization(blockNode.Name, isDefinitelyNull ? null : valType);
                                        sb.Append(innerIndent).Append(helper).Append('(')
                                          .Append(isDefinitelyNull ? "(object?)null" : valExpr)
                                          .AppendLine(", ref __output, __provider, __depth + 1);");
                                    });
                                // If an intermediate null guard prevented calling onResolved inside the block,
                                // Go still invokes the block template with null data
                                if (!called)
                                {
                                    var helper = getOrEmitSpecialization(blockNode.Name, null);
                                    sb.Append(indent).Append(helper).AppendLine("((object?)null, ref __output, __provider, __depth + 1);");
                                }
                            }
                            break;

                        case TemplateCallAstNode callNode:
                            {
                                if (callNode.DataExpr == null)
                                {
                                    var helper = getOrEmitSpecialization(callNode.Name, null);
                                    sb.Append(indent).Append(helper).AppendLine("((object?)null, ref __output, __provider, __depth + 1);");
                                }
                                else
                                {
                                    EmitEvalExprWithNullFallback(
                                        sb,
                                        indent,
                                        callNode.DataExpr,
                                        currentTemplate,
                                        dotVar,
                                        dotType,
                                        targetLocation,
                                        onError,
                                        onResolved: (valExpr, valType, innerIndent) =>
                                        {
                                            var helper = getOrEmitSpecialization(callNode.Name, valType);
                                            sb.Append(innerIndent).Append(helper).Append('(').Append(valExpr)
                                              .AppendLine(", ref __output, __provider, __depth + 1);");
                                        },
                                        onNullShortCircuit: innerIndent =>
                                        {
                                            var helper = getOrEmitSpecialization(callNode.Name, null);
                                            sb.Append(innerIndent).Append(helper).AppendLine("((object?)null, ref __output, __provider, __depth + 1);");
                                        });
                                }
                            }
                            break;
                    }
                }
            }

            private void EmitEvalExprWithNullFallback(
                StringBuilder sb,
                string indent,
                AstExpr expr,
                string currentTemplate,
                string dotVar,
                ITypeSymbol? dotType,
                Location targetLocation,
                Action onError,
                Action<string, ITypeSymbol?, string> onResolved,
                Action<string> onNullShortCircuit)
            {
                var invokedFlag = NextTemp("__inv");
                sb.Append(indent).Append("bool ").Append(invokedFlag).AppendLine(" = false;");
                EmitEvalExpr(
                    sb,
                    indent,
                    expr,
                    currentTemplate,
                    dotVar,
                    dotType,
                    allowMissing: false,
                    targetLocation,
                    onError,
                    onResolved: (valExpr, valType, isDefinitelyNull, innerIndent) =>
                    {
                        sb.Append(innerIndent).Append(invokedFlag).AppendLine(" = true;");
                        if (isDefinitelyNull)
                            onNullShortCircuit(innerIndent);
                        else
                            onResolved(valExpr, valType, innerIndent);
                    });
                sb.Append(indent).Append("if (!").Append(invokedFlag).AppendLine(")");
                sb.Append(indent).AppendLine("{");
                onNullShortCircuit(indent + "    ");
                sb.Append(indent).AppendLine("}");
            }

            private void EmitEvalExpr(
                StringBuilder sb,
                string indent,
                AstExpr expr,
                string currentTemplate,
                string dotVar,
                ITypeSymbol? dotType,
                bool allowMissing,
                Location targetLocation,
                Action onError,
                Action<string, ITypeSymbol?, bool, string> onResolved)
            {
                if (expr.IsFuncCall)
                {
                    EmitFuncCall(sb, indent, expr.FuncCall!, currentTemplate, dotVar, dotType, targetLocation, onError, onResolved);
                    return;
                }

                EmitPathAccess(sb, indent, expr.Path!, currentTemplate, dotVar, dotType, allowMissing, targetLocation, onError, onResolved);
            }

            private void EmitFuncCall(
                StringBuilder sb,
                string indent,
                AstFuncCall call,
                string currentTemplate,
                string dotVar,
                ITypeSymbol? dotType,
                Location targetLocation,
                Action onError,
                Action<string, ITypeSymbol?, bool, string> onResolved)
            {
                var method = FindHelperMethod(call.FuncName, call.Args.Length);
                if (method == null)
                {
                    if (TryEmitBuiltinFunc(sb, indent, call, currentTemplate, dotVar, dotType, targetLocation, onError, onResolved))
                        return;

                    spc.ReportDiagnostic(Diagnostic.Create(
                        Diagnostics.FunctionNotFound,
                        targetLocation,
                        call.FuncName,
                        call.Args.Length,
                        containingType.Name));
                    onError();
                    return;
                }

                var argExprs = new string[call.Args.Length];
                var argLines = new List<string>();
                var failed = false;

                for (var i = 0; i < call.Args.Length; i++)
                {
                    var arg = call.Args[i];
                    var paramType = i < method.Parameters.Length
                        ? method.Parameters[i].Type
                        : compilation.GetSpecialType(SpecialType.System_Object);

                    if (!arg.IsPath)
                    {
                        argExprs[i] = FormatLiteral(arg.Literal);
                    }
                    else
                    {
                        var argVar = NextTemp("__arg");
                        var argTypeDisplay = GetTypeDisplay(paramType);
                        var argSb = new StringBuilder();
                        argSb.Append(indent).Append(argTypeDisplay).Append(' ').Append(argVar).AppendLine(" = default!;");
                        EmitPathAccess(
                            argSb,
                            indent,
                            arg.Path!,
                            currentTemplate,
                            dotVar,
                            dotType,
                            allowMissing: false,
                            targetLocation,
                            () => { failed = true; onError(); },
                            onResolved: (valExpr, valType, isDefinitelyNull, innerIndent) =>
                            {
                                if (!isDefinitelyNull)
                                {
                                    argSb.Append(innerIndent).Append(argVar).Append(" = ").Append(valExpr).AppendLine(";");
                                }
                            });
                        argLines.Add(argSb.ToString());
                        argExprs[i] = argVar;
                    }
                }

                if (failed)
                    return;

                foreach (var line in argLines)
                    sb.Append(line);

                var resVar = NextTemp("__fn");
                sb.Append(indent).Append("var ").Append(resVar).Append(" = ")
                  .Append(EscapeIdentifier(method.Name)).Append('(')
                  .Append(string.Join(", ", argExprs)).AppendLine(");");
                onResolved(resVar, method.ReturnType, false, indent);
            }

            private bool TryEmitBuiltinFunc(
                StringBuilder sb,
                string indent,
                AstFuncCall call,
                string currentTemplate,
                string dotVar,
                ITypeSymbol? dotType,
                Location targetLocation,
                Action onError,
                Action<string, ITypeSymbol?, bool, string> onResolved)
            {
                switch (call.FuncName)
                {
                    case "not":
                        if (call.Args.Length != 1) return false;
                        EmitBuiltinNot(sb, indent, call.Args[0], currentTemplate, dotVar, dotType, targetLocation, onError, onResolved);
                        return true;
                    case "len":
                        if (call.Args.Length != 1) return false;
                        EmitBuiltinLen(sb, indent, call.Args[0], currentTemplate, dotVar, dotType, targetLocation, onError, onResolved);
                        return true;
                    case "and":
                        if (call.Args.Length < 1) return false;
                        EmitBuiltinAndOr(sb, indent, call.Args, isAnd: true, currentTemplate, dotVar, dotType, targetLocation, onError, onResolved);
                        return true;
                    case "or":
                        if (call.Args.Length < 1) return false;
                        EmitBuiltinAndOr(sb, indent, call.Args, isAnd: false, currentTemplate, dotVar, dotType, targetLocation, onError, onResolved);
                        return true;
                    case "eq":
                        if (call.Args.Length < 2) return false;
                        EmitBuiltinEqNe(sb, indent, call.Args, negate: false, currentTemplate, dotVar, dotType, targetLocation, onError, onResolved);
                        return true;
                    case "ne":
                        if (call.Args.Length != 2) return false;
                        EmitBuiltinEqNe(sb, indent, call.Args, negate: true, currentTemplate, dotVar, dotType, targetLocation, onError, onResolved);
                        return true;
                    case "lt":
                    case "le":
                    case "gt":
                    case "ge":
                        if (call.Args.Length != 2) return false;
                        EmitBuiltinCompare(sb, indent, call.FuncName, call.Args[0], call.Args[1], currentTemplate, dotVar, dotType, targetLocation, onError, onResolved);
                        return true;
                    default:
                        return false;
                }
            }

            private readonly struct EvalArgInfo
            {
                public readonly string Expr;
                public readonly ITypeSymbol? Type;
                public readonly bool IsLiteralNull;

                public EvalArgInfo(string expr, ITypeSymbol? type, bool isLiteralNull)
                {
                    Expr = expr;
                    Type = type;
                    IsLiteralNull = isLiteralNull;
                }
            }

            private bool TryEvalBuiltinArg(
                StringBuilder sb,
                string indent,
                AstFuncArg arg,
                string currentTemplate,
                string dotVar,
                ITypeSymbol? dotType,
                Location targetLocation,
                Action onError,
                out EvalArgInfo info)
            {
                if (!arg.IsPath)
                {
                    if (arg.Literal == null)
                    {
                        info = new EvalArgInfo("(object?)null", null, isLiteralNull: true);
                        return true;
                    }
                    var litType = GetLiteralType(arg.Literal);
                    info = new EvalArgInfo(FormatLiteral(arg.Literal), litType, isLiteralNull: false);
                    return true;
                }

                // Evaluate path: capture resolved expression & type; if nested inside null/TryGetValue guard,
                // store into a nullable/object temp so short-circuit leaves null rather than default(int).
                var pathSb = new StringBuilder();
                var failed = false;
                ITypeSymbol? resolvedType = null;
                var resolvedDirect = false;
                string? directExpr = null;
                var wasDefinitelyNull = false;

                EmitPathAccess(
                    pathSb,
                    indent,
                    arg.Path!,
                    currentTemplate,
                    dotVar,
                    dotType,
                    allowMissing: false,
                    targetLocation,
                    () => { failed = true; onError(); },
                    onResolved: (valExpr, valType, isDefinitelyNull, innerIndent) =>
                    {
                        resolvedType = valType;
                        wasDefinitelyNull = isDefinitelyNull;
                        if (innerIndent == indent && !isDefinitelyNull)
                        {
                            resolvedDirect = true;
                            directExpr = valExpr;
                        }
                    });

                if (failed)
                {
                    info = default;
                    return false;
                }

                if (wasDefinitelyNull)
                {
                    info = new EvalArgInfo("(object?)null", null, isLiteralNull: true);
                    return true;
                }

                if (resolvedDirect && directExpr != null)
                {
                    sb.Append(pathSb);
                    info = new EvalArgInfo(directExpr, resolvedType, isLiteralNull: false);
                    return true;
                }

                // Path had an intermediate null/TryGetValue guard: emit again into a nullable temp so missing/null becomes null
                var nullableType = MakeNullableTypeSymbol(resolvedType);
                var tempVar = NextTemp("__barg");
                var tempTypeStr = nullableType == null ? "object?" : GetNullableTypeDisplay(resolvedType!);
                sb.Append(indent).Append(tempTypeStr).Append(' ').Append(tempVar).AppendLine(" = null;");
                EmitPathAccess(
                    sb,
                    indent,
                    arg.Path!,
                    currentTemplate,
                    dotVar,
                    dotType,
                    allowMissing: false,
                    targetLocation,
                    onError,
                    onResolved: (valExpr, _, isDefNull, innerIndent) =>
                    {
                        if (!isDefNull)
                            sb.Append(innerIndent).Append(tempVar).Append(" = ").Append(valExpr).AppendLine(";");
                    });

                info = new EvalArgInfo(tempVar, nullableType, isLiteralNull: false);
                return true;
            }

            private ITypeSymbol? MakeNullableTypeSymbol(ITypeSymbol? type)
            {
                if (type == null) return null;
                if (!type.IsValueType || IsNullableValueType(type)) return type;
                var nullableDef = compilation.GetSpecialType(SpecialType.System_Nullable_T);
                return nullableDef.Construct(type);
            }

            private static string GetNullableTypeDisplay(ITypeSymbol type)
            {
                var display = GetTypeDisplay(type);
                if (type.IsValueType)
                    return IsNullableValueType(type) ? display : display + "?";
                return display.EndsWith("?", StringComparison.Ordinal) ? display : display + "?";
            }

            private ITypeSymbol GetLiteralType(object literal)
            {
                switch (literal)
                {
                    case string _: return compilation.GetSpecialType(SpecialType.System_String);
                    case bool _: return compilation.GetSpecialType(SpecialType.System_Boolean);
                    case int _: return compilation.GetSpecialType(SpecialType.System_Int32);
                    case long _: return compilation.GetSpecialType(SpecialType.System_Int64);
                    case double _: return compilation.GetSpecialType(SpecialType.System_Double);
                    default: return compilation.GetSpecialType(SpecialType.System_Object);
                }
            }

            private void EmitBuiltinNot(
                StringBuilder sb,
                string indent,
                AstFuncArg arg,
                string currentTemplate,
                string dotVar,
                ITypeSymbol? dotType,
                Location targetLocation,
                Action onError,
                Action<string, ITypeSymbol?, bool, string> onResolved)
            {
                if (!TryEvalBuiltinArg(sb, indent, arg, currentTemplate, dotVar, dotType, targetLocation, onError, out var a))
                    return;

                var resVar = NextTemp("__not");
                var cond = a.IsLiteralNull ? "false" : BuildTruthyExpression(a.Expr, a.Type);
                sb.Append(indent).Append("bool ").Append(resVar).Append(" = !(").Append(cond).AppendLine(");");
                onResolved(resVar, compilation.GetSpecialType(SpecialType.System_Boolean), false, indent);
            }

            private void EmitBuiltinLen(
                StringBuilder sb,
                string indent,
                AstFuncArg arg,
                string currentTemplate,
                string dotVar,
                ITypeSymbol? dotType,
                Location targetLocation,
                Action onError,
                Action<string, ITypeSymbol?, bool, string> onResolved)
            {
                if (!TryEvalBuiltinArg(sb, indent, arg, currentTemplate, dotVar, dotType, targetLocation, onError, out var a))
                    return;

                var intType = compilation.GetSpecialType(SpecialType.System_Int32);
                var resVar = NextTemp("__len");

                if (a.IsLiteralNull || a.Type == null)
                {
                    sb.Append(indent).Append("int ").Append(resVar).AppendLine(" = 0;");
                    onResolved(resVar, intType, false, indent);
                    return;
                }

                var t = a.Type;
                if (t.SpecialType == SpecialType.System_String)
                {
                    sb.Append(indent).Append("int ").Append(resVar).Append(" = ").Append(a.Expr).AppendLine("?.Length ?? 0;");
                }
                else if (rawHtmlSymbol != null && SymbolEqualityComparer.Default.Equals(t, rawHtmlSymbol))
                {
                    sb.Append(indent).Append("int ").Append(resVar).Append(" = ").Append(a.Expr).AppendLine(".Value?.Length ?? 0;");
                }
                else if (t is IArrayTypeSymbol)
                {
                    sb.Append(indent).Append("int ").Append(resVar).Append(" = ").Append(a.Expr).AppendLine("?.Length ?? 0;");
                }
                else if (ImplementsGenericInterface(t, iCollectionGenericSymbol, out _) ||
                         ImplementsGenericInterface(t, iReadOnlyCollectionGenericSymbol, out _) ||
                         ImplementsInterface(t, iCollectionSymbol))
                {
                    sb.Append(indent).Append("int ").Append(resVar).Append(" = ")
                      .Append(t.IsValueType ? $"{a.Expr}.Count" : $"{a.Expr}?.Count ?? 0").AppendLine(";");
                }
                else if (t.SpecialType == SpecialType.System_Object || ImplementsInterface(t, iEnumerableSymbol))
                {
                    sb.Append(indent).Append("int ").Append(resVar).Append(" = global::GosharpTemplate.TemplateRuntime.BuiltinLen((object?)")
                      .Append(a.Expr).AppendLine(");");
                }
                else
                {
                    spc.ReportDiagnostic(Diagnostic.Create(
                        Diagnostics.FunctionNotFound,
                        targetLocation,
                        "len",
                        1,
                        containingType.Name));
                    onError();
                    return;
                }

                onResolved(resVar, intType, false, indent);
            }

            private void EmitBuiltinAndOr(
                StringBuilder sb,
                string indent,
                AstFuncArg[] args,
                bool isAnd,
                string currentTemplate,
                string dotVar,
                ITypeSymbol? dotType,
                Location targetLocation,
                Action onError,
                Action<string, ITypeSymbol?, bool, string> onResolved)
            {
                var evaluated = new EvalArgInfo[args.Length];
                for (var i = 0; i < args.Length; i++)
                {
                    if (!TryEvalBuiltinArg(sb, indent, args[i], currentTemplate, dotVar, dotType, targetLocation, onError, out evaluated[i]))
                        return;
                }

                // Check if all args share one non-null static type (avoids boxing!)
                ITypeSymbol? commonType = evaluated[0].Type;
                var allSameType = commonType != null && !evaluated[0].IsLiteralNull;
                for (var i = 1; allSameType && i < evaluated.Length; i++)
                {
                    if (evaluated[i].IsLiteralNull || !SymbolEqualityComparer.Default.Equals(evaluated[i].Type, commonType))
                        allSameType = false;
                }

                var resVar = NextTemp(isAnd ? "__and" : "__or");
                var resType = allSameType ? commonType! : compilation.GetSpecialType(SpecialType.System_Object);
                var resTypeDisplay = allSameType ? GetTypeDisplay(resType) : "object?";

                sb.Append(indent).Append(resTypeDisplay).Append(' ').Append(resVar).Append(" = ")
                  .Append(allSameType ? evaluated[0].Expr : $"(object?){evaluated[0].Expr}").AppendLine(";");

                for (var i = 1; i < evaluated.Length; i++)
                {
                    var cond = BuildTruthyExpression(resVar, resType);
                    sb.Append(indent).Append("if (").Append(isAnd ? cond : $"!({cond})").AppendLine(")");
                    sb.Append(indent).Append("    ").Append(resVar).Append(" = ")
                      .Append(allSameType ? evaluated[i].Expr : $"(object?){evaluated[i].Expr}").AppendLine(";");
                }

                onResolved(resVar, resType, false, indent);
            }

            private void EmitBuiltinEqNe(
                StringBuilder sb,
                string indent,
                AstFuncArg[] args,
                bool negate,
                string currentTemplate,
                string dotVar,
                ITypeSymbol? dotType,
                Location targetLocation,
                Action onError,
                Action<string, ITypeSymbol?, bool, string> onResolved)
            {
                var evaluated = new EvalArgInfo[args.Length];
                for (var i = 0; i < args.Length; i++)
                {
                    if (!TryEvalBuiltinArg(sb, indent, args[i], currentTemplate, dotVar, dotType, targetLocation, onError, out evaluated[i]))
                        return;
                }

                var resVar = NextTemp(negate ? "__ne" : "__eq");
                var parts = new string[evaluated.Length - 1];
                for (var i = 1; i < evaluated.Length; i++)
                {
                    parts[i - 1] = BuildEqualityExpr(evaluated[0], evaluated[i]);
                }

                var combined = parts.Length == 1 ? parts[0] : "(" + string.Join(" || ", parts) + ")";
                sb.Append(indent).Append("bool ").Append(resVar).Append(" = ")
                  .Append(negate ? $"!({combined})" : combined).AppendLine(";");
                onResolved(resVar, compilation.GetSpecialType(SpecialType.System_Boolean), false, indent);
            }

            private static string BuildEqualityExpr(EvalArgInfo a, EvalArgInfo b)
            {
                if (!a.IsLiteralNull && !b.IsLiteralNull && a.Type != null && b.Type != null &&
                    SymbolEqualityComparer.Default.Equals(a.Type, b.Type))
                {
                    if (a.Type.SpecialType == SpecialType.System_String)
                        return $"string.Equals({a.Expr}, {b.Expr}, global::System.StringComparison.Ordinal)";
                    if (a.Type.SpecialType == SpecialType.System_Boolean || IsPrimitiveNumeric(a.Type))
                        return $"({a.Expr} == {b.Expr})";
                }
                return $"global::GosharpTemplate.TemplateRuntime.AreEqual((object?){a.Expr}, (object?){b.Expr})";
            }

            private void EmitBuiltinCompare(
                StringBuilder sb,
                string indent,
                string op,
                AstFuncArg leftArg,
                AstFuncArg rightArg,
                string currentTemplate,
                string dotVar,
                ITypeSymbol? dotType,
                Location targetLocation,
                Action onError,
                Action<string, ITypeSymbol?, bool, string> onResolved)
            {
                if (!TryEvalBuiltinArg(sb, indent, leftArg, currentTemplate, dotVar, dotType, targetLocation, onError, out var a))
                    return;
                if (!TryEvalBuiltinArg(sb, indent, rightArg, currentTemplate, dotVar, dotType, targetLocation, onError, out var b))
                    return;

                var csharpOp = op switch
                {
                    "lt" => "<",
                    "le" => "<=",
                    "gt" => ">",
                    _ => ">="
                };

                string expr;
                if (!a.IsLiteralNull && !b.IsLiteralNull && a.Type != null && b.Type != null &&
                    SymbolEqualityComparer.Default.Equals(a.Type, b.Type))
                {
                    if (IsPrimitiveNumeric(a.Type))
                        expr = $"({a.Expr} {csharpOp} {b.Expr})";
                    else if (a.Type.SpecialType == SpecialType.System_String)
                        expr = $"(string.CompareOrdinal({a.Expr}, {b.Expr}) {csharpOp} 0)";
                    else
                        expr = $"(global::GosharpTemplate.TemplateRuntime.CompareValues((object?){a.Expr}, (object?){b.Expr}, {EscapeString(op)}) {csharpOp} 0)";
                }
                else
                {
                    expr = $"(global::GosharpTemplate.TemplateRuntime.CompareValues((object?){a.Expr}, (object?){b.Expr}, {EscapeString(op)}) {csharpOp} 0)";
                }

                var resVar = NextTemp("__cmp");
                sb.Append(indent).Append("bool ").Append(resVar).Append(" = ").Append(expr).AppendLine(";");
                onResolved(resVar, compilation.GetSpecialType(SpecialType.System_Boolean), false, indent);
            }

            private static bool IsPrimitiveNumeric(ITypeSymbol type)
            {
                switch (type.SpecialType)
                {
                    case SpecialType.System_SByte:
                    case SpecialType.System_Byte:
                    case SpecialType.System_Int16:
                    case SpecialType.System_UInt16:
                    case SpecialType.System_Int32:
                    case SpecialType.System_UInt32:
                    case SpecialType.System_Int64:
                    case SpecialType.System_UInt64:
                    case SpecialType.System_Single:
                    case SpecialType.System_Double:
                    case SpecialType.System_Decimal:
                        return true;
                    default:
                        return false;
                }
            }

            private IMethodSymbol? FindHelperMethod(string name, int argCount)
            {
                IMethodSymbol? variadicFallback = null;
                foreach (var member in containingType.GetMembers(name))
                {
                    if (!(member is IMethodSymbol m) || !m.IsStatic || m.ReturnsVoid)
                        continue;
                    if (m.Parameters.Length == argCount)
                        return m;
                    if (m.Parameters.Length == 1 && m.Parameters[0].IsParams)
                        variadicFallback = m;
                }
                return variadicFallback;
            }

            private void EmitPathAccess(
                StringBuilder sb,
                string indent,
                AstPath path,
                string currentTemplate,
                string dotVar,
                ITypeSymbol? dotType,
                bool allowMissing,
                Location targetLocation,
                Action onError,
                Action<string, ITypeSymbol?, bool, string> onResolved)
            {
                if (path.IsRoot)
                {
                    onResolved(dotVar, dotType, dotType == null, indent);
                    return;
                }

                if (dotType == null)
                {
                    if (allowMissing)
                    {
                        onResolved("(object?)null", null, true, indent);
                        return;
                    }
                    sb.Append(indent).Append("global::GosharpTemplate.TemplateRuntime.ThrowNullRoot(")
                      .Append(EscapeString(currentTemplate)).Append(", ").Append(EscapeString(path.RawPath)).AppendLine(");");
                    return;
                }

                var openBraces = 0;
                var curIndent = indent;
                var curExpr = dotVar;
                ITypeSymbol curType = dotType;

                // Root null check for segment 0
                if (!curType.IsValueType)
                {
                    if (allowMissing)
                    {
                        sb.Append(curIndent).Append("if (").Append(curExpr).AppendLine(" != null)");
                        sb.Append(curIndent).AppendLine("{");
                        curIndent += "    ";
                        openBraces++;
                    }
                    else
                    {
                        sb.Append(curIndent).Append("if (").Append(curExpr).Append(" == null) global::GosharpTemplate.TemplateRuntime.ThrowNullRoot(")
                          .Append(EscapeString(currentTemplate)).Append(", ").Append(EscapeString(path.RawPath)).AppendLine(");");
                    }
                }
                else if (IsNullableValueType(curType, out var rootUnderlying))
                {
                    if (allowMissing)
                    {
                        sb.Append(curIndent).Append("if (").Append(curExpr).AppendLine(".HasValue)");
                        sb.Append(curIndent).AppendLine("{");
                        curIndent += "    ";
                        openBraces++;
                        var uVar = NextTemp("__u");
                        sb.Append(curIndent).Append("var ").Append(uVar).Append(" = ").Append(curExpr).AppendLine(".Value;");
                        curExpr = uVar;
                        curType = rootUnderlying!;
                    }
                    else
                    {
                        sb.Append(curIndent).Append("if (!").Append(curExpr).Append(".HasValue) global::GosharpTemplate.TemplateRuntime.ThrowNullRoot(")
                          .Append(EscapeString(currentTemplate)).Append(", ").Append(EscapeString(path.RawPath)).AppendLine(");");
                        var uVar = NextTemp("__u");
                        sb.Append(curIndent).Append("var ").Append(uVar).Append(" = ").Append(curExpr).AppendLine(".Value;");
                        curExpr = uVar;
                        curType = rootUnderlying!;
                    }
                }

                for (var i = 0; i < path.Segments.Length; i++)
                {
                    if (i > 0)
                    {
                        if (IsNullableValueType(curType, out var underlying))
                        {
                            sb.Append(curIndent).Append("if (").Append(curExpr).AppendLine(".HasValue)");
                            sb.Append(curIndent).AppendLine("{");
                            curIndent += "    ";
                            openBraces++;
                            var uVar = NextTemp("__u");
                            sb.Append(curIndent).Append("var ").Append(uVar).Append(" = ").Append(curExpr).AppendLine(".Value;");
                            curExpr = uVar;
                            curType = underlying!;
                        }
                        else if (!curType.IsValueType)
                        {
                            sb.Append(curIndent).Append("if (").Append(curExpr).AppendLine(" != null)");
                            sb.Append(curIndent).AppendLine("{");
                            curIndent += "    ";
                            openBraces++;
                        }
                    }

                    var seg = path.Segments[i];
                    var nextVar = NextTemp("__v");
                    if (seg.IsIndex)
                    {
                        if (!TryBindIndex(curExpr, curType, seg.Index, currentTemplate, path.RawPath, out var boundExpr, out var boundType, out var err))
                        {
                            if (allowMissing)
                            {
                                CloseBraces(sb, indent, openBraces);
                                return;
                            }
                            spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.MemberNotFound, targetLocation, err));
                            onError();
                            CloseBraces(sb, indent, openBraces);
                            return;
                        }
                        sb.Append(curIndent).Append("var ").Append(nextVar).Append(" = ").Append(boundExpr).AppendLine(";");
                        curExpr = nextVar;
                        curType = boundType!;
                    }
                    else
                    {
                        if (TryBindDictionaryMember(curExpr, curType, seg.MemberName!, nextVar, out var tryGetExpr, out var dictElemType))
                        {
                            sb.Append(curIndent).Append("if (").Append(tryGetExpr).AppendLine(")");
                            sb.Append(curIndent).AppendLine("{");
                            curIndent += "    ";
                            openBraces++;
                            curExpr = nextVar;
                            curType = dictElemType!;
                        }
                        else if (!TryBindMember(curExpr, curType, seg.MemberName!, path.RawPath, out var boundExpr, out var boundType, out var err))
                        {
                            if (allowMissing)
                            {
                                CloseBraces(sb, indent, openBraces);
                                return;
                            }
                            spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.MemberNotFound, targetLocation, err));
                            onError();
                            CloseBraces(sb, indent, openBraces);
                            return;
                        }
                        else
                        {
                            sb.Append(curIndent).Append("var ").Append(nextVar).Append(" = ").Append(boundExpr).AppendLine(";");
                            curExpr = nextVar;
                            curType = boundType!;
                        }
                    }
                }

                onResolved(curExpr, curType, false, curIndent);
                CloseBraces(sb, indent, openBraces);
            }

            private static void CloseBraces(StringBuilder sb, string baseIndent, int count)
            {
                for (var i = count - 1; i >= 0; i--)
                {
                    sb.Append(baseIndent);
                    for (var j = 0; j < i; j++) sb.Append("    ");
                    sb.AppendLine("}");
                }
            }

            private void EmitWriteValue(StringBuilder sb, string indent, string valExpr, ITypeSymbol? valType, bool autoEscape)
            {
                var esc = autoEscape ? "true" : "false";
                if (valType == null)
                    return;

                if (IsNullableValueType(valType, out var underlying))
                {
                    sb.Append(indent).Append("if (").Append(valExpr).AppendLine(".HasValue)");
                    sb.Append(indent).AppendLine("{");
                    EmitWriteNonNullableValue(sb, indent + "    ", $"{valExpr}.Value", underlying!, esc);
                    sb.Append(indent).AppendLine("}");
                    return;
                }

                EmitWriteNonNullableValue(sb, indent, valExpr, valType, esc);
            }

            private void EmitWriteNonNullableValue(StringBuilder sb, string indent, string valExpr, ITypeSymbol type, string esc)
            {
                switch (type.SpecialType)
                {
                    case SpecialType.System_String:
                        sb.Append(indent).Append("global::GosharpTemplate.TemplateRuntime.WriteString(ref __output, ").Append(valExpr).Append(", ").Append(esc).AppendLine(");");
                        return;
                    case SpecialType.System_Boolean:
                        sb.Append(indent).Append("global::GosharpTemplate.TemplateRuntime.WriteBool(ref __output, ").Append(valExpr).AppendLine(");");
                        return;
                    case SpecialType.System_Char:
                        sb.Append(indent).Append("global::GosharpTemplate.TemplateRuntime.WriteChar(ref __output, ").Append(valExpr).Append(", ").Append(esc).AppendLine(");");
                        return;
                    case SpecialType.System_Int32:
                        sb.Append(indent).Append("global::GosharpTemplate.TemplateRuntime.WriteInt32(ref __output, ").Append(valExpr).Append(", __provider, ").Append(esc).AppendLine(");");
                        return;
                    case SpecialType.System_Int64:
                        sb.Append(indent).Append("global::GosharpTemplate.TemplateRuntime.WriteInt64(ref __output, ").Append(valExpr).Append(", __provider, ").Append(esc).AppendLine(");");
                        return;
                    case SpecialType.System_UInt32:
                        sb.Append(indent).Append("global::GosharpTemplate.TemplateRuntime.WriteUInt32(ref __output, ").Append(valExpr).Append(", __provider, ").Append(esc).AppendLine(");");
                        return;
                    case SpecialType.System_UInt64:
                        sb.Append(indent).Append("global::GosharpTemplate.TemplateRuntime.WriteUInt64(ref __output, ").Append(valExpr).Append(", __provider, ").Append(esc).AppendLine(");");
                        return;
                    case SpecialType.System_Int16:
                        sb.Append(indent).Append("global::GosharpTemplate.TemplateRuntime.WriteInt16(ref __output, ").Append(valExpr).Append(", __provider, ").Append(esc).AppendLine(");");
                        return;
                    case SpecialType.System_UInt16:
                        sb.Append(indent).Append("global::GosharpTemplate.TemplateRuntime.WriteUInt16(ref __output, ").Append(valExpr).Append(", __provider, ").Append(esc).AppendLine(");");
                        return;
                    case SpecialType.System_Byte:
                        sb.Append(indent).Append("global::GosharpTemplate.TemplateRuntime.WriteByte(ref __output, ").Append(valExpr).Append(", __provider, ").Append(esc).AppendLine(");");
                        return;
                    case SpecialType.System_SByte:
                        sb.Append(indent).Append("global::GosharpTemplate.TemplateRuntime.WriteSByte(ref __output, ").Append(valExpr).Append(", __provider, ").Append(esc).AppendLine(");");
                        return;
                    case SpecialType.System_Double:
                        sb.Append(indent).Append("global::GosharpTemplate.TemplateRuntime.WriteDouble(ref __output, ").Append(valExpr).Append(", __provider, ").Append(esc).AppendLine(");");
                        return;
                    case SpecialType.System_Single:
                        sb.Append(indent).Append("global::GosharpTemplate.TemplateRuntime.WriteSingle(ref __output, ").Append(valExpr).Append(", __provider, ").Append(esc).AppendLine(");");
                        return;
                    case SpecialType.System_Decimal:
                        sb.Append(indent).Append("global::GosharpTemplate.TemplateRuntime.WriteDecimal(ref __output, ").Append(valExpr).Append(", __provider, ").Append(esc).AppendLine(");");
                        return;
                    case SpecialType.System_DateTime:
                        sb.Append(indent).Append("global::GosharpTemplate.TemplateRuntime.WriteDateTime(ref __output, ").Append(valExpr).Append(", __provider, ").Append(esc).AppendLine(");");
                        return;
                }

                if (rawHtmlSymbol != null && SymbolEqualityComparer.Default.Equals(type, rawHtmlSymbol))
                {
                    sb.Append(indent).Append("global::GosharpTemplate.TemplateRuntime.WriteRawHtml(ref __output, ").Append(valExpr).AppendLine(");");
                    return;
                }

                var fullName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                if (fullName == "global::System.DateTimeOffset")
                {
                    sb.Append(indent).Append("global::GosharpTemplate.TemplateRuntime.WriteDateTimeOffset(ref __output, ").Append(valExpr).Append(", __provider, ").Append(esc).AppendLine(");");
                    return;
                }
                if (fullName == "global::System.TimeSpan")
                {
                    sb.Append(indent).Append("global::GosharpTemplate.TemplateRuntime.WriteTimeSpan(ref __output, ").Append(valExpr).Append(", __provider, ").Append(esc).AppendLine(");");
                    return;
                }
                if (fullName == "global::System.Guid")
                {
                    sb.Append(indent).Append("global::GosharpTemplate.TemplateRuntime.WriteGuid(ref __output, ").Append(valExpr).AppendLine(");");
                    return;
                }

                sb.Append(indent).Append("global::GosharpTemplate.TemplateRuntime.WriteObjectValue(ref __output, (object?)").Append(valExpr).Append(", __provider, ").Append(esc).AppendLine(");");
            }

            private string BuildTruthyExpression(string valExpr, ITypeSymbol? type)
            {
                if (type == null)
                    return "false";

                if (IsNullableValueType(type, out var underlying))
                {
                    return $"({valExpr}.HasValue && ({BuildTruthyExpression($"{valExpr}.Value", underlying)}))";
                }

                switch (type.SpecialType)
                {
                    case SpecialType.System_Boolean:
                        return valExpr;
                    case SpecialType.System_String:
                        return $"!string.IsNullOrEmpty({valExpr})";
                    case SpecialType.System_Int32:
                    case SpecialType.System_Int64:
                    case SpecialType.System_UInt32:
                    case SpecialType.System_UInt64:
                    case SpecialType.System_Int16:
                    case SpecialType.System_UInt16:
                    case SpecialType.System_Byte:
                    case SpecialType.System_SByte:
                    case SpecialType.System_Double:
                    case SpecialType.System_Single:
                    case SpecialType.System_Decimal:
                        return $"({valExpr} != 0)";
                    case SpecialType.System_Object:
                        return $"global::GosharpTemplate.TemplateRuntime.IsTrue({valExpr})";
                }

                if (rawHtmlSymbol != null && SymbolEqualityComparer.Default.Equals(type, rawHtmlSymbol))
                    return $"!string.IsNullOrEmpty({valExpr}.Value)";

                if (type is IArrayTypeSymbol)
                    return $"({valExpr} != null && {valExpr}.Length > 0)";

                if (ImplementsGenericInterface(type, iCollectionGenericSymbol, out _) ||
                    ImplementsGenericInterface(type, iReadOnlyCollectionGenericSymbol, out _) ||
                    ImplementsInterface(type, iCollectionSymbol))
                {
                    return type.IsValueType
                        ? $"({valExpr}.Count > 0)"
                        : $"({valExpr} != null && {valExpr}.Count > 0)";
                }

                if (ImplementsInterface(type, iEnumerableSymbol))
                    return $"global::GosharpTemplate.TemplateRuntime.HasAny({valExpr})";

                return type.IsValueType ? "true" : $"({valExpr} != null)";
            }

            private bool TryBindDictionaryMember(
                string instanceExpr,
                ITypeSymbol type,
                string memberName,
                string outVar,
                out string tryGetExpr,
                out ITypeSymbol? valueType)
            {
                if (TryGetStringDictionaryValueType(type, iDictionaryGenericSymbol, out var dictValType) ||
                    TryGetStringDictionaryValueType(type, iReadOnlyDictionaryGenericSymbol, out dictValType))
                {
                    tryGetExpr = $"{instanceExpr}.TryGetValue({EscapeString(memberName)}, out var {outVar})";
                    valueType = dictValType;
                    return true;
                }

                tryGetExpr = string.Empty;
                valueType = null;
                return false;
            }

            private bool TryBindMember(
                string instanceExpr,
                ITypeSymbol type,
                string memberName,
                string fullPath,
                out string boundExpr,
                out ITypeSymbol? boundType,
                out string error)
            {
                if (TryGetStringDictionaryValueType(type, iDictionaryGenericSymbol, out var dictValType))
                {
                    boundExpr = $"global::GosharpTemplate.TemplateRuntime.GetDictValueOrDefault({instanceExpr}, {EscapeString(memberName)})";
                    boundType = dictValType;
                    error = string.Empty;
                    return true;
                }

                if (TryGetStringDictionaryValueType(type, iReadOnlyDictionaryGenericSymbol, out var roDictValType))
                {
                    boundExpr = $"global::GosharpTemplate.TemplateRuntime.GetReadOnlyDictValueOrDefault({instanceExpr}, {EscapeString(memberName)})";
                    boundType = roDictValType;
                    error = string.Empty;
                    return true;
                }

                if (ImplementsInterface(type, iDictionarySymbol))
                {
                    boundExpr = $"global::GosharpTemplate.TemplateRuntime.GetNonGenericDictValueOrDefault({instanceExpr}, {EscapeString(memberName)})";
                    boundType = compilation.GetSpecialType(SpecialType.System_Object);
                    error = string.Empty;
                    return true;
                }

                // Walk class hierarchy (derived wins over shadowed base)
                for (var t = type; t != null; t = t.BaseType)
                {
                    foreach (var m in t.GetMembers(memberName))
                    {
                        if (m.DeclaredAccessibility != Accessibility.Public || m.IsStatic)
                            continue;
                        if (m is IPropertySymbol prop && !prop.IsIndexer && prop.GetMethod != null &&
                            prop.GetMethod.DeclaredAccessibility == Accessibility.Public)
                        {
                            boundExpr = $"{instanceExpr}.{EscapeIdentifier(prop.Name)}";
                            boundType = prop.Type;
                            error = string.Empty;
                            return true;
                        }
                        if (m is IFieldSymbol field)
                        {
                            boundExpr = $"{instanceExpr}.{EscapeIdentifier(field.Name)}";
                            boundType = field.Type;
                            error = string.Empty;
                            return true;
                        }
                    }
                }

                if (type.TypeKind == TypeKind.Interface)
                {
                    foreach (var iface in type.AllInterfaces)
                    {
                        foreach (var m in iface.GetMembers(memberName))
                        {
                            if (m is IPropertySymbol prop && !prop.IsIndexer && prop.GetMethod != null &&
                                prop.DeclaredAccessibility == Accessibility.Public && !prop.IsStatic)
                            {
                                boundExpr = $"{instanceExpr}.{EscapeIdentifier(prop.Name)}";
                                boundType = prop.Type;
                                error = string.Empty;
                                return true;
                            }
                        }
                    }
                }

                boundExpr = string.Empty;
                boundType = null;
                error = $"Member '{memberName}' was not found on type '{type.Name}' while evaluating '{fullPath}'.";
                return false;
            }

            private bool TryBindIndex(
                string instanceExpr,
                ITypeSymbol type,
                int index,
                string templateName,
                string fullPath,
                out string boundExpr,
                out ITypeSymbol? boundType,
                out string error)
            {
                if (type is IArrayTypeSymbol arrayType && arrayType.Rank == 1)
                {
                    boundExpr = $"global::GosharpTemplate.TemplateRuntime.GetArrayElement({instanceExpr}, {index}, {EscapeString(templateName)}, {EscapeString(fullPath)})";
                    boundType = arrayType.ElementType;
                    error = string.Empty;
                    return true;
                }

                if (ImplementsGenericInterface(type, iReadOnlyListGenericSymbol, out var roElem))
                {
                    boundExpr = $"global::GosharpTemplate.TemplateRuntime.GetReadOnlyListElement({instanceExpr}, {index}, {EscapeString(templateName)}, {EscapeString(fullPath)})";
                    boundType = roElem;
                    error = string.Empty;
                    return true;
                }

                if (ImplementsGenericInterface(type, iListGenericSymbol, out var listElem))
                {
                    boundExpr = $"global::GosharpTemplate.TemplateRuntime.GetListElement({instanceExpr}, {index}, {EscapeString(templateName)}, {EscapeString(fullPath)})";
                    boundType = listElem;
                    error = string.Empty;
                    return true;
                }

                if (ImplementsInterface(type, iListSymbol))
                {
                    boundExpr = $"global::GosharpTemplate.TemplateRuntime.GetNonGenericListElement({instanceExpr}, {index}, {EscapeString(templateName)}, {EscapeString(fullPath)})";
                    boundType = compilation.GetSpecialType(SpecialType.System_Object);
                    error = string.Empty;
                    return true;
                }

                var indexer = FindIntIndexer(type);
                if (indexer != null)
                {
                    boundExpr = $"{instanceExpr}[{index}]";
                    boundType = indexer.Type;
                    error = string.Empty;
                    return true;
                }

                boundExpr = string.Empty;
                boundType = null;
                error = $"Type '{type.Name}' does not support integer indexing while evaluating '{fullPath}'.";
                return false;
            }

            private static IPropertySymbol? FindIntIndexer(ITypeSymbol type)
            {
                for (var t = type; t != null; t = t.BaseType)
                {
                    foreach (var m in t.GetMembers())
                    {
                        if (m is IPropertySymbol p && p.IsIndexer && p.GetMethod != null &&
                            p.DeclaredAccessibility == Accessibility.Public && !p.IsStatic &&
                            p.Parameters.Length == 1 && p.Parameters[0].Type.SpecialType == SpecialType.System_Int32)
                        {
                            return p;
                        }
                    }
                }
                if (type.TypeKind == TypeKind.Interface)
                {
                    foreach (var iface in type.AllInterfaces)
                    {
                        foreach (var m in iface.GetMembers())
                        {
                            if (m is IPropertySymbol p && p.IsIndexer && p.GetMethod != null &&
                                p.DeclaredAccessibility == Accessibility.Public && !p.IsStatic &&
                                p.Parameters.Length == 1 && p.Parameters[0].Type.SpecialType == SpecialType.System_Int32)
                            {
                                return p;
                            }
                        }
                    }
                }
                return null;
            }

            private bool TryGetEnumerableElementType(ITypeSymbol type, out ITypeSymbol elemType)
            {
                if (type is IArrayTypeSymbol arr)
                {
                    elemType = arr.ElementType;
                    return true;
                }
                if (type.SpecialType == SpecialType.System_String)
                {
                    elemType = compilation.GetSpecialType(SpecialType.System_Char);
                    return true;
                }
                if (ImplementsGenericInterface(type, iEnumerableGenericSymbol, out var genericElem) && genericElem != null)
                {
                    elemType = genericElem;
                    return true;
                }
                if (ImplementsInterface(type, iEnumerableSymbol))
                {
                    elemType = compilation.GetSpecialType(SpecialType.System_Object);
                    return true;
                }
                elemType = null!;
                return false;
            }

            private static bool IsNullableValueType(ITypeSymbol type) => IsNullableValueType(type, out _);

            private static bool IsNullableValueType(ITypeSymbol type, out ITypeSymbol? underlying)
            {
                if (type is INamedTypeSymbol named && named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
                {
                    underlying = named.TypeArguments[0];
                    return true;
                }
                underlying = null;
                return false;
            }

            private static bool ImplementsInterface(ITypeSymbol type, INamedTypeSymbol? ifaceSymbol)
            {
                if (ifaceSymbol == null) return false;
                if (SymbolEqualityComparer.Default.Equals(type, ifaceSymbol)) return true;
                foreach (var i in type.AllInterfaces)
                {
                    if (SymbolEqualityComparer.Default.Equals(i, ifaceSymbol))
                        return true;
                }
                return false;
            }

            private static bool ImplementsGenericInterface(ITypeSymbol type, INamedTypeSymbol? openGenericIface, out ITypeSymbol? typeArg)
            {
                if (openGenericIface == null) { typeArg = null; return false; }
                if (type is INamedTypeSymbol named && named.IsGenericType &&
                    SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, openGenericIface))
                {
                    typeArg = named.TypeArguments[0];
                    return true;
                }
                foreach (var i in type.AllInterfaces)
                {
                    if (i.IsGenericType && SymbolEqualityComparer.Default.Equals(i.OriginalDefinition, openGenericIface))
                    {
                        typeArg = i.TypeArguments[0];
                        return true;
                    }
                }
                typeArg = null;
                return false;
            }

            private static bool TryGetStringDictionaryValueType(ITypeSymbol type, INamedTypeSymbol? openDictIface, out ITypeSymbol? valueType)
            {
                if (openDictIface == null) { valueType = null; return false; }
                if (type is INamedTypeSymbol named && named.IsGenericType &&
                    SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, openDictIface) &&
                    named.TypeArguments[0].SpecialType == SpecialType.System_String)
                {
                    valueType = named.TypeArguments[1];
                    return true;
                }
                foreach (var i in type.AllInterfaces)
                {
                    if (i.IsGenericType &&
                        SymbolEqualityComparer.Default.Equals(i.OriginalDefinition, openDictIface) &&
                        i.TypeArguments[0].SpecialType == SpecialType.System_String)
                    {
                        valueType = i.TypeArguments[1];
                        return true;
                    }
                }
                valueType = null;
                return false;
            }

            private bool TryClassifySignature(
                IMethodSymbol method,
                out OutputKind outputKind,
                out IParameterSymbol? modelParam,
                out IParameterSymbol? outputParam,
                out string error)
            {
                outputKind = OutputKind.ReturnString;
                modelParam = null;
                outputParam = null;
                error = string.Empty;

                if (method.ReturnType.SpecialType == SpecialType.System_String)
                {
                    if (method.Parameters.Length == 0)
                        return true;
                    if (method.Parameters.Length == 1)
                    {
                        modelParam = method.Parameters[0];
                        return true;
                    }
                    error = $"[GoTemplate] method '{method.Name}' returning string must have 0 or 1 parameters (the model)";
                    return false;
                }

                if (method.ReturnsVoid)
                {
                    if (method.Parameters.Length == 1)
                    {
                        outputParam = method.Parameters[0];
                    }
                    else if (method.Parameters.Length == 2)
                    {
                        modelParam = method.Parameters[0];
                        outputParam = method.Parameters[1];
                    }
                    else
                    {
                        error = $"[GoTemplate] void method '{method.Name}' must take (TextWriter|StringBuilder) or (TModel, TextWriter|StringBuilder)";
                        return false;
                    }

                    if (stringBuilderSymbol != null && SymbolEqualityComparer.Default.Equals(outputParam.Type, stringBuilderSymbol))
                    {
                        outputKind = OutputKind.StringBuilderParam;
                        return true;
                    }
                    if (textWriterSymbol != null && SymbolEqualityComparer.Default.Equals(outputParam.Type, textWriterSymbol))
                    {
                        outputKind = OutputKind.TextWriterParam;
                        return true;
                    }

                    error = $"[GoTemplate] void method '{method.Name}' last parameter must be System.Text.StringBuilder or System.IO.TextWriter";
                    return false;
                }

                error = $"[GoTemplate] method '{method.Name}' must return string or void";
                return false;
            }

            private AdditionalFileData? FindAdditionalFile(string requested)
            {
                var normReq = requested.Replace('\\', '/').TrimStart('/');
                AdditionalFileData? filenameMatch = null;

                foreach (var file in allFiles)
                {
                    if (string.Equals(file.NormalizedPath, normReq, StringComparison.OrdinalIgnoreCase))
                        return file;
                    if (file.NormalizedPath.EndsWith("/" + normReq, StringComparison.OrdinalIgnoreCase))
                        return file;
                    if (filenameMatch == null && string.Equals(file.FileName, normReq, StringComparison.OrdinalIgnoreCase))
                        filenameMatch = file;
                }

                return filenameMatch;
            }

            public string? BuildSource()
            {
                if (!hasAnyEmitted)
                    return null;

                var sb = new StringBuilder();
                sb.AppendLine("// <auto-generated/>");
                sb.AppendLine("#nullable enable");
                sb.AppendLine("#pragma warning disable CS0162, CS8600, CS8602, CS8604");
                sb.AppendLine();

                var ns = containingType.ContainingNamespace;
                var hasNs = ns != null && !ns.IsGlobalNamespace;
                if (hasNs)
                {
                    sb.Append("namespace ").AppendLine(ns!.ToDisplayString());
                    sb.AppendLine("{");
                }

                // Walk enclosing types for nested partial classes
                var typeChain = new Stack<INamedTypeSymbol>();
                for (var t = containingType; t != null; t = t.ContainingType)
                    typeChain.Push(t);

                var typeCount = 0;
                while (typeChain.Count > 0)
                {
                    var t = typeChain.Pop();
                    sb.Append("    ").Append(t.IsStatic ? "static " : "")
                      .Append("partial ")
                      .Append(GetTypeKindKeyword(t)).Append(' ')
                      .AppendLine(t.Name);
                    sb.AppendLine("    {");
                    typeCount++;
                }

                sb.Append(membersBuilder);
                sb.Append(helpersBuilder);

                for (var i = 0; i < typeCount; i++)
                    sb.AppendLine("    }");

                if (hasNs)
                    sb.AppendLine("}");

                return sb.ToString();
            }

            private string NextTemp(string prefix) => $"{prefix}_{tempCounter++}";

            private static string GetTypeDisplay(ITypeSymbol type)
            {
                var display = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat.WithMiscellaneousOptions(
                    SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier |
                    SymbolDisplayMiscellaneousOptions.UseSpecialTypes));
                return display;
            }

            private static string GetAccessibilityKeyword(Accessibility accessibility)
            {
                switch (accessibility)
                {
                    case Accessibility.Public: return "public";
                    case Accessibility.Internal: return "internal";
                    case Accessibility.Protected: return "protected";
                    case Accessibility.ProtectedOrInternal: return "protected internal";
                    case Accessibility.ProtectedAndInternal: return "private protected";
                    default: return "private";
                }
            }

            private static string GetTypeKindKeyword(INamedTypeSymbol type)
            {
                if (type.IsRecord)
                    return type.IsValueType ? "record struct" : "record";
                return type.IsValueType ? "struct" : "class";
            }

            private static string EscapeIdentifier(string ident)
            {
                return SyntaxFacts.GetKeywordKind(ident) != SyntaxKind.None ? "@" + ident : ident;
            }

            private static string EscapeString(string value)
            {
                return SymbolDisplay.FormatLiteral(value, quote: true);
            }

            private static string FormatLiteral(object? value)
            {
                switch (value)
                {
                    case null: return "null";
                    case bool b: return b ? "true" : "false";
                    case string s: return SymbolDisplay.FormatLiteral(s, quote: true);
                    case int i: return i.ToString(CultureInfo.InvariantCulture);
                    case long l: return l.ToString(CultureInfo.InvariantCulture) + "L";
                    case double d: return d.ToString("R", CultureInfo.InvariantCulture) + "d";
                    default: return SymbolDisplay.FormatLiteral(value.ToString() ?? string.Empty, quote: true);
                }
            }
        }
    }
}
