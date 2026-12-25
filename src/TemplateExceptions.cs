using System;

namespace GosharpTemplate
{
    /// <summary>
    /// Base exception type for template parsing and execution errors.
    /// </summary>
    public class TemplateException : Exception
    {
        /// <summary>
        /// The name of the template where the error occurred, if known.
        /// </summary>
        public string? TemplateName { get; }

        /// <summary>
        /// Initializes a new instance of <see cref="TemplateException"/>.
        /// </summary>
        public TemplateException(string message, string? templateName = null, Exception? innerException = null)
            : base(message, innerException)
        {
            TemplateName = templateName;
        }
    }

    /// <summary>
    /// Thrown when a template contains a lexing or syntax error, or exceeds <see cref="TemplateOptions.MaxParseDepth"/>.
    /// </summary>
    public class TemplateParseException : TemplateException
    {
        /// <summary>
        /// 1-based line number where the error occurred, or 0 if unavailable.
        /// </summary>
        public int Line { get; }

        /// <summary>
        /// 1-based column number where the error occurred, or 0 if unavailable.
        /// </summary>
        public int Column { get; }

        /// <summary>
        /// Initializes a new instance of <see cref="TemplateParseException"/>.
        /// </summary>
        public TemplateParseException(
            string message,
            string? templateName = null,
            int line = 0,
            int column = 0,
            Exception? innerException = null)
            : base(message, templateName, innerException)
        {
            Line = line;
            Column = column;
        }
    }

    /// <summary>
    /// Thrown when an error occurs while executing a parsed template (e.g. missing template,
    /// invalid member access, non-enumerable range target, or exceeded execution depth).
    /// </summary>
    public class TemplateExecutionException : TemplateException
    {
        /// <summary>
        /// The template expression or pipeline being evaluated when the error occurred, if applicable.
        /// </summary>
        public string? Expression { get; }

        /// <summary>
        /// Initializes a new instance of <see cref="TemplateExecutionException"/>.
        /// </summary>
        public TemplateExecutionException(
            string message,
            string? templateName = null,
            string? expression = null,
            Exception? innerException = null)
            : base(message, templateName, innerException)
        {
            Expression = expression;
        }
    }
}
