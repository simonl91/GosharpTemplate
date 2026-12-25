using System;
using System.Collections.Generic;
using System.Globalization;

namespace GosharpTemplate
{
    /// <summary>
    /// Registry of custom functions callable from templates (e.g. <c>{{upper .Name}}</c>, <c>{{if eq .A .B}}</c>).
    /// Register typed delegates via <see cref="Add{TResult}"/> overloads for zero-reflection invocation.
    /// </summary>
    public sealed class FuncMap
    {
        private static readonly HashSet<string> ReservedNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "define", "block", "with", "template", "end", "if", "else", "range",
            "break", "continue", "true", "false", "null", "nil"
        };

        private readonly Dictionary<string, Func<object?[], object?>> funcs =
            new Dictionary<string, Func<object?[], object?>>(StringComparer.Ordinal);

        /// <summary>
        /// Number of registered functions.
        /// </summary>
        public int Count => funcs.Count;

        /// <summary>
        /// Returns <c>true</c> if a function with <paramref name="name"/> is registered.
        /// </summary>
        public bool Contains(string? name) => name != null && funcs.ContainsKey(name);

        /// <summary>
        /// Removes the function with <paramref name="name"/> if present.
        /// </summary>
        public bool Remove(string? name) => name != null && funcs.Remove(name);

        /// <summary>
        /// Registers a zero-argument function.
        /// </summary>
        public FuncMap Add<TResult>(string name, Func<TResult> func)
        {
            ValidateRegistration(name, func);
            funcs[name] = args =>
            {
                EnsureArgCount(name, args, 0);
                return func();
            };
            return this;
        }

        /// <summary>
        /// Registers a 1-argument function.
        /// </summary>
        public FuncMap Add<T1, TResult>(string name, Func<T1, TResult> func)
        {
            ValidateRegistration(name, func);
            funcs[name] = args =>
            {
                EnsureArgCount(name, args, 1);
                return func(ConvertArg<T1>(args[0], name, 1));
            };
            return this;
        }

        /// <summary>
        /// Registers a 2-argument function.
        /// </summary>
        public FuncMap Add<T1, T2, TResult>(string name, Func<T1, T2, TResult> func)
        {
            ValidateRegistration(name, func);
            funcs[name] = args =>
            {
                EnsureArgCount(name, args, 2);
                return func(
                    ConvertArg<T1>(args[0], name, 1),
                    ConvertArg<T2>(args[1], name, 2));
            };
            return this;
        }

        /// <summary>
        /// Registers a 3-argument function.
        /// </summary>
        public FuncMap Add<T1, T2, T3, TResult>(string name, Func<T1, T2, T3, TResult> func)
        {
            ValidateRegistration(name, func);
            funcs[name] = args =>
            {
                EnsureArgCount(name, args, 3);
                return func(
                    ConvertArg<T1>(args[0], name, 1),
                    ConvertArg<T2>(args[1], name, 2),
                    ConvertArg<T3>(args[2], name, 3));
            };
            return this;
        }

        /// <summary>
        /// Registers a 4-argument function.
        /// </summary>
        public FuncMap Add<T1, T2, T3, T4, TResult>(string name, Func<T1, T2, T3, T4, TResult> func)
        {
            ValidateRegistration(name, func);
            funcs[name] = args =>
            {
                EnsureArgCount(name, args, 4);
                return func(
                    ConvertArg<T1>(args[0], name, 1),
                    ConvertArg<T2>(args[1], name, 2),
                    ConvertArg<T3>(args[2], name, 3),
                    ConvertArg<T4>(args[3], name, 4));
            };
            return this;
        }

        /// <summary>
        /// Registers a 5-argument function.
        /// </summary>
        public FuncMap Add<T1, T2, T3, T4, T5, TResult>(string name, Func<T1, T2, T3, T4, T5, TResult> func)
        {
            ValidateRegistration(name, func);
            funcs[name] = args =>
            {
                EnsureArgCount(name, args, 5);
                return func(
                    ConvertArg<T1>(args[0], name, 1),
                    ConvertArg<T2>(args[1], name, 2),
                    ConvertArg<T3>(args[2], name, 3),
                    ConvertArg<T4>(args[3], name, 4),
                    ConvertArg<T5>(args[4], name, 5));
            };
            return this;
        }

        /// <summary>
        /// Registers a variadic function receiving all evaluated arguments as an <c>object?[]</c>.
        /// </summary>
        public FuncMap AddVariadic(string name, Func<object?[], object?> func)
        {
            ValidateRegistration(name, func);
            funcs[name] = func;
            return this;
        }

        internal Dictionary<string, Func<object?[], object?>> Snapshot()
        {
            return new Dictionary<string, Func<object?[], object?>>(funcs, StringComparer.Ordinal);
        }

        private static void ValidateRegistration(string name, object func)
        {
            if (name == null)
                throw new ArgumentNullException(nameof(name));
            if (func == null)
                throw new ArgumentNullException(nameof(func));
            if (name.Length == 0 || !(char.IsLetter(name[0]) || name[0] == '_'))
                throw new ArgumentException($"'{name}' is not a valid function name.", nameof(name));
            for (var i = 1; i < name.Length; i++)
            {
                if (!(char.IsLetterOrDigit(name[i]) || name[i] == '_'))
                    throw new ArgumentException($"'{name}' is not a valid function name.", nameof(name));
            }
            if (ReservedNames.Contains(name))
                throw new ArgumentException($"'{name}' is a reserved template keyword and cannot be used as a function name.", nameof(name));
        }

        private static void EnsureArgCount(string funcName, object?[] args, int expected)
        {
            var actual = args.Length;
            if (actual != expected)
            {
                throw new TemplateExecutionException(
                    $"Function '{funcName}' expects {expected} argument(s), got {actual}.",
                    expression: funcName);
            }
        }

        private static T ConvertArg<T>(object? value, string funcName, int argPosition)
        {
            if (value is T typed)
                return typed;

            var targetType = typeof(T);
            var underlying = Nullable.GetUnderlyingType(targetType);

            if (value == null)
            {
                if (!targetType.IsValueType || underlying != null)
                    return default!;

                throw new TemplateExecutionException(
                    $"Argument {argPosition} of function '{funcName}' cannot be null (expected '{targetType.Name}').",
                    expression: funcName);
            }

            var effectiveTarget = underlying ?? targetType;
            if (TryConvertNumeric(value, effectiveTarget, out var converted))
                return (T)converted!;

            throw new TemplateExecutionException(
                $"Argument {argPosition} of function '{funcName}' cannot convert '{value.GetType().Name}' to '{targetType.Name}'.",
                expression: funcName);
        }

        private static bool TryConvertNumeric(object value, Type targetType, out object? converted)
        {
            if (IsNumericType(value.GetType()) && IsNumericType(targetType))
            {
                try
                {
                    converted = Convert.ChangeType(value, targetType, CultureInfo.InvariantCulture);
                    return true;
                }
                catch (Exception)
                {
                    converted = null;
                    return false;
                }
            }
            converted = null;
            return false;
        }

        private static bool IsNumericType(Type type)
        {
            switch (Type.GetTypeCode(type))
            {
                case TypeCode.SByte:
                case TypeCode.Byte:
                case TypeCode.Int16:
                case TypeCode.UInt16:
                case TypeCode.Int32:
                case TypeCode.UInt32:
                case TypeCode.Int64:
                case TypeCode.UInt64:
                case TypeCode.Single:
                case TypeCode.Double:
                case TypeCode.Decimal:
                    return true;
                default:
                    return false;
            }
        }
    }
}
