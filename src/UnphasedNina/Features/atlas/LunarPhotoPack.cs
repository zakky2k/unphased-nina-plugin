// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Net.Http;
using System.Security.Cryptography;

namespace Zakfo.Unphased.Features.atlas {
    internal static class LunarPhotoPack {
        private const string Url = "https://svs.gsfc.nasa.gov/vis/a000000/a004700/a004720/lroc_color_poles_4k.tif";
        private const string Sha256 = "918649A7F8ED2F1329B2CD95BB0D25483BEFDCB60AE1A66DB681A637CC21344F";
        internal const int Bytes = 13_095_388;
        private static readonly HttpClient Client = new();
        private static readonly object Gate = new();
        private static readonly string PackPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NINA", "Unphased", "LunarAtlas", "lroc_color_poles_4k.tif");
        private static LunarAtlasRenderer.PhotoTexture cached;

        internal static bool IsInstalled => File.Exists(PackPath);

        internal static LunarAtlasRenderer.PhotoTexture Load() {
            lock (Gate) {
                if (!IsInstalled) return null;
                if (cached != null) return cached;
                using var stream = File.OpenRead(PackPath);
                return cached = VerifyAndDecode(stream);
            }
        }

        internal static LunarAtlasRenderer.PhotoTexture VerifyAndDecode(Stream stream) {
            if (stream.Length != Bytes || Convert.ToHexString(SHA256.HashData(stream)) != Sha256)
                throw new InvalidDataException("The file does not match NASA's verified 4K map.");
            stream.Position = 0;
            return LunarAtlasRenderer.LoadColor(stream, 4096);
        }

        internal static async Task Download(CancellationToken token) {
            Directory.CreateDirectory(Path.GetDirectoryName(PackPath));
            var temp = $"{PackPath}.{Guid.NewGuid():N}.tmp";
            try {
                using var response = await Client.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength is long length && length != Bytes)
                    throw new InvalidDataException("NASA returned an unexpected 4K map size.");
                using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                LunarAtlasRenderer.PhotoTexture texture;
                using (var output = File.Create(temp)) {
                    var buffer = new byte[64 * 1024];
                    int read;
                    while ((read = await input.ReadAsync(buffer, token).ConfigureAwait(false)) != 0) {
                        if (output.Length + read > Bytes) throw new InvalidDataException("The 4K download exceeded its expected size.");
                        await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                    }
                    output.Position = 0;
                    texture = VerifyAndDecode(output);
                }
                lock (Gate) {
                    token.ThrowIfCancellationRequested();
                    File.Move(temp, PackPath, overwrite: true);
                    cached = texture;
                }
            } finally {
                File.Delete(temp);
            }
        }

        internal static void Remove() {
            lock (Gate) {
                File.Delete(PackPath);
                cached = null;
            }
        }
    }
}
