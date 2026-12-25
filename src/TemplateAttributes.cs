using System;

namespace GosharpTemplate
{
    /// <summary>
    /// Marks a <c>static partial</c> method to be implemented at compile time by the GosharpTemplate source generator.
    /// Supported signatures:
    /// <list type="bullet">
    /// <item><c>static partial string Render(TModel model)</c></item>
    /// <item><c>static partial void Render(TModel model, StringBuilder output)</c></item>
    /// <item><c>static partial void Render(TModel model, TextWriter writer)</c></item>
    /// <item>Parameterless model variants (passes <c>null</c> as root data)</item>
    /// </list>
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class GoTemplateAttribute : Attribute
    {
        /// <summary>
        /// Creates a <see cref="GoTemplateAttribute"/> referencing one or more template files registered as <c>AdditionalFiles</c>.
        /// </summary>
        public GoTemplateAttribute(params string[] files)
        {
            Files = files ?? Array.Empty<string>();
        }

        /// <summary>
        /// Template file names (or relative path suffixes) to load from <c>AdditionalFiles</c>.
        /// Later files can override <c>{{block}}</c>/<c>{{define}}</c> definitions from earlier files.
        /// </summary>
        public string[] Files { get; }

        /// <summary>
        /// Optional inline template source. When set, <see cref="Files"/> may be empty.
        /// </summary>
        public string? Inline { get; set; }

        /// <summary>
        /// Name of the entry template, <c>{{define}}</c>, or <c>{{block}}</c> to render.
        /// Defaults to the first file's filename (or <c>"__inline"</c> when using <see cref="Inline"/>).
        /// </summary>
        public string? Entry { get; set; }

        /// <summary>
        /// When <c>true</c>, interpolated values are HTML-escaped (&amp;, &lt;, &gt;, &quot;, &#39;)
        /// unless wrapped in <see cref="RawHtml"/>. Defaults to <c>false</c>.
        /// </summary>
        public bool AutoEscapeHtml { get; set; }

        /// <summary>
        /// Maximum call depth allowed for nested <c>{{template}}</c>/<c>{{block}}</c> invocations.
        /// Defaults to <see cref="TemplateOptions.DefaultMaxExecutionDepth"/>.
        /// </summary>
        public int MaxExecutionDepth { get; set; } = TemplateOptions.DefaultMaxExecutionDepth;

        /// <summary>
        /// When <c>true</c> (default) and using <see cref="Files"/>, generated methods emit a <c>#if DEBUG</c>
        /// check for <see cref="TemplateHotReload.Enabled"/> so edits to template files on disk take effect
        /// immediately without rebuilding. Stripped completely in Release builds.
        /// </summary>
        public bool HotReload { get; set; } = true;
    }
}
