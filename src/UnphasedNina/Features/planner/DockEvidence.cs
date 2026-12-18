// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Text.RegularExpressions;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using Zakfo.Unphased.Features.atlas;

namespace Zakfo.Unphased.Features.planner;

// Additional consent is required even if the basic stopwatch trace is enabled.
internal sealed class DockEvidence {
    internal record Identity(string Id, string Digest, string Photo, string Elevation,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Provenance CacheProvenance = null);
    internal record Provenance(int Version, string InventoryId, string SourceManifestSha256,
        string InstalledManifestSha256, string Photo, string Elevation, bool PayloadVerified);
    private record Selection(string Folder, bool Mars, Task<Identity> Initial);
    private readonly Dictionary<(int Generation, bool Mars), Selection> caches = new();
    private readonly List<object> frames = new();
    private readonly string directory;
    private readonly string session;
    private readonly bool remote = SystemParameters.IsRemoteSession;
    internal bool Images { get; }
    private bool incomplete;

    internal DockEvidence(string directory, string session, bool images) {
        this.directory = directory;
        this.session = session;
        Images = images;
    }

    internal static Identity Read(string folder, bool mars) {
        try {
            LunarCacheStorage.RejectLink(folder);
            var file = Path.Combine(folder, mars ? MarsCache.ManifestName : LunarImageCache.SetManifestName);
            LunarCacheStorage.RejectLink(file);
            using var stream = File.OpenRead(file);
            if (stream.Length is <= 0 or > 32 << 20) return null;
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            using var doc = JsonDocument.Parse(bytes);
            var root = doc.RootElement;
            var ids = root.EnumerateObject().Where(p => p.NameEquals("id")).Take(2).ToArray();
            string id = null;
            if (ids.Length == 0) {
                // A deployed Moon set may omit the inventory ID. Never derive it from a label or folder.
                if (mars || !root.TryGetProperty("version", out var version) || version.GetInt32() != 1 ||
                    !root.TryGetProperty("files", out var files) || files.GetArrayLength() == 0) return null;
            } else {
                if (ids.Length != 1 || ids[0].Value.GetString() is not string value ||
                    !(Guid.TryParseExact(value, "N", out _) ||
                      !mars && Regex.IsMatch(value, @"\A(?:recipe|nina|copernicus)-[0-9]{8}-[0-9]{6}-[a-f0-9]{8}\z"))) return null;
                id = value;
            }
            string Layer(bool elevation) => mars ? null : LunarAtlasAssets.Selected(elevation, folder)?.Cache ?? "bundled";
            var identity = new Identity(id, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
                Layer(false), Layer(true));
            if (mars || !root.TryGetProperty("sourceManifestSha256", out var source)) return identity;
            if (id == null || !id.Contains('-') || source.GetString() is not string sha ||
                !Regex.IsMatch(sha, @"\A[a-f0-9]{64}\z") ||
                root.EnumerateObject().GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
                return null;
            return identity with { CacheProvenance = new(1, id, sha, identity.Digest, identity.Photo, identity.Elevation, false) };
        } catch (Exception) { return null; }
    }

    // Hash only after the measured session. A matching ID alone cannot establish payload integrity.
    internal static bool VerifyPayload(string folder, Identity expected) {
        try {
            if (expected?.CacheProvenance == null || Read(folder, false) != expected) return false;
            using var stream = File.OpenRead(Path.Combine(folder, LunarImageCache.SetManifestName));
            if (stream.Length is <= 0 or > 32 << 20) return false;
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            if (Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() != expected.Digest) return false;
            using var doc = JsonDocument.Parse(bytes);
            if (doc.RootElement.GetProperty("version").GetInt32() != 1) return false;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var member in doc.RootElement.GetProperty("files").EnumerateArray()) {
                var name = member.GetProperty("path").GetString();
                if (member.EnumerateObject().Count() != 3 || !LunarCacheImport.IsCacheFile(name) || !names.Add(name))
                    return false;
                string path = Path.Combine(folder, name);
                LunarCacheStorage.RejectLink(Path.GetDirectoryName(path));
                LunarCacheStorage.RejectLink(path);
                using var file = File.OpenRead(path);
                if (file.Length != member.GetProperty("bytes").GetInt64() ||
                    !String.Equals(Convert.ToHexString(SHA256.HashData(file)), member.GetProperty("sha256").GetString(),
                        StringComparison.OrdinalIgnoreCase)) return false;
            }
            return names.Count > 0 && (expected.Photo == "bundled" || names.Contains(expected.Photo))
                && (expected.Elevation == "bundled" || names.Contains(expected.Elevation)) && Read(folder, false) == expected;
        } catch (Exception) { return false; }
    }

    internal void Select(int generation, string moon, string mars) {
        foreach (bool red in new[] { false, true }) {
            string folder = red ? mars : moon;
            caches[(generation, red)] = new(folder, red, Task.Run(() => Read(folder, red)));
        }
    }

    internal void SelectMars(int generation, string folder) {
        caches[(generation, true)] = new(folder, true, Task.Run(() => Read(folder, true)));
    }

    internal void Record(int action, int frame, int generation, bool mars, string folder, object context) {
        if (frames.Count >= 8192) { incomplete = true; return; }
        bool ready = caches.TryGetValue((generation, mars), out var cache) &&
            cache.Folder == folder && cache.Initial.IsCompletedSuccessfully;
        frames.Add(new { action, frame, ready, context });
    }

    internal void Lost() => incomplete = true;

    private readonly List<Task<object>> captures = new();
    private int imageBytes;
    internal void SaveImage(int frame, byte[] png) {
        var path = Path.Combine(directory, $"{session}-{frame}.png");
        if (captures.Count >= 16 || imageBytes + png.Length > 48 << 20) return;
        imageBytes += png.Length;
        captures.Add(Task.Run<object>(() => {
            try {
                using (var stream = new FileStream(path + ".partial", FileMode.CreateNew)) stream.Write(png);
                File.Move(path + ".partial", path);
                return new { frame, digest = Convert.ToHexString(SHA256.HashData(png)).ToLowerInvariant() };
            } catch (Exception) { return null; }
        }));
    }

    // Called by the writer only after the UI producer is detached.
    internal async Task Finish(JsonSerializerOptions options) {
        var captured = (await Task.WhenAll(captures).ConfigureAwait(false)).Where(item => item != null).ToArray();
        var inventory = new List<object>();
        foreach (var (key, selection) in caches) {
            var initial = await selection.Initial.ConfigureAwait(false);
            var final = Read(selection.Folder, selection.Mars);
            var state = initial == null ? "missing" : initial == final ? "stable" : "changed";
            if (state == "stable" && initial.CacheProvenance is { } proof && VerifyPayload(selection.Folder, initial))
                initial = initial with { CacheProvenance = proof with { PayloadVerified = true } };
            inventory.Add(new { generation = key.Generation, body = key.Mars ? "Mars" : "Lunar",
                initial, state });
        }
        var plugin = typeof(DockEvidence).Assembly;
        using var binary = File.OpenRead(plugin.Location);
        var host = Assembly.GetEntryAssembly();
        var hostName = host?.GetName().Name;
        var version = host?.GetName().Version?.ToString();
        var info = host?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        // Optional coarse operator declarations only. Never enumerate or serialize device identifiers.
        string Class(string variable, params string[] allowed) {
            var value = Environment.GetEnvironmentVariable(variable);
            return allowed.Contains(value) ? value : "unknown";
        }
        var build = new {
            host = string.Equals(hostName, "NINA", StringComparison.OrdinalIgnoreCase) ? "nina" : "offscreen", version,
            channel = info?.Contains("nightly", StringComparison.OrdinalIgnoreCase) == true ? "nightly" : "unknown",
            plugin = plugin.GetName().Version.ToString(),
            sha256 = Convert.ToHexString(await SHA256.HashDataAsync(binary)).ToLowerInvariant(),
            sessionType = remote ? "remote" : "local", adapter = Class("UNPHASED_DOCK_ADAPTER", "integrated", "discrete", "virtual", "software"),
            driver = Class("UNPHASED_DOCK_DRIVER", "vendor", "basic", "remote")
        };
        var path = Path.Combine(directory, session + ".context.json");
        using (var output = new FileStream(path + ".partial", FileMode.CreateNew))
            await JsonSerializer.SerializeAsync(output, new { version = 1, session, build, inventory, frames, captured,
                images = Images, incomplete }, options).ConfigureAwait(false);
        File.Move(path + ".partial", path);
    }
}
