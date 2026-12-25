using System;
using System.Globalization;

namespace GosharpTemplate
{
    /// <summary>
    /// Configuration options for <see cref="Template"/> parsing and execution.
    /// </summary>
    public sealed class TemplateOptions
    {
        /// <summary>
        /// Default maximum nesting depth allowed for control structures during parsing.
        /// </summary>
        public const int DefaultMaxParseDepth = 256;

        /// <summary>
        /// Default maximum call depth allowed for nested template/block invocations during execution.
        /// </summary>
        public const int DefaultMaxExecutionDepth = 1000;

        /// <summary>
        /// When <c>true</c>, interpolated expression values are HTML-encoded (&amp;, &lt;, &gt;, &quot;, &#39;)
        /// unless wrapped in <see cref="RawHtml"/>. Defaults to <c>false</c>.
        /// </summary>
        public bool AutoEscapeHtml { get; set; }

        /// <summary>
        /// Maximum nesting depth allowed for blocks/control structures during parsing.
        /// Defaults to <see cref="DefaultMaxParseDepth"/>.
        /// </summary>
        public int MaxParseDepth { get; set; } = DefaultMaxParseDepth;

        /// <summary>
        /// Maximum call depth allowed for nested <c>{{template}}</c>/<c>{{block}}</c> invocations during execution.
        /// Defaults to <see cref="DefaultMaxExecutionDepth"/>.
        /// </summary>
        public int MaxExecutionDepth { get; set; } = DefaultMaxExecutionDepth;

        /// <summary>
        /// Format provider used when converting <see cref="IFormattable"/> values (numbers, dates, etc.) to strings.
        /// Defaults to <see cref="CultureInfo.InvariantCulture"/> for locale-independent output.
        /// </summary>
        public IFormatProvider? FormatProvider { get; set; } = CultureInfo.InvariantCulture;

        /// <summary>
        /// Optional map of custom functions callable from templates (e.g. <c>{{upper .Name}}</c>).
        /// </summary>
        public FuncMap? Funcs { get; set; }
    }

    /// <summary>
    /// Represents a pre-sanitized HTML fragment that bypasses HTML escaping when
    /// <see cref="TemplateOptions.AutoEscapeHtml"/> is enabled.
    /// </summary>
    public readonly struct RawHtml : IEquatable<RawHtml>
    {
        /// <summary>
        /// The raw HTML string value.
        /// </summary>
        public string Value { get; }

        /// <summary>
        /// Creates a new <see cref="RawHtml"/> wrapper around a trusted HTML string.
        /// </summary>
        public RawHtml(string? value)
        {
            Value = value ?? string.Empty;
        }

        /// <inheritdoc />
        public override string ToString() => Value ?? string.Empty;

        /// <inheritdoc />
        public bool Equals(RawHtml other) => string.Equals(Value ?? string.Empty, other.Value ?? string.Empty, StringComparison.Ordinal);

        /// <inheritdoc />
        public override bool Equals(object? obj) => obj is RawHtml other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode() => (Value ?? string.Empty).GetHashCode();

        /// <summary>Determines whether two <see cref="RawHtml"/> instances are equal.</summary>
        public static bool operator ==(RawHtml left, RawHtml right) => left.Equals(right);

        /// <summary>Determines whether two <see cref="RawHtml"/> instances are not equal.</summary>
        public static bool operator !=(RawHtml left, RawHtml right) => !left.Equals(right);
    }
}
