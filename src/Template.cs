using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace GosharpTemplate
{
    /// <summary>
    /// Represents a parsed collection of templates.
    /// Thread-safe: <see cref="ExecuteTemplate(string, object)"/> reads lock-free from an immutable compiled snapshot,
    /// and <see cref="Parse"/> / <see cref="ParseFiles"/> serialize mutations and publish new snapshots atomically.
    /// <example>
    /// <code>
    /// var template = new Template();
    /// template.ParseFiles("file1.html", "file2.html");
    /// template.ExecuteTemplate("foo", data);
    /// </code>
    /// </example>
    /// </summary>
    public class Template
    {
        private readonly Parser parser;

        /// <summary>
        /// Creates a new <see cref="Template"/> instance with default options.
        /// </summary>
        public Template() : this(null)
        {
        }

        /// <summary>
        /// Creates a new <see cref="Template"/> instance with the specified <paramref name="options"/>.
        /// </summary>
        /// <param name="options">Optional configuration for escaping, formatting, and depth limits.</param>
        public Template(TemplateOptions? options)
        {
            var autoEscapeHtml = false;
            var maxParseDepth = TemplateOptions.DefaultMaxParseDepth;
            var maxExecutionDepth = TemplateOptions.DefaultMaxExecutionDepth;
            IFormatProvider formatProvider = CultureInfo.InvariantCulture;
            System.Collections.Generic.Dictionary<string, Func<object?[], object?>>? funcs = null;

            if (options != null)
            {
                if (options.MaxParseDepth <= 0)
                    throw new ArgumentOutOfRangeException(nameof(options), options.MaxParseDepth, "MaxParseDepth must be greater than zero.");
                if (options.MaxExecutionDepth <= 0)
                    throw new ArgumentOutOfRangeException(nameof(options), options.MaxExecutionDepth, "MaxExecutionDepth must be greater than zero.");

                autoEscapeHtml = options.AutoEscapeHtml;
                maxParseDepth = options.MaxParseDepth;
                maxExecutionDepth = options.MaxExecutionDepth;
                formatProvider = options.FormatProvider ?? CultureInfo.InvariantCulture;
                funcs = options.Funcs?.Snapshot();
            }

            parser = new Parser(autoEscapeHtml, maxParseDepth, maxExecutionDepth, formatProvider, funcs);
        }

        /// <summary>
        /// Creates a new <see cref="Template"/> with HTML auto-escaping enabled.
        /// Values wrapped in <see cref="RawHtml"/> bypass escaping.
        /// </summary>
        public static Template CreateHtml(TemplateOptions? options = null)
        {
            var effective = options == null
                ? new TemplateOptions { AutoEscapeHtml = true }
                : new TemplateOptions
                {
                    AutoEscapeHtml = true,
                    MaxParseDepth = options.MaxParseDepth,
                    MaxExecutionDepth = options.MaxExecutionDepth,
                    FormatProvider = options.FormatProvider ?? CultureInfo.InvariantCulture,
                    Funcs = options.Funcs
                };
            return new Template(effective);
        }

        /// <summary>
        /// Parse the content of one or multiple template files atomically.
        /// Each file is registered under its filename (<see cref="Path.GetFileName(string)"/>);
        /// use <see cref="ParseFile(string, string)"/> when loading same-named files from different directories.
        /// <example>
        /// <code>
        /// var template = new Template();
        /// template.ParseFiles("file1.html", "file2.html");
        /// </code>
        /// </example>
        /// </summary>
        public void ParseFiles(params string[] filesPaths)
        {
            if (filesPaths == null)
                throw new ArgumentNullException(nameof(filesPaths));

            var fileNames = new string[filesPaths.Length];
            var files = new string[filesPaths.Length];
            for (var i = 0; i < filesPaths.Length; i++)
            {
                var path = filesPaths[i];
                if (string.IsNullOrWhiteSpace(path))
                    throw new ArgumentException("File path cannot be null or whitespace.", nameof(filesPaths));
                if (!File.Exists(path))
                    throw new FileNotFoundException($"Template file '{path}' does not exist.", path);
                fileNames[i] = Path.GetFileName(path);
                files[i] = File.ReadAllText(path);
            }

            parser.ParseBatch(fileNames, files);
        }

        /// <summary>
        /// Parse a single template file and register its root template under an explicit <paramref name="name"/>,
        /// avoiding filename collisions across directories.
        /// </summary>
        /// <param name="name">Template name under which the file's root template is registered.</param>
        /// <param name="filePath">Path to the template file on disk.</param>
        public void ParseFile(string name, string filePath)
        {
            ValidateTemplateName(name);
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("File path cannot be null or whitespace.", nameof(filePath));
            if (!File.Exists(filePath))
                throw new FileNotFoundException($"Template file '{filePath}' does not exist.", filePath);

            var text = File.ReadAllText(filePath);
            Parse(name, text);
        }

        /// <summary>
        /// Parse the content of the <paramref name="text"/> parameter.
        /// <example>
        /// <code>
        /// var template = new Template();
        /// template.Parse("foo",@"{{define ""T""}}Hello, {{.}}!{{end}}");
        /// var result = template.ExecuteTemplate("T", "John");
        /// </code>
        /// </example>
        /// </summary>
        /// <param name="name">Name the template</param>
        /// <param name="text">Text representation of the template</param>
        public void Parse(string name, string text)
        {
            if (name == null)
                throw new ArgumentNullException(nameof(name));
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("Template name cannot be empty.", nameof(name));
            if (text == null)
                throw new ArgumentNullException(nameof(text));

            var lexer = new Lexer(text);
            parser.Parse(lexer, name);
        }

        /// <summary>
        /// Search for a template/define/block with the name: <paramref name="name"/>.<br/>
        /// Evaluate the parsed template with the parameter <paramref name="data"/>.
        /// </summary>
        /// <param name="name">Name of the template, define, or block to execute.</param>
        /// <param name="data">Data model passed to the template (may be null).</param>
        /// <returns>String representation of the evaluated template.</returns>
        /// <exception cref="TemplateExecutionException" />
        public string ExecuteTemplate(string name, object? data)
        {
            var sb = new StringBuilder();
            ExecuteTemplate(name, data, sb);
            return sb.ToString();
        }

        /// <summary>
        /// Evaluate the parsed template <paramref name="name"/> with <paramref name="data"/>,
        /// appending output directly to <paramref name="output"/>.
        /// </summary>
        public void ExecuteTemplate(string name, object? data, StringBuilder output)
        {
            ValidateTemplateName(name);
            if (output == null)
                throw new ArgumentNullException(nameof(output));

            var writer = new StringBuilderOutput(output);
            parser.Execute(name, data, ref writer);
        }

        /// <summary>
        /// Evaluate the parsed template <paramref name="name"/> with <paramref name="data"/>,
        /// streaming output directly to <paramref name="writer"/> without buffering the entire result in memory.
        /// </summary>
        public void ExecuteTemplate(string name, object? data, TextWriter writer)
        {
            ValidateTemplateName(name);
            if (writer == null)
                throw new ArgumentNullException(nameof(writer));

            var output = new TextWriterOutput(writer);
            parser.Execute(name, data, ref output);
        }

        /// <summary>
        /// Search for a template/define/block with the name: <paramref name="name"/>.<br/>
        /// Evaluate the parsed template with the parameter <paramref name="data"/>. <br/>
        /// This method uses go-style error handling, use ExecuteTemplate if you prefer exceptions.
        /// </summary>
        /// <param name="name">Name of the template, define, or block to execute.</param>
        /// <param name="data">Data model passed to the template (may be null).</param>
        /// <returns>
        /// Tuple containing <c>Result</c> (evaluated template string) and <c>Error</c> (error message, or null on success).
        /// <code>
        /// var (result, err) = template.ExecuteTemplateErr("foo", data);
        /// if (err != null) return; //handle error
        /// await context.WriteAsync(result);
        /// </code>
        /// </returns>
        public (string? Result, string? Error) ExecuteTemplateErr(string name, object? data)
        {
            try
            {
                return (ExecuteTemplate(name, data), null);
            }
            catch (Exception e)
            {
                return (null, e.Message);
            }
        }

        private static void ValidateTemplateName(string name)
        {
            if (name == null)
                throw new ArgumentNullException(nameof(name));
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("Template name cannot be empty.", nameof(name));
        }
    }
}
