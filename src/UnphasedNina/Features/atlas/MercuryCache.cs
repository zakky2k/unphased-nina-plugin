// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.atlas;

internal sealed class MercuryCache : IDisposable {
    internal const string ManifestName = "mercury-cache-set.json";
    private const int ManifestLimit = 1024 * 1024;
    private const int Side = 512;
    private const float DemStep = 0.5f;
    internal static string ManifestFor(string body) => body + "-cache-set.json";
    internal static string PrefixFor(string body) => body + "-atlas/";
    internal static string InstalledFolder => Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "Unphased", "mercury-atlas");

    private sealed record Member(string Path, long Bytes, string Sha256);
    private sealed record Level(int Width, int Height, string Photo, string Terrain,
        string RgbB = null, string MethaneA = null, string MethaneB = null, string Colour = null,
        string RgbC = null, string MethaneC = null) {
        internal string For(string key) => key switch {
            "photo" => Photo, "colour" => Colour, "rgbB" => RgbB, "methaneA" => MethaneA, "methaneB" => MethaneB,
            "rgbC" => RgbC, "methaneC" => MethaneC,
            _ => throw Invalid("OPAL band")
        };
    }
    private sealed record Source(string Id, string Credits, string Sha256, string Rotation, string Filter, JsonElement Grid = default, long Bytes = 0) {
        internal T Projection<T>() where T : class {
            if (Grid.ValueKind != JsonValueKind.Object) return null;
            try { return Grid.Deserialize<T>(MarsCache.Json); }
            catch (JsonException error) { throw new InvalidDataException("Invalid raster source grid.", error); }
        }
    }
    private sealed record Codecs(string Photo, string Terrain, double? HeightStep,
        string Ssi5700, string Ssi5713, string Ssi9426, string RgbB, string MethaneA, string MethaneB,
        string RgbC = null, string MethaneC = null) {
        [System.Text.Json.Serialization.JsonExtensionData]
        public Dictionary<string, JsonElement> Extra { get; set; }
        internal string For(string id) => id switch {
            "photo" => Photo, "rgbB" => RgbB, "methaneA" => MethaneA, "methaneB" => MethaneB,
            "rgbC" => RgbC, "methaneC" => MethaneC,
            "ssi5700" => Ssi5700, "ssi5713" => Ssi5713, "ssi9426" => Ssi9426,
            _ => id != null && Extra != null && Extra.TryGetValue(id, out var item) &&
                 item.ValueKind == JsonValueKind.String ? item.GetString() : null
        };
    }
    private sealed record Manifest(string Format, string Body, string Id, string Label, string Credits,
        Source[] Sources, Level[] Levels, Member[] Files, Codecs Codecs, string Channels, string[] Observations, string[] Bands,
        Footprint[] Radar, string RadarEdition, string Registration) {
        [System.Text.Json.Serialization.JsonIgnore]
        internal string DisplayCredits { get; init; }
    }
    private sealed record Footprint(string Code, string Look, int Width, int Height);
    internal bool Ganymede => manifest.Body == "ganymede";
    internal bool Titan => manifest.Body == "titan";
    private static Level TitanLevel(string key) {
        var grid = TitanGrid.All[key];
        return new(grid.Width,grid.Height,key+".zip",null);
    }

    private static void CheckTitan(Manifest m) {
        if (m.Format != "unphased-titan-cache-v2" || m.Channels != "LA" ||
            m.Observations is not { Length: <= 17 } || m.Levels[0].Terrain != null ||
            m.Codecs is not { Ssi5700: null, Ssi5713: null, Ssi9426: null, RgbB: null, MethaneA: null, MethaneB: null, HeightStep: null } ||
            (m.Codecs.Extra?.Count ?? 0) != m.Observations.Length ||
            m.Levels[0].Width != TitanGrid.All["photo"].Width ||
            !TitanGrid.All.Keys.Where(k => k != "photo" && m.Observations.Contains(k)).SequenceEqual(m.Observations))
            throw Invalid("Titan layers");
        foreach (var source in m.Sources)
            if (source?.Id == null || !TitanGrid.All.TryGetValue(source.Id, out var grid)
                || source.Sha256 != grid.Sha256 || source.Bytes != grid.Size ||
                source.Projection<TitanGrid>() is not { } projection || !grid.Matches(projection))
                throw Invalid("Titan source or grid");
    }

    internal bool Europa => manifest.Body == "europa";
    internal bool Includes(string key) => manifest.Observations?.Contains(key) == true;
    internal bool ReliefAvailable(string band) => Europa ? Includes(band + "dem") : HasTerrain;
    private static Level EuropaLevel(string key) {
        var g = GalileoGrid.Europa[key];
        return key.EndsWith("dem", StringComparison.Ordinal)
            ? new(g.Width,g.Height,null,key+".zip") : new(g.Width,g.Height,key+".zip",null);
    }

    private static void CheckGalileo(Manifest m, IReadOnlyDictionary<string, GalileoGrid> products) {
        string body = m.Body;
        if (m.Channels != "LA" || m.Format != $"unphased-{body}-cache-v2" || m.Levels[0].Terrain != null ||
            m.Observations is not { Length: <= 10 } || m.Codecs == null ||
            (m.Codecs.Extra?.Count ?? 0) != m.Observations.Length ||
            m.Codecs is not { Ssi5700: null, Ssi5713: null, Ssi9426: null, RgbB: null, MethaneA: null, MethaneB: null, HeightStep: null })
            throw Invalid($"{body} layers");
        // Single-mosaic bodies have exactly one native grid and no optional layers.
        if (products.Count == 1 && (m.Observations.Length != 0 || m.Levels[0].Width != products["photo"].Width ||
            m.Sources is not [{ Id: "photo" }] || m.Sources[0].Bytes != products["photo"].Size))
            throw Invalid($"{body} global mosaic");
        if (body == "ganymede") {
            bool colour = m.Observations is ["colour"];
            if (m.Levels[0].Width is not (16540 or 516) || m.Observations.Length != (colour ? 1 : 0) ||
                m.Registration != (colour ? "usgs-ssi-v1" : null) ||
                (colour ? m.Bands is not ["photo", "colour"] : m.Bands is not ["photo"]))
                throw Invalid("Ganymede registration or bands");
        }
        foreach (var source in m.Sources) {
            if (source?.Id == null || !products.TryGetValue(source.Id, out var product) ||
                source.Sha256 != product.Sha256 || source.Projection<GalileoGrid>() is not { } projection ||
                projection with { Name = product.Name, Sha256 = product.Sha256, Size = product.Size } != product)
                throw Invalid($"{body} source or registration");
        }
    }

    internal bool Venus => manifest.Body == "venus";
    internal static (int X, int Y, int Width, int Height) Window(string key) {
        if (key == null || !key.StartsWith("sar", StringComparison.Ordinal) || key.Length > 26)
            throw Invalid("radar window");
        var fields = key[3..].Split('_');
        if (fields.Length != 4 || !int.TryParse(fields[0], out int x) || !int.TryParse(fields[1], out int y) ||
            !int.TryParse(fields[2], out int w) || !int.TryParse(fields[3], out int h) ||
            key != $"sar{x}_{y}_{w}_{h}" || x < 0 || x >= VenusGrid.Width || y < 0 ||
            w is < 1 or > 8192 || h is < 1 or > 2048 || y > VenusGrid.Height-h)
            throw Invalid("radar bounds");
        return (x,y,w,h);
    }
    private static Level RadarLevel(string key) {
        var window = Window(key);
        return new(window.Width,window.Height,key+".zip",null);
    }
    private static readonly string[] OpalBands = ["photo", "rgbB", "rgbC", "methaneA", "methaneB", "methaneC"];
    internal bool Saturn => manifest.Body == "saturn";
    // The illustrative layer belongs to the viewer, never to an imported OPAL manifest.
    private byte[] visualMap;
    internal bool Bundled { get; private init; }
    internal bool CacheUnavailable { get; private init; }

    internal static string BundledLabel(string body) => body switch {
        "venus" => "Bundled cloud illustration",
        "titan" => "Bundled illustrative haze",
        "mercury" or "jupiter" or "saturn" or "uranus" or "neptune" => "Bundled illustration",
        "io" or "europa" or "ganymede" or "callisto" or "enceladus" => "Bundled mosaic",
        _ => throw new ArgumentOutOfRangeException(nameof(body))
    };

    // Viewer defaults never enter the ZIP reader or the installed cache directory.
    internal static MercuryCache OpenBundled(string body, bool unavailable = false) {
        string label = BundledLabel(body);
        var (width, credits) = body switch {
            "titan" => (512, "Orrery simulation"),
            "enceladus" => (1024, "Cassini ISS · NASA/JPL/Space Science Institute · USGS · February 2010"),
            "io" or "europa" or "ganymede" or "callisto" => (1024, "NASA/JPL/USGS"),
            _ => (body is "mercury" or "venus" or "jupiter" or "saturn" ? 4096 : 2048, "© Solar System Scope · solarsystemscope.com/textures · CC BY 4.0")
        };
        var index = new Manifest("bundled", body, "orrery-" + body, label, credits,
            [], [new Level(width, width / 2, null, null)], [], null, "rgb", [], [], [], null, null);
        return new MercuryCache(null, index) { Bundled = true, CacheUnavailable = unavailable };
    }

    internal static MercuryCache OpenViewer(string folder, string body) {
        if (!File.Exists(Path.Combine(folder, ManifestFor(body)))) return OpenBundled(body);
        try { return Open(folder, body); }
        catch (Exception ex) when (IsCacheError(ex)) {
            NINA.Core.Utility.Logger.Error("Could not open installed Atlas map for " + body, ex);
            return OpenBundled(body, unavailable: true);
        }
    }

    internal static bool IsCacheError(Exception ex) =>
        ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException;

    // The native Orrery reads the same catalogue and model pack from the plugin folder.
    // Read just the requested JPEG and release the stream after decoding.
    private static Stream OpenVisualMap(string body, int width) {
        var assembly = typeof(MercuryCache).Assembly;
        string folder = Path.Combine(Path.GetDirectoryName(assembly.Location), "orrery");
        string name = char.ToUpperInvariant(body[0]) + body[1..];
        using var catalogue = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "catalogue.json")));
        var index = catalogue.RootElement;
        static bool Number(JsonElement value, out int number) {
            number = 0;
            return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out number);
        }
        if (index.ValueKind != JsonValueKind.Object || !index.TryGetProperty("version", out var version) ||
            !Number(version, out int format) || format != 1 ||
            !index.TryGetProperty("jpegWidths", out var widths) || widths.ValueKind != JsonValueKind.Object ||
            !widths.TryGetProperty(name, out var grid) || !Number(grid, out int pixels) || pixels != width ||
            !index.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Object ||
            !assets.TryGetProperty(name, out var range) || range.ValueKind != JsonValueKind.Array ||
            range.GetArrayLength() != 2 || !Number(range[0], out int offset) || !Number(range[1], out int size))
            throw Invalid("shared map index");
        using var pack = File.OpenRead(Path.Combine(folder, "models.bin"));
        if (offset < 0 || size <= 0 || size > width * width * 2 || offset > pack.Length - size)
            throw Invalid("shared map range");
        pack.Position = offset;
        byte[] jpeg = new byte[size];
        pack.ReadExactly(jpeg);
        return new MemoryStream(jpeg, writable: false);
    }

    private byte[] VisualMap() {
        lock (tiles) {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (visualMap != null) return visualMap;
            int width = Bundled ? manifest.Levels[0].Width : 2048;
            return visualMap = DecodeVisualMap(manifest.Body, width);
        }
    }

    internal static byte[] DecodeVisualMap(string body, int width) {
        using var stream = OpenVisualMap(body, width);
        var decoder = new System.Windows.Media.Imaging.JpegBitmapDecoder(stream,
            System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreColorProfile, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        var frame = decoder.Frames[0];
        if (frame.PixelWidth != width || frame.PixelHeight != width / 2) throw Invalid("visual map grid");
        var rgb = new System.Windows.Media.Imaging.FormatConvertedBitmap(frame, System.Windows.Media.PixelFormats.Rgb24, null, 0);
        var pixels = new byte[width * frame.PixelHeight * 3];
        rgb.CopyPixels(pixels, width * 3, 0);
        return pixels;
    }

    internal static int VisualPixel(double latitude, double longitude, int width) {
        // Orrery globe.js places the prime meridian at horizontal centre.
        var (u, v) = MercuryGrid.Cell(longitude + 180, latitude, width, width / 2);
        return (v * width + u) * 3;
    }

    internal bool IceGiant => manifest.Body is "uranus" or "neptune";
    internal string IceObservation(string key) => (manifest.Body, key) switch {
        ("uranus", "photo") => "A · 16 Nov 2018 10:23-21:34 UTC",
        ("uranus", "rgbB") => "B · 17 Nov 2018 02:16-16:37 UTC",
        ("uranus", "methaneA") => "A · 16 Nov 2018 10:45-21:55 UTC",
        ("uranus", "methaneB") => "B · 17 Nov 2018 02:38-16:59 UTC",
        ("neptune", "photo") => "A · 09 Sep 2018 19:51-10 Sep 08:25 UTC",
        ("neptune", "methaneA") => "A · 09 Sep 2018 20:05-10 Sep 08:41 UTC",
        ("neptune", "rgbB") => "B · 05 Nov 2018 04:00-13:36 UTC",
        ("neptune", "methaneB") => "B · 05 Nov 2018 04:17-13:52 UTC",
        ("neptune", "rgbC") => "C · 05 Nov 2018 18:18-06 Nov 08:40 UTC",
        ("neptune", "methaneC") => "C · 05 Nov 2018 18:35-06 Nov 08:56 UTC",
        _ => throw Invalid("OPAL epoch")
    };
    internal bool Opal => Jupiter || Saturn || IceGiant;
    private SaturnMaterial rings;
    internal SaturnMaterial Rings => rings ??= new SaturnMaterial();
    internal bool Jupiter => manifest.Body == "jupiter";
    internal string[] ViewerBands => Bundled ? [] : IceGiant ? [..Bands, "visual"] : Bands;
    internal string[] Bands => Bundled ? [] : Europa
        ? ["photo", ..GalileoGrid.Europa.Keys.Where(k => k != "photo" && !k.EndsWith("dem", StringComparison.Ordinal)
            && (Includes(k) || Includes(k+"dem")))]
        : Venus || Titan ? ["photo", ..manifest.Observations] : manifest.Bands ?? [];
    internal static bool Methane(string key) => key is "methaneA" or "methaneB" or "methaneC";

    private static HashSet<string> CheckOpal(Manifest m) {
        bool ice = m.Body is "uranus" or "neptune";
        if (m.Channels != "OPAL" || m.Format != $"unphased-{m.Body}-cache-v2" || m.Observations != null ||
            m.Codecs == null || m.Codecs.Terrain != null || m.Bands is not { Length: > 0 and <= 6 } ||
            !OpalBands.Where(b => m.Bands.Contains(b)).SequenceEqual(m.Bands) ||
            m.Bands.Contains("methaneA") && !m.Bands.Contains("photo") ||
            m.Bands.Contains("rgbC") && m.Body != "neptune" ||
            m.Bands.Contains("methaneC") && !m.Bands.Contains("rgbC") ||
            m.Bands.Contains("methaneB") && !m.Bands.Contains("rgbB")) throw Invalid("OPAL selection");
        var ids = new HashSet<string>();
        foreach (var band in OpalBands) {
            var codec = m.Codecs.For(band);
            if (!m.Bands.Contains(band)) {
                if (codec != null) throw Invalid("unselected band");
                continue;
            }
            if (codec is not ("deflate" or "png" or "jpeg")) throw Invalid("band encoding");
            string rotation = band == "photo" ? "a" : band[^1..].ToLowerInvariant();
            if (Methane(band)) ids.Add(rotation + (ice || m.Body == "saturn" ? "fq727n" : "fq889n"));
            else foreach (string filter in ice ? new[] { "f657n", "f547m", "f467m" } : new[] { "f631n", "f502n", "f395n" }) ids.Add(rotation + filter);
        }
        foreach (var s in m.Sources)
            if (s == null || !ids.Contains(s.Id) || s.Rotation != s.Id[..1].ToUpperInvariant() ||
                s.Filter != s.Id[1..].ToUpperInvariant()) throw Invalid("OPAL rotation or filter");
        return ids;
    }
    private static Level RegionalLevel(string key) => key switch {
        "terrain" => new(286, 641, null, "terrain0.zip"),
        "ssi5700" or "ssi5713" => new(1391, 3118, key + ".zip", null),
        "ssi9426" => new(807, 1808, key + ".zip", null),
        _ => throw Invalid("regional product")
    };
    internal bool Io => manifest.Body == "io";
    internal IEnumerable<string> Days => !Io ? [] : (manifest.Observations ?? []).Select(IoGrid.Day).Distinct();
    internal readonly record struct Sample(byte Intensity, bool Valid, float Height, byte Green = 0, byte Blue = 0);

    private readonly Manifest manifest;
    private readonly string folder;
    private readonly Dictionary<string, ZipArchive> archives = new();
    private readonly Dictionary<(string, int, int), byte[]> tiles = new();
    private readonly Queue<(string, int, int)> admissionOrder = new();
    private bool disposed;

    internal string Id => manifest.Id;
    internal string Label => manifest.Label;
    internal string Credits => manifest.Credits;
    internal string DisplayCredits => manifest.DisplayCredits ?? Credits;
    internal bool HasTerrain => manifest.Levels[0].Terrain != null || Europa && manifest.Observations.Any(k => k.EndsWith("dem", StringComparison.Ordinal));

    private MercuryCache(string folder, Manifest index) {
        this.folder = folder;
        manifest = index;
    }

    private static InvalidDataException Invalid(string name) => new($"Invalid raster cache: {name}.");
    private static bool Digest(string value) => CacheSources.IsDigest(value);

    private static Manifest Parse(byte[] bytes, string body) {
        Manifest m;
        try { m = JsonSerializer.Deserialize<Manifest>(bytes, MarsCache.Json); }
        catch (JsonException error) { throw new InvalidDataException("Invalid raster manifest.", error); }
        string prefix = $"unphased-{body}-cache-v";
        if (m?.Body != body || (m.Format != prefix + "1" && m.Format != prefix + "2" &&
                !(body == "mercury" && m.Format == prefix + "3")) || m is not {
                Levels.Length: >= 1 and <= 6,
                Files.Length: >= 1 and <= 44, Sources.Length: >= 1 and <= 34 } ||
            !Guid.TryParseExact(m.Id, "N", out _) || string.IsNullOrWhiteSpace(m.Label) || m.Label.Length > 512 ||
            string.IsNullOrWhiteSpace(m.Credits) || m.Levels[0] == null) throw Invalid(ManifestFor(body));

        bool terrain = m.Levels[0].Terrain != null, io = body == "io";
        bool opal = body is "jupiter" or "saturn" or "uranus" or "neptune", venus = body == "venus";
        bool europa = body == "europa";
        bool titan = body == "titan";
        if (titan) CheckTitan(m);
        bool ganymede = body == "ganymede";
        var grids = GalileoGrid.ForBody(body);
        if (grids != null) CheckGalileo(m, grids);
        if (!ganymede && m.Registration != null) throw Invalid("unexpected registration");
        if (!venus && ((!titan && !europa && (m.Files.Length > 12 || m.Sources.Length > (body == "neptune" ? 12 : 8))) || m.Radar != null || m.RadarEdition != null))
            throw Invalid("unexpected radar metadata");
        if (venus) {
            if (m.Channels != "RGBA" || m.Format != prefix+"2" || m.Observations is not { Length: <= 32 } ||
                m.Radar == null || m.Radar.Length != m.Observations.Length ||
                m.RadarEdition != (m.Radar.Length == 0 ? null : "f242b14ace35ace3f9c81422c9c1a2ee-6979"))
                throw Invalid("radar edition");
            for (int i=0; i<m.Radar.Length; i++) {
                var region = m.Radar[i];
                var window = Window(m.Observations[i]);
                if (region == null || region.Code != m.Observations[i] || region.Look != "left" ||
                    region.Width != window.Width || region.Height != window.Height) throw Invalid("radar metadata");
            }
        }
        if (!opal && !ganymede && m.Bands != null) throw Invalid("unexpected bands");
        var sourceIds = opal ? CheckOpal(m) : new HashSet<string> { "photo" };
        if (!titan && !opal && !venus && grids == null && (io ? m.Channels != "RGBA" || m.Format != prefix + "2" || m.Observations is not { Length: <= 3 }
               : m.Channels != null || m.Observations != null)) throw Invalid("channels or observations");
        if (m.Format == "unphased-mercury-cache-v3") {
            if (!terrain || m.Codecs is not { Photo: "deflate" or "jpeg" or "png",
                    Terrain: "height-delta-native", HeightStep: DemStep })
                throw Invalid("native height codec");
        } else if (opal) {
            if (terrain) throw Invalid("OPAL terrain");
        } else if (m.Format == prefix + "2") {
            if (m.Codecs?.Photo is not ("deflate" or "jpeg" or "png") ||
                (terrain ? m.Codecs.Terrain is not ("deflate" or "height-delta") : m.Codecs.Terrain != null))
                throw Invalid("layer codecs");
        } else if (m.Codecs != null) throw Invalid("legacy codecs");
        if (terrain) sourceIds.Add("terrain");
        foreach (var id in m.Observations ?? [])
            if (id == null || !sourceIds.Add(id) || (europa && id.EndsWith("dem", StringComparison.Ordinal)
                ? m.Codecs.For(id) is not ("deflate" or "height-delta")
                : m.Codecs.For(id) is not ("deflate" or "jpeg" or "png")))
                throw Invalid("observation");
        foreach (var source in m.Sources)
            if (source == null || !sourceIds.Remove(source.Id) || !Digest(source.Sha256) ||
                string.IsNullOrWhiteSpace(source.Credits)) throw Invalid("source");
        if (sourceIds.Count != 0) throw Invalid("missing source");

        // Derive every permissible filename from its ordinal. Never extract arbitrary paths.
        var expected = new Dictionary<string, long>();
        int width = m.Levels[0].Width;
        for (int i = 0; i < m.Levels.Length; i++, width /= 2) {
            var level = m.Levels[i];
            if (level == null || width < 2 || width > (titan ? 23048 : 23040) || level.Width != width ||
                level.Height != width / 2 || (!titan && grids == null && width % 2 != 0) || !opal && level.Photo != $"photo{i}.zip" ||
                level.Terrain != (terrain && (!io || i == 0) ? $"terrain{i}.zip" : null) ||
                (width > 1024) != (i + 1 < m.Levels.Length)) throw Invalid("grid");
            long pixels = (long)width * level.Height;
            if (level.Colour != (ganymede && m.Observations.Length == 1 ? $"colour{i}.zip" : null) ||
                grids != null && (level.RgbB != null || level.MethaneA != null || level.MethaneB != null))
                throw Invalid("colour grid");
            if (level.Colour != null) expected.Add(level.Colour, pixels * 5 + ManifestLimit);
            if (opal) {
                foreach (var band in OpalBands) {
                    var path = level.For(band);
                    if (path != (m.Bands.Contains(band) ? $"{band}{i}.zip" : null)) throw Invalid("OPAL grid");
                    if (path != null) expected.Add(path, pixels * (Methane(band) ? 3 : 5) + ManifestLimit);
                }
                continue;
            }
            expected.Add(level.Photo, pixels * (io || venus ? 5 : 3) + ManifestLimit);
            if (level.Terrain != null) expected.Add(level.Terrain, (io ? 286L * 641 : pixels) * 5 + ManifestLimit);
        }
        foreach (var key in m.Observations ?? []) {
            if (ganymede) continue; // Colour already has a global level pyramid.
            var region = titan ? TitanLevel(key) : europa ? EuropaLevel(key) : venus ? RadarLevel(key) : RegionalLevel(key);
            expected.Add(region.Photo ?? region.Terrain, region.Width * region.Height * (region.Photo != null ? 3L : 5L) + ManifestLimit);
        }
        foreach (var file in m.Files) {
            if (file?.Path == null || !expected.Remove(file.Path, out long limit) ||
                file.Bytes <= 0 || file.Bytes > limit || !Digest(file.Sha256)) throw Invalid("file list");
        }
        if (expected.Count != 0) throw Invalid("missing raster");
        var credits = m.Sources.Select(s => CacheSources.RasterCredit(body, s.Id, s.Sha256, s.Bytes))
            .Where(text => text != null && !m.Credits.Contains(text, StringComparison.Ordinal)).Distinct().ToArray();
        // Keep supplementary author and licensing text, including older exports.
        return credits.Length == 0 ? m : m with {
            DisplayCredits = string.Join(" · ", credits) + " · Cache credits: " + m.Credits
        };
    }

    internal static MercuryCache Open(string folder, string body = "mercury") {
        LunarCacheStorage.RejectLink(folder);
        string file = Path.Combine(folder, ManifestFor(body));
        LunarCacheStorage.RejectLink(file);
        using var stream = File.OpenRead(file);
        if (stream.Length is <= 0 or > ManifestLimit) throw Invalid(ManifestFor(body));
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        var index = Parse(bytes, body);
        foreach (var member in index.Files) {
            string path = Path.Combine(folder, member.Path);
            LunarCacheStorage.RejectLink(path);
            if (new FileInfo(path).Length != member.Bytes) throw Invalid(member.Path);
        }
        return new(folder, index);
    }

    internal static LunarCacheImport.Result Install(ZipArchive zip, string target, IProgress<string> progress,
        Func<string, bool> confirm, string body = "mercury") {
        var index = LunarPhotoArchive.ReadEntry(zip, PrefixFor(body) + ManifestFor(body), ManifestLimit);
        var m = Parse(index, body);
        if (zip.Entries.Count != m.Files.Length + 1 ||
            m.Files.Any(f => zip.GetEntry(PrefixFor(body) + f.Path)?.Length != f.Bytes)) throw Invalid("ZIP entries");
        string parent = Path.GetDirectoryName(Path.GetFullPath(target));
        Directory.CreateDirectory(parent);
        LunarCacheStorage.RejectLink(parent);
        using var cacheLock = LunarCacheStorage.LockForChange(target);
        if (!confirm(m.Label)) return null;
        if (new DriveInfo(Path.GetPathRoot(parent)).AvailableFreeSpace < index.Length + m.Files.Sum(f => f.Bytes))
            throw new IOException("Insufficient space to stage the map cache.");
        string staging = Path.Combine(parent, "." + body + "-atlas-import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try {
            File.WriteAllBytes(Path.Combine(staging, ManifestFor(body)), index);
            byte[] buffer = new byte[1024 * 1024];
            foreach (var member in m.Files) {
                progress?.Report(member.Path);
                AtlasCachePackage.Copy(staging, zip.GetEntry(PrefixFor(body) + member.Path), member.Path, buffer, member.Sha256);
            }
            foreach (var level in m.Levels) {
                if (body is "jupiter" or "saturn" or "uranus" or "neptune") {
                    foreach (var band in m.Bands)
                        Verify(staging, level, level.For(band), Methane(band) ? 2 : 4, m.Codecs.For(band));
                    continue;
                }
                Verify(staging, level, level.Photo, body is "io" or "venus" ? 4 : 2, m.Codecs?.Photo);
                if (level.Colour != null) Verify(staging, level, level.Colour, 4, m.Codecs.For("colour"));
                if (level.Terrain != null) Verify(staging, body == "io" ? RegionalLevel("terrain") : level,
                    level.Terrain, 4, m.Codecs?.Terrain);
            }
            foreach (var id in m.Observations ?? []) {
                if (body == "ganymede") continue;
                var region = body == "titan" ? TitanLevel(id) : body == "europa" ? EuropaLevel(id) : body == "venus" ? RadarLevel(id) : RegionalLevel(id);
                Verify(staging, region, region.Photo ?? region.Terrain, region.Photo != null ? 2 : 4, m.Codecs.For(id));
            }
            return new(m.Label, AtlasCachePackage.Activate(staging, target, body + "-atlas"));
        } finally { AtlasCachePackage.Cleanup(staging); }
    }

    private static int TileWidth(Level level, int x) => Math.Min(Side, level.Width - x * Side);
    private static int TileLength(Level level, int x, int y, int stride) =>
        TileWidth(level, x) * Math.Min(Side, level.Height - y * Side) * stride;

    private static byte[] DecodeTile(ZipArchive archive, Level level, int x, int y, int stride, string codec) {
        string stem = $"{x}_{y}";
        int w = TileWidth(level, x), h = Math.Min(Side, level.Height - y * Side);
        if (codec is "jpeg" or "png") {
            string name = stem + (codec == "jpeg" ? ".jpg" : ".png");
            if (codec == "png" && archive.GetEntry(stem + ".mask.png") != null) throw Invalid(name);
            var pixels = LunarPhotoArchive.ReadEncodedTile(archive, name, w, h, codec);
            if (stride == 4) {
                // WPF decodes BGRA. Raw colour tiles use RGBA.
                for (int i = 0; i < pixels.Length; i += 4)
                    (pixels[i], pixels[i+2]) = (pixels[i+2], pixels[i]);
                return pixels;
            }
            var gray = new byte[w * h * 2];
            for (int i = 0; i < w * h; i++) {
                gray[2 * i] = pixels[4 * i];
                gray[2 * i + 1] = pixels[4 * i + 3];
            }
            return gray;
        }
        int length = TileLength(level, x, y, stride);
        if (codec is "height-delta" or "height-delta-native") {
            var raw = LunarPhotoArchive.ReadEntry(archive, stem + ".dem", length + 1);
            var heights = AtlasHeightTile.Decode(raw, w, h, true,
                codec == "height-delta-native" ? DemStep : null);
            return System.Runtime.InteropServices.MemoryMarshal.AsBytes(heights.AsSpan()).ToArray();
        }
        var bytes = LunarPhotoArchive.ReadEntry(archive, stem + ".bin", length);
        if (bytes.Length != length) throw Invalid(stem);
        return bytes;
    }

    private static void Verify(string folder, Level level, string file, int stride, string codec) {
        using var archive = ZipFile.OpenRead(Path.Combine(folder, file));
        int cols = (level.Width + Side - 1) / Side, rows = (level.Height + Side - 1) / Side;
        int expected = cols * rows;
        for (int y = 0; y < rows; y++)
            for (int x = 0; x < cols; x++) {
                if (codec == "jpeg" && archive.GetEntry($"{x}_{y}.mask.png") != null) expected++;
                var bytes = DecodeTile(archive, level, x, y, stride, codec);
                if (file == level.Terrain) {
                    for (int i = 0; i < bytes.Length; i += 4)
                        if (float.IsInfinity(BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(i))))
                            throw Invalid("infinite elevation");
                } else {
                    for (int i = stride-1; i < bytes.Length; i += stride)
                        if (bytes[i] is not (0 or 255)) throw Invalid("photo mask");
                }
            }
        if (archive.Entries.Count != expected) throw Invalid(file);
    }

    private byte[] Tile(Level level, string file, int x, int y, int stride) {
        var key = (file, x, y);
        if (tiles.TryGetValue(key, out var tile)) return tile;
        if (!archives.TryGetValue(file, out var archive)) {
            string path = Path.Combine(folder, file);
            LunarCacheStorage.RejectLink(path);
            archives.Add(file, archive = ZipFile.OpenRead(path));
        }
        tile = DecodeTile(archive, level, x, y, stride,
            Ganymede && file == level.Colour ? manifest.Codecs.For("colour") :
            Opal ? manifest.Codecs.For(file == level.Photo ? "photo" : file == level.RgbB ? "rgbB" :
                file == level.RgbC ? "rgbC" : file == level.MethaneC ? "methaneC" :
                file == level.MethaneA ? "methaneA" : "methaneB") :
            (Europa || Titan) && !file.StartsWith("photo", StringComparison.Ordinal) ? manifest.Codecs.For(Path.GetFileNameWithoutExtension(file)) :
            file == level.Terrain ? manifest.Codecs?.Terrain : (file.StartsWith("ssi", StringComparison.Ordinal) || file.StartsWith("sar", StringComparison.Ordinal))
                ? manifest.Codecs.For(Path.GetFileNameWithoutExtension(file)) : manifest.Codecs?.Photo);
        if (tiles.Count >= 32) tiles.Remove(admissionOrder.Dequeue());
        admissionOrder.Enqueue(key);
        tiles.Add(key, tile);
        return tile;
    }

    internal Sample Read(double latitude, double longitude, double degreesPerPixel = 0, bool includeTerrain = true) {
        return new Sampler(this, degreesPerPixel, includeTerrain).Read(latitude, longitude);
    }

    // As in MarsRasterReader, resolve the grid once and keep the last tile
    // local to one render worker. Only cache misses require the archive lock.
    internal sealed class Sampler {
        private readonly MercuryCache owner;
        private readonly Level level;
        private readonly bool terrain;
        private int lastCol = -1, lastRow = -1, stride;
        private byte[] photo, heights, baseline;

        private readonly Region[] regions;
        private readonly string band;
        internal bool Rgb { get; }
        private sealed class Region {
            private readonly Level grid;
            private readonly int pitch;
            private int col = -1, row = -1;
            private byte[] tile;
            private readonly int west, north;
            private readonly GalileoGrid europaGrid;
            private readonly TitanGrid titanGrid;
            internal Region(string id) {
                if (TitanGrid.All.TryGetValue(id, out titanGrid)) {
                    grid = TitanLevel(id);
                    return;
                }
                if (GalileoGrid.Europa.TryGetValue(id, out europaGrid)) {
                    grid = EuropaLevel(id);
                    return;
                }
                if (id.StartsWith("sar",StringComparison.Ordinal)) {
                    var window = Window(id);
                    west = window.X;
                    north = window.Y;
                    grid = RadarLevel(id);
                    return;
                }
                grid = RegionalLevel(id);
                pitch = id switch { "terrain" => 900, "ssi9426" => 319, _ => 185 };
            }
            internal void Apply(MercuryCache owner, double lat, double lon, ref Sample value) {
                var (x, y) = titanGrid != null ? titanGrid.Cell(lon,lat) : europaGrid != null ? europaGrid.Cell(lon,lat) : owner.Venus ? VenusGrid.Radar(lon,lat) : IoGrid.Cell(lon, lat, pitch);
                if (owner.Venus) {
                    x = (x - west + VenusGrid.Width) % VenusGrid.Width;
                    y -= north;
                }
                if ((uint)x >= grid.Width || (uint)y >= grid.Height) return;
                bool dem = grid.Terrain != null;
                if (col != x / Side || row != y / Side) {
                    col = x / Side;
                    row = y / Side;
                    lock (owner.tiles) tile = owner.Tile(grid, grid.Terrain ?? grid.Photo, col, row, dem ? 4 : 2);
                }
                int index = y % Side * TileWidth(grid, col) + x % Side;
                if (dem) value = value with { Height = BinaryPrimitives.ReadSingleLittleEndian(tile.AsSpan(index*4)) };
                else if (tile[index*2+1] != 0) {
                    byte v = tile[index*2];
                    value = new(v, true, value.Height, v, v);
                }
            }
        }

        internal Sampler(MercuryCache owner, double pitch, bool includeTerrain, string day = null, string band = null) {
            this.owner = owner;
            if (owner.Bundled) {
                level = owner.manifest.Levels[0];
                photo = owner.VisualMap();
                Rgb = true;
                return;
            }
            this.band = owner.Opal || owner.Ganymede ? band ?? owner.Bands[0] : "photo";
            if ((owner.Opal || owner.Ganymede) && !owner.ViewerBands.Contains(this.band)) throw Invalid("unavailable band");
            if (owner.IceGiant && this.band == "visual") photo = owner.VisualMap();
            if (owner.Venus && band != null && band != "photo") {
                if (!owner.manifest.Observations.Contains(band)) throw Invalid("unavailable radar");
                regions = [new Region(band)];
            }
            if ((owner.Europa || owner.Titan) && band != null && band != "photo") {
                if (!owner.Bands.Contains(band)) throw Invalid("unavailable regional map");
                var local = new List<Region>();
                if (owner.Includes(band)) local.Add(new Region(band));
                if (includeTerrain && owner.ReliefAvailable(band)) local.Add(new Region(band+"dem"));
                regions = local.ToArray();
            }
            Rgb = this.band == "colour" || owner.Io || owner.Venus || (owner.Opal && !Methane(this.band));
            level = owner.manifest.Levels[0];
            foreach (var next in owner.manifest.Levels) {
                if (360d / next.Width > pitch) break;
                level = next;
            }
            terrain = !owner.Io && includeTerrain && level.Terrain != null;
            if (owner.Io) {
                var local = new List<Region>();
                if (includeTerrain && owner.HasTerrain) local.Add(new Region("terrain"));
                foreach (var id in owner.manifest.Observations)
                    if (IoGrid.Day(id) == day) local.Add(new Region(id));
                regions = local.ToArray();
            }
        }

        internal Sample Read(double latitude, double longitude) {
            if (owner.Bundled || band == "visual") {
                int pixel = VisualPixel(latitude, longitude, owner.Bundled ? level.Width : 2048);
                return new(photo[pixel], true, float.NaN, photo[pixel+1], photo[pixel+2]);
            }
            if (owner.Jupiter && !JupiterGrid.Covered(latitude)) return default;
            var (x, y) = owner.Venus ? VenusGrid.Global(longitude,latitude,level.Width)
                : MercuryGrid.Cell(longitude, latitude, level.Width, level.Height);
            int col = x / Side, row = y / Side;
            if (lastCol != col || lastRow != row) {
                lock (owner.tiles) {
                    ObjectDisposedException.ThrowIf(owner.disposed, owner);
                    photo = owner.Tile(level, level.For(band), col, row, Rgb ? 4 : 2);
                    if (owner.Ganymede && Rgb) baseline = owner.Tile(level, level.Photo, col, row, 2);
                    if (terrain) heights = owner.Tile(level, level.Terrain, col, row, 4);
                }
                lastCol = col;
                lastRow = row;
                stride = TileWidth(level, col);
            }
            int offset = y % Side * stride + x % Side;
            if (Rgb) {
                int i = offset*4;
                if (baseline != null) {
                    // Same exact mono mask and intensity at every zoom, including rejected tie cells.
                    int gray = baseline[offset*2];
                    bool valid = baseline[offset*2+1] != 0;
                    byte Channel(int n) => (byte)(photo[i+3] == 0 ? gray : Math.Clamp(gray + photo[i+n] - 128, 0, 255));
                    return new(Channel(0), valid, float.NaN, Channel(1), Channel(2));
                }
                var value = new Sample(photo[i], photo[i+3] != 0,
                    terrain ? BinaryPrimitives.ReadSingleLittleEndian(heights.AsSpan(offset * 4)) : float.NaN,
                    photo[i+1], photo[i+2]);
                if (owner.Venus && regions != null) regions[0].Apply(owner,latitude,longitude,ref value);
                if (owner.Io && latitude > 55 && latitude < 74)
                    foreach (var region in regions) region.Apply(owner, latitude, longitude, ref value);
                return value;
            }
            float height = !terrain ? float.NaN :
                BinaryPrimitives.ReadSingleLittleEndian(heights.AsSpan(offset * 4));
            var mono = owner.Titan && regions != null ? default : new Sample(photo[offset * 2], photo[offset * 2 + 1] != 0, height);
            if (regions != null)
                foreach (var region in regions) region.Apply(owner, latitude, longitude, ref mono);
            return mono;
        }
    }

    public void Dispose() {
        lock (tiles) {
            disposed = true;
            foreach (var archive in archives.Values) archive.Dispose();
            archives.Clear();
            visualMap = null;
            tiles.Clear();
            admissionOrder.Clear();
        }
    }
}
