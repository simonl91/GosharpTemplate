using System.Diagnostics;
using System.Text;
using GosharpTemplate;

public static partial class PerfTemplates
{
    [GoTemplate("List.html", Entry = "table")]
    public static partial string RenderTable(List<Perf.TableItem> items);

    [GoTemplate("List.html", Entry = "table")]
    public static partial void RenderTable(List<Perf.TableItem> items, StringBuilder output);

    [GoTemplate("List.html", Entry = "table")]
    public static partial void RenderTable(List<Perf.TableItem> items, TextWriter writer);
}

public class Perf
{
    private const int WarmupRuns = 50;
    private const int MeasureRuns = 400;

    public static void Main(string[] args)
    {
        var runGo = args.Contains("--go", StringComparer.OrdinalIgnoreCase);

        Console.WriteLine("GosharpTemplate benchmark (List.html, 1,000 rows/op):");
        RunTable1000Items();

        if (runGo)
        {
            Console.WriteLine();
            Console.WriteLine("Go html/template benchmark:");
            RunGoComparison();
        }
    }

    private static void RunTable1000Items()
    {
        var listPath = Path.Combine(AppContext.BaseDirectory, "List.html");
        var template = new Template();
        template.ParseFiles(listPath);
        var items = GenerateRange(1000);
        var sb = new StringBuilder(1024 * 1024);

        Console.WriteLine($"{"Mode",-44} | {"Median (us)",11} | {"Mean (us)",10} | {"Alloc/op (B)",13} | {"Gen0/1k",7}");
        Console.WriteLine(new string('-', 98));

        Measure("[Runtime]   List.html -> string", () => template.ExecuteTemplate("table", items).Length);
        Measure("[Generated] List.html -> string", () => PerfTemplates.RenderTable(items).Length);
        Console.WriteLine(new string('-', 98));

        Measure("[Runtime]   List.html -> reused SB", () => { sb.Clear(); template.ExecuteTemplate("table", items, sb); return sb.Length; });
        Measure("[Generated] List.html -> reused SB", () => { sb.Clear(); PerfTemplates.RenderTable(items, sb); return sb.Length; });
        Console.WriteLine(new string('-', 98));

        Measure("[Runtime]   List.html -> TextWriter.Null", () => { template.ExecuteTemplate("table", items, TextWriter.Null); return 0; });
        Measure("[Generated] List.html -> TextWriter.Null", () => { PerfTemplates.RenderTable(items, TextWriter.Null); return 0; });
    }

    private static void Measure(string name, Func<int> action)
    {
        for (var i = 0; i < WarmupRuns; i++)
            action();

        Thread.Sleep(25);
        for (var i = 0; i < 15; i++)
            action();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var times = new double[MeasureRuns];
        var sw = new Stopwatch();
        var gen0Before = GC.CollectionCount(0);
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();

        for (var i = 0; i < MeasureRuns; i++)
        {
            sw.Restart();
            action();
            sw.Stop();
            times[i] = sw.Elapsed.TotalMicroseconds;
        }

        var allocAfter = GC.GetAllocatedBytesForCurrentThread();
        var gen0After = GC.CollectionCount(0);

        Array.Sort(times);
        var median = times[times.Length / 2];
        var mean = times.Average();
        var allocPerOp = (double)(allocAfter - allocBefore) / MeasureRuns;
        var gen0Per1k = (double)(gen0After - gen0Before) * 1000.0 / MeasureRuns;

        Console.WriteLine($"{name,-44} | {median,11:N1} | {mean,10:N1} | {allocPerOp,13:N0} | {gen0Per1k,7:N1}");
    }

    private static void RunGoComparison()
    {
        var perfGoPath = Path.Combine(AppContext.BaseDirectory, "perf.go");
        using var process = new Process();
        process.StartInfo.FileName = "go";
        process.StartInfo.Arguments = $"run \"{perfGoPath}\"";
        process.StartInfo.WorkingDirectory = AppContext.BaseDirectory;
        process.StartInfo.RedirectStandardOutput = true;
        process.StartInfo.RedirectStandardError = true;
        process.StartInfo.UseShellExecute = false;
        process.StartInfo.CreateNoWindow = true;
        process.Start();
        Console.WriteLine(process.StandardOutput.ReadToEnd());
        var err = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (!string.IsNullOrWhiteSpace(err))
            Console.Error.WriteLine(err);
    }

    public record Customer(
        string Name,
        string Address,
        string City,
        string Zip,
        string EMail,
        string Phone
    );

    public record TableItem(
        int Id,
        string Name,
        bool Valid,
        string Description,
        int Count,
        double Price,
        Customer Customer
    );

    private static List<TableItem> GenerateRange(int n)
    {
        var rng = new Random(42);
        var items = new List<TableItem>(n);
        for (var i = 1; i <= n; i++)
        {
            items.Add(
                new TableItem(
                    i,
                    $"Item{i}",
                    i % 2 == 0,
                    $"Description {i}",
                    i % 100,
                    rng.NextDouble() * 1000.0,
                    new Customer(
                        $"Customer {i}",
                        $"Customer Street {i}",
                        $"City{i}",
                        $"{i}",
                        $"Cust.omer{i}@email.com",
                        $"{i}"
                    )
                )
            );
        }
        return items;
    }
}
