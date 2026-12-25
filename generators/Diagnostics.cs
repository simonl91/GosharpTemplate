using Microsoft.CodeAnalysis;

namespace GosharpTemplate.Generators
{
    internal static class Diagnostics
    {
        private const string Category = "GosharpTemplate";

        public static readonly DiagnosticDescriptor TemplateFileNotFound = new DiagnosticDescriptor(
            id: "GST001",
            title: "Template file not found",
            messageFormat: "Template file '{0}' was not found in AdditionalFiles; add <AdditionalFiles Include=\"...\" /> to your project",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor TemplateParseError = new DiagnosticDescriptor(
            id: "GST002",
            title: "Template syntax error",
            messageFormat: "Template parse error in '{0}' ({1}:{2}): {3}",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor TemplateNotFound = new DiagnosticDescriptor(
            id: "GST003",
            title: "Template definition not found",
            messageFormat: "Template '{0}' was not found",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor MemberNotFound = new DiagnosticDescriptor(
            id: "GST004",
            title: "Template member not found",
            messageFormat: "{0}",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor NotEnumerable = new DiagnosticDescriptor(
            id: "GST005",
            title: "Range expression is not enumerable",
            messageFormat: "Expression '{0}' of type '{1}' does not implement IEnumerable and cannot be used in {{range}}",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor InvalidMethodSignature = new DiagnosticDescriptor(
            id: "GST006",
            title: "Invalid [GoTemplate] method signature",
            messageFormat: "{0}",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        public static readonly DiagnosticDescriptor FunctionNotFound = new DiagnosticDescriptor(
            id: "GST007",
            title: "Template function not found",
            messageFormat: "Template function '{0}' with {1} argument(s) was not found as a static method on '{2}'",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);
    }
}
