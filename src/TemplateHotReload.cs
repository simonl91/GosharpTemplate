using System;
using System.Collections.Concurrent;
using System.IO;

namespace GosharpTemplate
{
    /// <summary>
    /// Controls development-time file hot-reload for source-generated <see cref="GoTemplateAttribute"/> methods.
    /// In Release builds, generated methods strip all hot-reload checks so no reflection or disk I/O is referenced.
    /// </summary>
    public static class TemplateHotReload
    {
        /// <summary>
        /// When <c>true</c> in a DEBUG build, generated file-based template methods check file modification
        /// timestamps on disk and re-parse changed templates via the runtime <see cref="Template"/> engine
        /// without requiring a rebuild. Defaults to <c>false</c>.
        /// </summary>
        public static bool Enabled { get; set; }

        /// <summary>
        /// Optional base directory used to resolve relative template file paths during hot-reload.
        /// When <c>null</c>, the full compile-time file paths captured by the source generator are used.
        /// </summary>
        public static string? BaseDirectory { get; set; }

        private sealed class CachedTemplate
        {
            public readonly DateTime[] Timestamps;
            public readonly Template Instance;

            public CachedTemplate(DateTime[] timestamps, Template instance)
            {
                Timestamps = timestamps;
                Instance = instance;
            }
        }

        private static readonly ConcurrentDictionary<string, CachedTemplate> Cache =
            new ConcurrentDictionary<string, CachedTemplate>(StringComparer.Ordinal);

        /// <summary>
        /// Clears all cached hot-reload templates.
        /// </summary>
        public static void ClearCache() => Cache.Clear();

        internal static Template GetOrReload(string cacheKey, string[] compileTimePaths, string[] relativeNames, bool autoEscapeHtml, int maxExecutionDepth)
        {
            var resolvedPaths = ResolvePaths(compileTimePaths, relativeNames);
            var timestamps = new DateTime[resolvedPaths.Length];
            for (var i = 0; i < resolvedPaths.Length; i++)
            {
                timestamps[i] = File.GetLastWriteTimeUtc(resolvedPaths[i]);
            }

            if (Cache.TryGetValue(cacheKey, out var cached) && TimestampsMatch(cached.Timestamps, timestamps))
            {
                return cached.Instance;
            }

            var options = new TemplateOptions
            {
                AutoEscapeHtml = autoEscapeHtml,
                MaxExecutionDepth = maxExecutionDepth
            };
            var template = new Template(options);
            template.ParseFiles(resolvedPaths);

            var updated = new CachedTemplate(timestamps, template);
            Cache[cacheKey] = updated;
            return template;
        }

        private static string[] ResolvePaths(string[] compileTimePaths, string[] relativeNames)
        {
            var baseDir = BaseDirectory;
            if (string.IsNullOrEmpty(baseDir))
            {
                return compileTimePaths;
            }

            var resolved = new string[relativeNames.Length];
            for (var i = 0; i < relativeNames.Length; i++)
            {
                var candidate = Path.Combine(baseDir, relativeNames[i]);
                resolved[i] = File.Exists(candidate) ? candidate : compileTimePaths[i];
            }
            return resolved;
        }

        private static bool TimestampsMatch(DateTime[] a, DateTime[] b)
        {
            if (a.Length != b.Length) return false;
            for (var i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i]) return false;
            }
            return true;
        }
    }
}
