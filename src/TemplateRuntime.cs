using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;

#pragma warning disable CS1591 // Internal/generated plumbing hidden via EditorBrowsableState.Never

namespace GosharpTemplate
{
    /// <summary>
    /// Low-level output sink abstraction shared by the runtime engine and source-generated templates.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public interface ITemplateOutput
    {
        void Write(string value);
        void Write(ReadOnlySpan<char> value);
    }

    /// <summary>
    /// Zero-allocation <see cref="StringBuilder"/> output adapter for <see cref="ITemplateOutput"/>.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public readonly struct StringBuilderOutput : ITemplateOutput
    {
        private readonly StringBuilder sb;

        public StringBuilderOutput(StringBuilder sb)
        {
            this.sb = sb;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Write(string value) => sb.Append(value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Write(ReadOnlySpan<char> value) => sb.Append(value);
    }

    /// <summary>
    /// Zero-allocation <see cref="TextWriter"/> output adapter for <see cref="ITemplateOutput"/>.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public readonly struct TextWriterOutput : ITemplateOutput
    {
        private readonly TextWriter writer;

        public TextWriterOutput(TextWriter writer)
        {
            this.writer = writer;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Write(string value) => writer.Write(value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Write(ReadOnlySpan<char> value) => writer.Write(value);
    }

    /// <summary>
    /// Zero-allocation formatting, HTML escaping, bounds-checking, and truthiness helpers
    /// shared by the runtime engine and source-generated template methods.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static class TemplateRuntime
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteSpan<TOutput>(ref TOutput output, ReadOnlySpan<char> span, bool autoEscape)
            where TOutput : struct, ITemplateOutput
        {
            if (span.IsEmpty) return;
            if (autoEscape)
                AppendHtmlEncoded(ref output, span);
            else
                output.Write(span);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteFormattableSpan<TOutput>(ref TOutput output, ReadOnlySpan<char> span, IFormatProvider provider, bool autoEscape)
            where TOutput : struct, ITemplateOutput
        {
            if (span.IsEmpty) return;
            // InvariantCulture numeric/date formats never contain HTML-special characters
            if (autoEscape && !ReferenceEquals(provider, CultureInfo.InvariantCulture))
                AppendHtmlEncoded(ref output, span);
            else
                output.Write(span);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteString<TOutput>(ref TOutput output, string? value, bool autoEscape)
            where TOutput : struct, ITemplateOutput
        {
            if (string.IsNullOrEmpty(value)) return;
            if (autoEscape)
                AppendHtmlEncoded(ref output, value.AsSpan());
            else
                output.Write(value!);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteRawHtml<TOutput>(ref TOutput output, RawHtml raw)
            where TOutput : struct, ITemplateOutput
        {
            if (!string.IsNullOrEmpty(raw.Value))
                output.Write(raw.Value);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteBool<TOutput>(ref TOutput output, bool value)
            where TOutput : struct, ITemplateOutput
        {
            output.Write(value ? "True" : "False");
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteChar<TOutput>(ref TOutput output, char value, bool autoEscape)
            where TOutput : struct, ITemplateOutput
        {
            Span<char> buf = stackalloc char[1];
            buf[0] = value;
            WriteSpan(ref output, buf, autoEscape);
        }

        public static void WriteInt32<TOutput>(ref TOutput output, int value, IFormatProvider provider, bool autoEscape)
            where TOutput : struct, ITemplateOutput
        {
            Span<char> buf = stackalloc char[16];
            if (value.TryFormat(buf, out var written, default, provider))
                WriteFormattableSpan(ref output, buf.Slice(0, written), provider, autoEscape);
            else
                WriteString(ref output, value.ToString(null, provider), autoEscape);
        }

        public static void WriteInt64<TOutput>(ref TOutput output, long value, IFormatProvider provider, bool autoEscape)
            where TOutput : struct, ITemplateOutput
        {
            Span<char> buf = stackalloc char[24];
            if (value.TryFormat(buf, out var written, default, provider))
                WriteFormattableSpan(ref output, buf.Slice(0, written), provider, autoEscape);
            else
                WriteString(ref output, value.ToString(null, provider), autoEscape);
        }

        public static void WriteUInt32<TOutput>(ref TOutput output, uint value, IFormatProvider provider, bool autoEscape)
            where TOutput : struct, ITemplateOutput
        {
            Span<char> buf = stackalloc char[16];
            if (value.TryFormat(buf, out var written, default, provider))
                WriteFormattableSpan(ref output, buf.Slice(0, written), provider, autoEscape);
            else
                WriteString(ref output, value.ToString(null, provider), autoEscape);
        }

        public static void WriteUInt64<TOutput>(ref TOutput output, ulong value, IFormatProvider provider, bool autoEscape)
            where TOutput : struct, ITemplateOutput
        {
            Span<char> buf = stackalloc char[24];
            if (value.TryFormat(buf, out var written, default, provider))
                WriteFormattableSpan(ref output, buf.Slice(0, written), provider, autoEscape);
            else
                WriteString(ref output, value.ToString(null, provider), autoEscape);
        }

        public static void WriteInt16<TOutput>(ref TOutput output, short value, IFormatProvider provider, bool autoEscape)
            where TOutput : struct, ITemplateOutput
        {
            Span<char> buf = stackalloc char[16];
            if (value.TryFormat(buf, out var written, default, provider))
                WriteFormattableSpan(ref output, buf.Slice(0, written), provider, autoEscape);
            else
                WriteString(ref output, value.ToString(null, provider), autoEscape);
        }

        public static void WriteUInt16<TOutput>(ref TOutput output, ushort value, IFormatProvider provider, bool autoEscape)
            where TOutput : struct, ITemplateOutput
        {
            Span<char> buf = stackalloc char[16];
            if (value.TryFormat(buf, out var written, default, provider))
                WriteFormattableSpan(ref output, buf.Slice(0, written), provider, autoEscape);
            else
                WriteString(ref output, value.ToString(null, provider), autoEscape);
        }

        public static void WriteByte<TOutput>(ref TOutput output, byte value, IFormatProvider provider, bool autoEscape)
            where TOutput : struct, ITemplateOutput
        {
            Span<char> buf = stackalloc char[8];
            if (value.TryFormat(buf, out var written, default, provider))
                WriteFormattableSpan(ref output, buf.Slice(0, written), provider, autoEscape);
            else
                WriteString(ref output, value.ToString(null, provider), autoEscape);
        }

        public static void WriteSByte<TOutput>(ref TOutput output, sbyte value, IFormatProvider provider, bool autoEscape)
            where TOutput : struct, ITemplateOutput
        {
            Span<char> buf = stackalloc char[8];
            if (value.TryFormat(buf, out var written, default, provider))
                WriteFormattableSpan(ref output, buf.Slice(0, written), provider, autoEscape);
            else
                WriteString(ref output, value.ToString(null, provider), autoEscape);
        }

        public static void WriteDouble<TOutput>(ref TOutput output, double value, IFormatProvider provider, bool autoEscape)
            where TOutput : struct, ITemplateOutput
        {
            Span<char> buf = stackalloc char[40];
            if (value.TryFormat(buf, out var written, default, provider))
                WriteFormattableSpan(ref output, buf.Slice(0, written), provider, autoEscape);
            else
                WriteString(ref output, value.ToString(null, provider), autoEscape);
        }

        public static void WriteSingle<TOutput>(ref TOutput output, float value, IFormatProvider provider, bool autoEscape)
            where TOutput : struct, ITemplateOutput
        {
            Span<char> buf = stackalloc char[40];
            if (value.TryFormat(buf, out var written, default, provider))
                WriteFormattableSpan(ref output, buf.Slice(0, written), provider, autoEscape);
            else
                WriteString(ref output, value.ToString(null, provider), autoEscape);
        }

        public static void WriteDecimal<TOutput>(ref TOutput output, decimal value, IFormatProvider provider, bool autoEscape)
            where TOutput : struct, ITemplateOutput
        {
            Span<char> buf = stackalloc char[40];
            if (value.TryFormat(buf, out var written, default, provider))
                WriteFormattableSpan(ref output, buf.Slice(0, written), provider, autoEscape);
            else
                WriteString(ref output, value.ToString(null, provider), autoEscape);
        }

        public static void WriteDateTime<TOutput>(ref TOutput output, DateTime value, IFormatProvider provider, bool autoEscape)
            where TOutput : struct, ITemplateOutput
        {
            Span<char> buf = stackalloc char[64];
            if (value.TryFormat(buf, out var written, default, provider))
                WriteFormattableSpan(ref output, buf.Slice(0, written), provider, autoEscape);
            else
                WriteString(ref output, value.ToString(null, provider), autoEscape);
        }

        public static void WriteDateTimeOffset<TOutput>(ref TOutput output, DateTimeOffset value, IFormatProvider provider, bool autoEscape)
            where TOutput : struct, ITemplateOutput
        {
            Span<char> buf = stackalloc char[64];
            if (value.TryFormat(buf, out var written, default, provider))
                WriteFormattableSpan(ref output, buf.Slice(0, written), provider, autoEscape);
            else
                WriteString(ref output, value.ToString(null, provider), autoEscape);
        }

        public static void WriteTimeSpan<TOutput>(ref TOutput output, TimeSpan value, IFormatProvider provider, bool autoEscape)
            where TOutput : struct, ITemplateOutput
        {
            Span<char> buf = stackalloc char[40];
            if (value.TryFormat(buf, out var written, default, provider))
                WriteFormattableSpan(ref output, buf.Slice(0, written), provider, autoEscape);
            else
                WriteString(ref output, value.ToString(null, provider), autoEscape);
        }

        public static void WriteGuid<TOutput>(ref TOutput output, Guid value)
            where TOutput : struct, ITemplateOutput
        {
            Span<char> buf = stackalloc char[36];
            if (value.TryFormat(buf, out var written))
                output.Write(buf.Slice(0, written));
            else
                output.Write(value.ToString());
        }

        public static void WriteObjectValue<TOutput>(ref TOutput output, object? value, IFormatProvider formatProvider, bool autoEscapeHtml)
            where TOutput : struct, ITemplateOutput
        {
            switch (value)
            {
                case null:
                    return;
                case string s:
                    WriteString(ref output, s, autoEscapeHtml);
                    return;
                case RawHtml raw:
                    WriteRawHtml(ref output, raw);
                    return;
                case int i:
                    WriteInt32(ref output, i, formatProvider, autoEscapeHtml);
                    return;
                case bool b:
                    WriteBool(ref output, b);
                    return;
                case double d:
                    WriteDouble(ref output, d, formatProvider, autoEscapeHtml);
                    return;
                case long l:
                    WriteInt64(ref output, l, formatProvider, autoEscapeHtml);
                    return;
                case decimal m:
                    WriteDecimal(ref output, m, formatProvider, autoEscapeHtml);
                    return;
                case DateTime dt:
                    WriteDateTime(ref output, dt, formatProvider, autoEscapeHtml);
                    return;
                case float f:
                    WriteSingle(ref output, f, formatProvider, autoEscapeHtml);
                    return;
                case char c:
                    WriteChar(ref output, c, autoEscapeHtml);
                    return;
                case Guid g:
                    WriteGuid(ref output, g);
                    return;
                case DateTimeOffset dto:
                    WriteDateTimeOffset(ref output, dto, formatProvider, autoEscapeHtml);
                    return;
                case TimeSpan ts:
                    WriteTimeSpan(ref output, ts, formatProvider, autoEscapeHtml);
                    return;
                case short sh:
                    WriteInt16(ref output, sh, formatProvider, autoEscapeHtml);
                    return;
                case byte by:
                    WriteByte(ref output, by, formatProvider, autoEscapeHtml);
                    return;
                case uint ui:
                    WriteUInt32(ref output, ui, formatProvider, autoEscapeHtml);
                    return;
                case ulong ul:
                    WriteUInt64(ref output, ul, formatProvider, autoEscapeHtml);
                    return;
                case ushort us:
                    WriteUInt16(ref output, us, formatProvider, autoEscapeHtml);
                    return;
                case sbyte sb:
                    WriteSByte(ref output, sb, formatProvider, autoEscapeHtml);
                    return;
                case IFormattable formattable:
                    WriteString(ref output, formattable.ToString(null, formatProvider), autoEscapeHtml);
                    return;
                default:
                    WriteString(ref output, value.ToString(), autoEscapeHtml);
                    return;
            }
        }

        public static void AppendHtmlEncoded<TOutput>(ref TOutput output, ReadOnlySpan<char> text)
            where TOutput : struct, ITemplateOutput
        {
            var lastIndex = 0;
            for (var i = 0; i < text.Length; i++)
            {
                string encoded;
                switch (text[i])
                {
                    case '&': encoded = "&amp;"; break;
                    case '<': encoded = "&lt;"; break;
                    case '>': encoded = "&gt;"; break;
                    case '"': encoded = "&quot;"; break;
                    case '\'': encoded = "&#39;"; break;
                    default: continue;
                }
                if (i > lastIndex)
                    output.Write(text.Slice(lastIndex, i - lastIndex));
                output.Write(encoded);
                lastIndex = i + 1;
            }
            if (lastIndex < text.Length)
                output.Write(text.Slice(lastIndex));
        }

        /// <summary>
        /// Go's truth rule for if/with: null, false, numeric zero, ""
        /// and empty collections are false, everything else is true.
        /// </summary>
        public static bool IsTrue(object? value)
        {
            switch (value)
            {
                case bool b: return b;
                case null: return false;
                case string s: return s.Length > 0;
                case RawHtml raw: return !string.IsNullOrEmpty(raw.Value);
                case int i: return i != 0;
                case long l: return l != 0;
                case double d: return d != 0;
                case decimal m: return m != 0;
                case float f: return f != 0;
                case short sh: return sh != 0;
                case byte by: return by != 0;
                case uint ui: return ui != 0;
                case ulong ul: return ul != 0;
                case ushort us: return us != 0;
                case sbyte sb: return sb != 0;
                case ICollection c: return c.Count > 0;
                case IEnumerable e:
                    {
                        var it = e.GetEnumerator();
                        try { return it.MoveNext(); }
                        finally { (it as IDisposable)?.Dispose(); }
                    }
                default: return true;
            }
        }

        public static bool HasAny(IEnumerable? sequence)
        {
            if (sequence == null) return false;
            if (sequence is ICollection c) return c.Count > 0;
            var it = sequence.GetEnumerator();
            try { return it.MoveNext(); }
            finally { (it as IDisposable)?.Dispose(); }
        }

        public static T GetArrayElement<T>(T[] array, int index, string templateName, string path)
        {
            if ((uint)index >= (uint)array.Length)
                throw new TemplateExecutionException(
                    $"Index {index} is out of range (length {array.Length}) while evaluating '{path}'.",
                    templateName,
                    path);
            return array[index];
        }

        public static T GetReadOnlyListElement<T>(IReadOnlyList<T> list, int index, string templateName, string path)
        {
            if ((uint)index >= (uint)list.Count)
                throw new TemplateExecutionException(
                    $"Index {index} is out of range (count {list.Count}) while evaluating '{path}'.",
                    templateName,
                    path);
            return list[index];
        }

        public static T GetListElement<T>(IList<T> list, int index, string templateName, string path)
        {
            if ((uint)index >= (uint)list.Count)
                throw new TemplateExecutionException(
                    $"Index {index} is out of range (count {list.Count}) while evaluating '{path}'.",
                    templateName,
                    path);
            return list[index];
        }

        public static object? GetNonGenericListElement(IList list, int index, string templateName, string path)
        {
            if ((uint)index >= (uint)list.Count)
                throw new TemplateExecutionException(
                    $"Index {index} is out of range (count {list.Count}) while evaluating '{path}'.",
                    templateName,
                    path);
            return list[index];
        }

        public static TValue GetDictValueOrDefault<TValue>(IDictionary<string, TValue> dict, string key)
        {
            return dict.TryGetValue(key, out var value) ? value : default!;
        }

        public static TValue GetReadOnlyDictValueOrDefault<TValue>(IReadOnlyDictionary<string, TValue> dict, string key)
        {
            return dict.TryGetValue(key, out var value) ? value : default!;
        }

        public static object? GetNonGenericDictValueOrDefault(IDictionary dict, string key)
        {
            return dict.Contains(key) ? dict[key] : null;
        }

        public static void ThrowNullRoot(string templateName, string expression)
        {
            throw new TemplateExecutionException(
                $"Cannot evaluate '{expression}': data is null.",
                templateName,
                expression);
        }

        public static void ThrowMaxExecutionDepth(string templateName, int maxDepth)
        {
            throw new TemplateExecutionException(
                $"Maximum template execution depth ({maxDepth}) exceeded while executing '{templateName}'.",
                templateName);
        }

        public static string ExecuteHotReloadString(
            string cacheKey, string[] compileTimePaths, string[] relativeNames, string entry, bool autoEscapeHtml, int maxExecutionDepth, object? data)
        {
            var template = TemplateHotReload.GetOrReload(cacheKey, compileTimePaths, relativeNames, autoEscapeHtml, maxExecutionDepth);
            return template.ExecuteTemplate(entry, data);
        }

        public static void ExecuteHotReload(
            string cacheKey, string[] compileTimePaths, string[] relativeNames, string entry, bool autoEscapeHtml, int maxExecutionDepth, object? data, StringBuilder output)
        {
            var template = TemplateHotReload.GetOrReload(cacheKey, compileTimePaths, relativeNames, autoEscapeHtml, maxExecutionDepth);
            template.ExecuteTemplate(entry, data, output);
        }

        public static void ExecuteHotReload(
            string cacheKey, string[] compileTimePaths, string[] relativeNames, string entry, bool autoEscapeHtml, int maxExecutionDepth, object? data, TextWriter writer)
        {
            var template = TemplateHotReload.GetOrReload(cacheKey, compileTimePaths, relativeNames, autoEscapeHtml, maxExecutionDepth);
            template.ExecuteTemplate(entry, data, writer);
        }

        // --- Built-in Go template comparison, logic, and length functions ---

        internal static readonly Dictionary<string, Func<object?[], object?>> Builtins =
            new Dictionary<string, Func<object?[], object?>>(StringComparer.Ordinal)
            {
                ["not"] = args => { EnsureExactArgs("not", args, 1); return BuiltinNot(args[0]); },
                ["and"] = args => BuiltinAnd(args),
                ["or"] = args => BuiltinOr(args),
                ["eq"] = args => BuiltinEq(args),
                ["ne"] = args => { EnsureExactArgs("ne", args, 2); return BuiltinNe(args[0], args[1]); },
                ["lt"] = args => { EnsureExactArgs("lt", args, 2); return BuiltinLt(args[0], args[1]); },
                ["le"] = args => { EnsureExactArgs("le", args, 2); return BuiltinLe(args[0], args[1]); },
                ["gt"] = args => { EnsureExactArgs("gt", args, 2); return BuiltinGt(args[0], args[1]); },
                ["ge"] = args => { EnsureExactArgs("ge", args, 2); return BuiltinGe(args[0], args[1]); },
                ["len"] = args => { EnsureExactArgs("len", args, 1); return BuiltinLen(args[0]); },
            };

        private static void EnsureExactArgs(string name, object?[] args, int expected)
        {
            if (args.Length != expected)
                throw new TemplateExecutionException(
                    $"Function '{name}' expects {expected} argument(s), got {args.Length}.",
                    expression: name);
        }

        public static bool BuiltinNot(object? value) => !IsTrue(value);

        public static object? BuiltinAnd(params object?[] args)
        {
            if (args == null || args.Length == 0)
                throw new TemplateExecutionException("Function 'and' expects at least 1 argument.", expression: "and");
            for (var i = 0; i < args.Length - 1; i++)
            {
                if (!IsTrue(args[i]))
                    return args[i];
            }
            return args[args.Length - 1];
        }

        public static object? BuiltinOr(params object?[] args)
        {
            if (args == null || args.Length == 0)
                throw new TemplateExecutionException("Function 'or' expects at least 1 argument.", expression: "or");
            for (var i = 0; i < args.Length - 1; i++)
            {
                if (IsTrue(args[i]))
                    return args[i];
            }
            return args[args.Length - 1];
        }

        public static bool BuiltinEq(params object?[] args)
        {
            if (args == null || args.Length < 2)
                throw new TemplateExecutionException("Function 'eq' expects at least 2 arguments.", expression: "eq");
            var first = args[0];
            for (var i = 1; i < args.Length; i++)
            {
                if (AreEqual(first, args[i]))
                    return true;
            }
            return false;
        }

        public static bool BuiltinNe(object? a, object? b) => !AreEqual(a, b);
        public static bool BuiltinLt(object? a, object? b) => CompareValues(a, b, "lt") < 0;
        public static bool BuiltinLe(object? a, object? b) => CompareValues(a, b, "le") <= 0;
        public static bool BuiltinGt(object? a, object? b) => CompareValues(a, b, "gt") > 0;
        public static bool BuiltinGe(object? a, object? b) => CompareValues(a, b, "ge") >= 0;

        public static int BuiltinLen(object? value)
        {
            switch (value)
            {
                case null:
                    return 0;
                case string s:
                    return s.Length;
                case RawHtml r:
                    return r.Value?.Length ?? 0;
                case Array a:
                    return a.Length;
                case ICollection c:
                    return c.Count;
                case IEnumerable e:
                    {
                        var count = 0;
                        var it = e.GetEnumerator();
                        try
                        {
                            while (it.MoveNext()) count++;
                            return count;
                        }
                        finally
                        {
                            (it as IDisposable)?.Dispose();
                        }
                    }
                default:
                    throw new TemplateExecutionException(
                        $"Cannot compute len of type '{value.GetType().Name}'.",
                        expression: "len");
            }
        }

        public static bool AreEqual(object? a, object? b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null) return false;
            if (a is string sa && b is string sb)
                return string.Equals(sa, sb, StringComparison.Ordinal);
            if (IsNumeric(a) && IsNumeric(b))
                return CompareNumbers(a, b) == 0;
            return a.Equals(b);
        }

        public static int CompareValues(object? a, object? b, string op)
        {
            if (a is string sa && b is string sb)
                return string.CompareOrdinal(sa, sb);
            if (a != null && b != null)
            {
                if (IsNumeric(a) && IsNumeric(b))
                    return CompareNumbers(a, b);
                if (a.GetType() == b.GetType() && a is IComparable cmp)
                    return cmp.CompareTo(b);
            }
            throw new TemplateExecutionException(
                $"Cannot compare '{a?.GetType().Name ?? "null"}' and '{b?.GetType().Name ?? "null"}' with '{op}'.",
                expression: op);
        }

        private static bool IsNumeric(object value)
        {
            switch (value)
            {
                case sbyte _:
                case byte _:
                case short _:
                case ushort _:
                case int _:
                case uint _:
                case long _:
                case ulong _:
                case float _:
                case double _:
                case decimal _:
                    return true;
                default:
                    return false;
            }
        }

        private static int CompareNumbers(object a, object b)
        {
            if (a is decimal || b is decimal)
            {
                if (a is double || b is double || a is float || b is float)
                    return Convert.ToDouble(a, CultureInfo.InvariantCulture).CompareTo(Convert.ToDouble(b, CultureInfo.InvariantCulture));
                return Convert.ToDecimal(a, CultureInfo.InvariantCulture).CompareTo(Convert.ToDecimal(b, CultureInfo.InvariantCulture));
            }
            if (a is double || b is double || a is float || b is float)
            {
                return Convert.ToDouble(a, CultureInfo.InvariantCulture).CompareTo(Convert.ToDouble(b, CultureInfo.InvariantCulture));
            }
            if (a is ulong ua)
            {
                if (b is ulong ub) return ua.CompareTo(ub);
                var lb = Convert.ToInt64(b, CultureInfo.InvariantCulture);
                return lb < 0 ? 1 : ua.CompareTo((ulong)lb);
            }
            if (b is ulong ub2)
            {
                var la = Convert.ToInt64(a, CultureInfo.InvariantCulture);
                return la < 0 ? -1 : ((ulong)la).CompareTo(ub2);
            }
            return Convert.ToInt64(a, CultureInfo.InvariantCulture).CompareTo(Convert.ToInt64(b, CultureInfo.InvariantCulture));
        }
    }
}
