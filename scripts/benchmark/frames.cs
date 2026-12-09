#:property PublishAot=false
#:property JsonSerializerIsReflectionEnabledByDefault=true

// Pretends to be a bunch of frames hitting one Frameinator, to see what a few tablets cost it.
//
// Each fake frame does what frame.js does: GET /frame/next, then GET the image it points at (the photo and the
// blurred background share one URL, so that's one download), and GET /frame/calendar once a minute. Then it waits
// for the interval. Frames start at random points in the first interval so they don't all fire at once.
//
//   dotnet run frames.cs -- --url http://localhost:5295 --frames 1,5,10,20 --interval 3 --duration 60 --pid 1234
//   dotnet run frames.cs -- --url http://localhost:5295 --stress 1,4,16,32 --duration 30 --pid 1234
//
//   --interval   seconds between slides (the real default is 30; 3 means 10x the real load per frame)
//   --stress     no waiting at all, just back to back, to find how many slides a second it can do
//   --pid        Frameinator's process id, to sample its CPU and memory while each stage runs
//   --key        the access key, if the frame needs ?key=

using System.Diagnostics;
using System.Text.Json.Nodes;

var url = (Arg("--url") ?? "http://localhost:5295").TrimEnd('/') + "/";
var interval = double.Parse(Arg("--interval") ?? "3");
var duration = TimeSpan.FromSeconds(double.Parse(Arg("--duration") ?? "60"));
var key = Arg("--key");
var pid = Arg("--pid") is { } p ? int.Parse(p) : (int?)null;
var stress = Arg("--stress");
var stages = (stress ?? Arg("--frames") ?? "1,5,10,20").Split(',').Select(int.Parse).ToArray();

using var http = new HttpClient(new SocketsHttpHandler { MaxConnectionsPerServer = 1000, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
{
    BaseAddress = new Uri(url),
    Timeout = TimeSpan.FromSeconds(60),
};

Console.WriteLine(stress is null
    ? $"{url}  interval {interval}s (real frames use 30s, so each fake frame is {30 / interval:0.#}x one tablet), {duration.TotalSeconds:0}s per stage"
    : $"{url}  stress: back to back, {duration.TotalSeconds:0}s per stage");
Console.WriteLine();
Console.WriteLine($"{(stress is null ? "frames" : "workers"),7} {"slides",7} {"/s",6} {"≈tablets",9} {"err",4}   {"next p50/p95/max ms",21}   {"image p50/p95/max ms",22}   {"MB",6} {"cpu %",6} {"mem MB",7}");

// One warm-up slide so JIT and the first pool build don't land in the first stage.
await Slide(new Stats(), CancellationToken.None);

foreach (var n in stages)
{
    var stats = new Stats();
    using var cts = new CancellationTokenSource(duration);
    var sampler = pid is { } id ? Sample(id, cts.Token) : Task.FromResult<(double, double)>((double.NaN, double.NaN));

    var clock = Stopwatch.StartNew();
    await Task.WhenAll(Enumerable.Range(0, n).Select(i => Frame(i, stats, cts.Token)));
    var seconds = clock.Elapsed.TotalSeconds;
    var (cpu, mem) = await sampler;

    var perSecond = stats.Slides / seconds;
    Console.WriteLine($"{n,7} {stats.Slides,7} {perSecond,6:0.0} {perSecond * 30,9:0} {stats.Errors,4}   {Pct(stats.Next),21}   {Pct(stats.Image),22}   {stats.Bytes / 1048576.0,6:0} {cpu,6:0} {mem,7:0}");
}

return 0;

async Task Frame(int i, Stats stats, CancellationToken ct)
{
    var random = new Random(i);
    var lastCalendar = DateTime.MinValue;
    try
    {
        if (stress is null)
        {
            await Task.Delay(TimeSpan.FromSeconds(random.NextDouble() * interval), ct);
        }

        while (!ct.IsCancellationRequested)
        {
            var started = Stopwatch.GetTimestamp();
            await Slide(stats, ct);

            // Real frames refresh the calendar once a minute; scaled the same as the interval.
            if (DateTime.UtcNow - lastCalendar > TimeSpan.FromSeconds(60 * interval / 30))
            {
                lastCalendar = DateTime.UtcNow;
                using var cal = await http.GetAsync(WithKey("frame/calendar?tz=America%2FDenver&off=360"), ct);
            }

            if (stress is null)
            {
                var wait = TimeSpan.FromSeconds(interval) - Stopwatch.GetElapsedTime(started);
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, ct);
                }
            }
        }
    }
    catch (OperationCanceledException) when (ct.IsCancellationRequested)
    {
        // the stage is over
    }
}

async Task Slide(Stats stats, CancellationToken ct)
{
    try
    {
        var t = Stopwatch.GetTimestamp();
        using var next = await http.GetAsync(WithKey("frame/next"), ct);
        var body = await next.Content.ReadAsStringAsync(ct);
        stats.AddNext(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
        if (!next.IsSuccessStatusCode)
        {
            stats.Error();
            return;
        }

        var src = JsonNode.Parse(body)!["src"]!.GetValue<string>();

        t = Stopwatch.GetTimestamp();
        using var image = await http.GetAsync(WithKey(src), HttpCompletionOption.ResponseHeadersRead, ct);
        var bytes = await image.Content.ReadAsByteArrayAsync(ct);
        stats.AddImage(Stopwatch.GetElapsedTime(t).TotalMilliseconds, bytes.Length);
        if (!image.IsSuccessStatusCode)
        {
            stats.Error();
            return;
        }

        stats.Slide();
    }
    catch (Exception) when (!ct.IsCancellationRequested)
    {
        stats.Error();
    }
}

// Average CPU (100 = one core flat out) and peak working set of the Frameinator process over the stage.
async Task<(double Cpu, double MemMb)> Sample(int id, CancellationToken ct)
{
    using var process = Process.GetProcessById(id);
    var cpuStart = process.TotalProcessorTime;
    var wall = Stopwatch.StartNew();
    double peak = 0;
    while (!ct.IsCancellationRequested)
    {
        process.Refresh();
        peak = Math.Max(peak, process.WorkingSet64 / 1048576.0);
        try { await Task.Delay(250, ct); } catch (OperationCanceledException) { }
    }

    process.Refresh();
    return ((process.TotalProcessorTime - cpuStart).TotalMilliseconds / wall.Elapsed.TotalMilliseconds * 100, peak);
}

string WithKey(string path) =>
    key is null ? path : path + (path.Contains('?') ? "&" : "?") + "key=" + Uri.EscapeDataString(key);

static string Pct(List<double> values)
{
    if (values.Count == 0)
    {
        return "-";
    }

    var sorted = values.Order().ToList();
    double At(double q) => sorted[(int)Math.Min(sorted.Count - 1, Math.Round(q * (sorted.Count - 1)))];
    return $"{At(0.5):0}/{At(0.95):0}/{sorted[^1]:0}";
}

string? Arg(string name)
{
    var at = Array.IndexOf(args, name);
    return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
}

sealed class Stats
{
    private readonly Lock _gate = new();
    public List<double> Next { get; } = [];
    public List<double> Image { get; } = [];
    public int Slides { get; private set; }
    public int Errors { get; private set; }
    public long Bytes { get; private set; }

    public void AddNext(double ms) { lock (_gate) { Next.Add(ms); } }
    public void AddImage(double ms, int bytes) { lock (_gate) { Image.Add(ms); Bytes += bytes; } }
    public void Slide() { lock (_gate) { Slides++; } }
    public void Error() { lock (_gate) { Errors++; } }
}
