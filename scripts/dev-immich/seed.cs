#:package SixLabors.ImageSharp@3.1.12
#:property PublishAot=false
#:property JsonSerializerIsReflectionEnabledByDefault=true

// Staying on 3.1.x: 3.2 wants a Six Labors license key. 3.1.12 still flags two advisories, but both are in the TIFF
// code, and this only ever decodes and encodes JPEGs (--keep-exif uploads files without opening them).

// Fills a dev Immich with photos so the frame can be tested and benchmarked without touching a real library.
//
//   $env:IMMICH_DEV_KEY = "<key>"      (needs asset.upload, album.read, album.create, albumAsset.create)
//
//   dotnet run seed.cs -- --url http://<ip>:2283 --count 5000            fake photos -> Bench-100/1000/5000
//   dotnet run seed.cs -- --url http://<ip>:2283 --from C:\photos\real   your JPEGs + fake EXIF -> Bench-Real
//   dotnet run seed.cs -- --url http://<ip>:2283 --from C:\photos\odd --keep-exif   as-is -> Bench-Odd
//   dotnet run seed.cs -- --out C:\temp\fake --count 10                   just write the files, no upload
//
//   --album <name> picks the album for --from. --width changes the fake photos' size (default 4000).
//
// Everything is generated from the photo's number (or its place in the folder, sorted by name), so running it again
// makes the exact same files. Immich spots those as duplicates and hands back the existing id, so a re-run just
// fixes up the albums.

using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Metadata.Profiles.Exif;
using SixLabors.ImageSharp.PixelFormats;

var url = Arg("--url");
var outDir = Arg("--out");
var fromDir = Arg("--from");
var keepExif = args.Contains("--keep-exif");
var width = int.Parse(Arg("--width") ?? "4000");

if (url is null && outDir is null)
{
    Console.WriteLine("Pass --url http://<immich>:2283 to upload, or --out <folder> to just write the files.");
    return 1;
}

if (keepExif && fromDir is null)
{
    Console.WriteLine("--keep-exif only makes sense with --from <folder>.");
    return 1;
}

// With --from, the folder's files in name order. JPEGs only when we're writing EXIF into them; anything Immich takes
// when they're uploaded untouched.
string[] jpegs = [".jpg", ".jpeg"];
string[] anything = [".jpg", ".jpeg", ".png", ".heic", ".heif", ".webp", ".tif", ".tiff", ".dng", ".avif"];
var files = fromDir is null
    ? []
    : Directory.GetFiles(fromDir)
        .Where(f => (keepExif ? anything : jpegs).Contains(Path.GetExtension(f).ToLowerInvariant()))
        .Order(StringComparer.OrdinalIgnoreCase)
        .ToArray();

if (fromDir is not null && files.Length == 0)
{
    Console.WriteLine($"No {(keepExif ? "image" : "JPEG")} files in {fromDir}.");
    return 1;
}

var count = fromDir is null ? int.Parse(Arg("--count") ?? "5000") : files.Length;

// Place, UTC offset. Singapore is there on purpose: city and country are the same, so the overlay should show it once.
(string Name, double Lat, double Lon, string Offset)[] places =
[
    ("Salt Lake City", 40.7608, -111.8910, "-06:00"),
    ("Calgary", 51.0447, -114.0719, "-06:00"),
    ("New York", 40.7128, -74.0060, "-04:00"),
    ("London", 51.5074, -0.1278, "+01:00"),
    ("Paris", 48.8566, 2.3522, "+02:00"),
    ("Reykjavik", 64.1466, -21.9426, "+00:00"),
    ("Tokyo", 35.6762, 139.6503, "+09:00"),
    ("Sydney", -33.8688, 151.2093, "+10:00"),
    ("Singapore", 1.3521, 103.8198, "+08:00"),
];
string[] descriptions = ["Sunset from the overlook", "Family dinner", "First snow", "Road trip", "Birthday", "At the lake"];

HttpClient? http = null;
if (url is not null)
{
    var key = Environment.GetEnvironmentVariable("IMMICH_DEV_KEY");
    if (string.IsNullOrWhiteSpace(key))
    {
        Console.WriteLine("Set IMMICH_DEV_KEY to the dev instance's API key first.");
        return 1;
    }

    http = new HttpClient { BaseAddress = new Uri(url.TrimEnd('/') + "/"), Timeout = TimeSpan.FromMinutes(5) };
    http.DefaultRequestHeaders.Add("x-api-key", key.Trim());
}
else
{
    Directory.CreateDirectory(outDir!);
}

var ids = new string[count];
var done = 0;
var started = DateTime.UtcNow;

await Parallel.ForEachAsync(Enumerable.Range(0, count), new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (i, ct) =>
{
    var (bytes, takenUtc, fileName) = fromDir is null ? MakePhoto(i)
        : keepExif ? AsIs(files[i])
        : WithFakeExif(i, files[i]);

    if (http is null)
    {
        await File.WriteAllBytesAsync(Path.Combine(outDir!, fileName), bytes, ct);
    }
    else
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "assetData", fileName);
        form.Add(new StringContent(takenUtc.ToString("O")), "fileCreatedAt");
        form.Add(new StringContent(takenUtc.ToString("O")), "fileModifiedAt");
        form.Add(new StringContent(fileName), "filename");

        using var response = await http.PostAsync("api/assets", form, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new Exception($"Upload of {fileName} failed: {(int)response.StatusCode} {body}");
        }

        ids[i] = JsonNode.Parse(body)!["id"]!.GetValue<string>();   // status is "created" or "duplicate"
    }

    var n = Interlocked.Increment(ref done);
    if (n % 50 == 0 || n == count)
    {
        Console.WriteLine($"{n}/{count} ({(DateTime.UtcNow - started).TotalSeconds:0}s)");
    }
});

if (http is null)
{
    Console.WriteLine($"Wrote {count} photos to {outDir}");
    return 0;
}

if (fromDir is not null)
{
    var name = Arg("--album") ?? (keepExif ? "Bench-Odd" : "Bench-Real");
    await FillAlbumAsync(name, ids);
    return 0;
}

// Nested albums so pool size can be compared: Bench-100 is the first 100, Bench-1000 the first 1000, and so on.
foreach (var size in new[] { 100, 1000, count }.Where(s => s <= count).Distinct())
{
    await FillAlbumAsync($"Bench-{size}", ids.Take(size).ToArray());
}

return 0;

async Task FillAlbumAsync(string name, string[] assetIds)
{
    var albums = await http!.GetFromJsonAsync<JsonArray>("api/albums");
    var albumId = albums?.FirstOrDefault(a => a?["albumName"]?.GetValue<string>() == name)?["id"]?.GetValue<string>();
    if (albumId is null)
    {
        using var created = await http.PostAsJsonAsync("api/albums", new { albumName = name });
        created.EnsureSuccessStatusCode();
        albumId = (await created.Content.ReadFromJsonAsync<JsonObject>())!["id"]!.GetValue<string>();
    }

    foreach (var chunk in assetIds.Chunk(500))
    {
        using var add = await http.PutAsJsonAsync($"api/albums/{albumId}/assets", new { ids = chunk });
        add.EnsureSuccessStatusCode();
    }

    Console.WriteLine($"{name}: {assetIds.Length} photos");
}

// A fake photo: a gradient with grain, so the JPEG ends up phone-photo sized. Every 4th one is portrait.
(byte[] Bytes, DateTime TakenUtc, string FileName) MakePhoto(int i)
{
    var (w, h) = i % 4 == 3 ? (width * 3 / 4, width) : (width, width * 3 / 4);
    using var image = new Image<Rgb24>(w, h);
    var hue = i * 37 % 360;
    image.ProcessPixelRows(rows =>
    {
        var noise = new Random(i);
        for (var y = 0; y < rows.Height; y++)
        {
            var row = rows.GetRowSpan(y);
            for (var x = 0; x < row.Length; x++)
            {
                var light = 0.25 + 0.5 * y / rows.Height;
                var (r, g, b) = FromHsl((hue + 60.0 * x / row.Length) % 360, 0.6, light);
                var grain = noise.Next(-24, 25);
                row[x] = new Rgb24(Clamp(r + grain), Clamp(g + grain), Clamp(b + grain));
            }
        }
    });

    var (exif, takenUtc) = FakeExif(i);
    image.Metadata.ExifProfile = exif;
    return (Jpeg(image), takenUtc, $"fake-{i:D5}.jpg");
}

// One of your JPEGs with the same kind of fake date, place and description written in. It gets re-encoded, so the
// original file isn't changed.
(byte[] Bytes, DateTime TakenUtc, string FileName) WithFakeExif(int i, string path)
{
    using var image = Image.Load(path);
    var (exif, takenUtc) = FakeExif(i);
    if (image.Metadata.ExifProfile?.TryGetValue(ExifTag.Orientation, out var orientation) == true)
    {
        exif.SetValue(ExifTag.Orientation, orientation.Value);   // keep sideways phone shots the right way up
    }

    image.Metadata.ExifProfile = exif;
    return (Jpeg(image), takenUtc, $"real-{Path.GetFileNameWithoutExtension(path)}.jpg");
}

// Uploaded byte for byte, so Immich sees whatever odd metadata the file already has.
static (byte[] Bytes, DateTime TakenUtc, string FileName) AsIs(string path) =>
    (File.ReadAllBytes(path), File.GetLastWriteTimeUtc(path), Path.GetFileName(path));

// Dates over the last few years in one of the places above. Every 10th is at 23:30 local, which is the next day in
// UTC for places west of UTC, so the overlay's date has to come from the local time to be right. Every 12th has no
// EXIF date (falls back to the file date), every 5th has no GPS, and about a third have a description.
(ExifProfile Exif, DateTime TakenUtc) FakeExif(int i)
{
    var random = new Random(1000 + i);
    var place = places[i % places.Length];

    var local = new DateTime(2022, 1, 1).AddDays(random.Next(0, 365 * 4)).AddMinutes(random.Next(6 * 60, 22 * 60));
    if (i % 10 == 0)
    {
        local = local.Date.AddHours(23).AddMinutes(30);
    }

    var offset = TimeSpan.Parse(place.Offset.TrimStart('+'));
    var takenUtc = DateTime.SpecifyKind(local - offset, DateTimeKind.Utc);

    var exif = new ExifProfile();
    exif.SetValue(ExifTag.Make, "Frameinator");
    exif.SetValue(ExifTag.Model, "Fake Camera");

    if (i % 12 != 0)
    {
        exif.SetValue(ExifTag.DateTimeOriginal, local.ToString("yyyy:MM:dd HH:mm:ss"));
        exif.SetValue(ExifTag.OffsetTimeOriginal, place.Offset);
    }

    if (i % 5 != 0)
    {
        exif.SetValue(ExifTag.GPSLatitudeRef, place.Lat >= 0 ? "N" : "S");
        exif.SetValue(ExifTag.GPSLatitude, ToDms(place.Lat));
        exif.SetValue(ExifTag.GPSLongitudeRef, place.Lon >= 0 ? "E" : "W");
        exif.SetValue(ExifTag.GPSLongitude, ToDms(place.Lon));
    }

    if (i % 3 == 0)
    {
        exif.SetValue(ExifTag.ImageDescription, $"{descriptions[i % descriptions.Length]} (#{i})");
    }

    return (exif, takenUtc);
}

static byte[] Jpeg(Image image)
{
    using var stream = new MemoryStream();
    image.SaveAsJpeg(stream, new JpegEncoder { Quality = 90 });
    return stream.ToArray();
}

static Rational[] ToDms(double value)
{
    value = Math.Abs(value);
    var degrees = (uint)value;
    var minutes = (uint)((value - degrees) * 60);
    var seconds = (value - degrees - minutes / 60.0) * 3600;
    return [new Rational(degrees, 1), new Rational(minutes, 1), new Rational((uint)(seconds * 100), 100)];
}

static (double R, double G, double B) FromHsl(double h, double s, double l)
{
    var c = (1 - Math.Abs(2 * l - 1)) * s;
    var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
    var m = l - c / 2;
    var (r, g, b) = h switch
    {
        < 60 => (c, x, 0.0),
        < 120 => (x, c, 0.0),
        < 180 => (0.0, c, x),
        < 240 => (0.0, x, c),
        < 300 => (x, 0.0, c),
        _ => (c, 0.0, x),
    };
    return ((r + m) * 255, (g + m) * 255, (b + m) * 255);
}

static byte Clamp(double v) => (byte)Math.Clamp(v, 0, 255);

string? Arg(string name)
{
    var at = Array.IndexOf(args, name);
    return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
}
