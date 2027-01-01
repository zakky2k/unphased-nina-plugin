// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Threading;
using System.Windows;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;
using Precision = Zakfo.Unphased.Features.atlas.MarsRenderer.ShadowPrecision;

namespace Zakfo.Unphased.Tests.Features.atlas;

[TestFixture, NonParallelizable]
public sealed class MarsPrecisionTests {
    private const int Columns = 128, Ridge = 48;
    private const float Solar = .003f;
    private static readonly LunarGlobeView Camera = new(18, 73.00601234);
    private static readonly MarsRenderer.Options Options = new(32, .6, 1, new(1, 1, 1), false, false,
        true, [], Camera: Camera);

    private static void WithRidge(string layer, Action<MarsRenderer> check, int regionalRows = 0) {
        var root = Directory.CreateTempSubdirectory("mars-shadow-");
        try {
            var heights = new float[Columns, Columns];
            for (int row = 0; row < Columns; ++row) heights[row, Ridge] = 400;
            string target = Path.Combine(root.FullName, "mars-atlas");
            var (zip, _) = MarsCacheTests.Package(root.FullName, layer, heights: heights);
            AtlasCachePackage.Install(zip, Path.Combine(root.FullName, "lunar-atlas"), target);
            if (regionalRows > 0) {
                // Add a level regional grid. Its unshadowed mask is distinct from the MOLA ridge.
                string path = Path.Combine(target, MarsCache.ManifestName);
                var index = JsonNode.Parse(File.ReadAllText(path));
                var folder = root.CreateSubdirectory("regional");
                var (region, _) = MarsCacheTests.Package(folder.FullName, "mars-hrsc-areoid",
                    heights: new float[regionalRows, Columns]);
                using var package = ZipFile.OpenRead(region);
                using var manifest = package.GetEntry("mars-atlas/" + MarsCache.ManifestName).Open();
                var other = JsonNode.Parse(manifest);
                var tile = other["layers"][0]["file"].GetValue<string>();
                package.GetEntry("mars-atlas/" + tile).ExtractToFile(Path.Combine(target, tile));
                index["files"].AsArray().Add(other["files"][0].DeepClone());
                index["layers"].AsArray().Add(other["layers"][0].DeepClone());
                File.WriteAllText(path, index.ToJsonString());
            }
            using var renderer = new MarsRenderer(target);
            check(renderer);
        } finally { root.Delete(true); }
    }

    private static MarsRenderer.Frame Render(MarsRenderer renderer, MarsRenderer.Options options,
            int offset = 0, CancellationToken token = default) {
        // A ray due east meets the crest meridian at this great-circle angle.
        // The spherical triangle gives the apparent altitude without a ray march.
        double longitude = 72 + 4d * (Ridge + .5) / Columns;
        double angle = Math.Atan(Math.Cos(Camera.Latitude * Math.PI / 180) *
            Math.Tan((longitude - Camera.Longitude) * Math.PI / 180));
        double radius = MarsRenderer.Radius + .4;
        double altitude = Math.Atan2(radius * Math.Cos(angle) - MarsRenderer.Radius,
            radius * Math.Sin(angle)) + offset * Solar;
        var normal = LunarProjection.Direction(Camera.Latitude, Camera.Longitude);
        var east = LunarProjection.Direction(0, Camera.Longitude + 90);
        var geometry = LunarAtlasGeometry.CalculateMars(DateTimeOffset.UnixEpoch, new Site(50, 14), out _, true)
            with { Sun = normal * (float)Math.Sin(altitude) + east * (float)Math.Cos(altitude) };
        var projection = new LunarProjection(geometry, false, Camera, MarsRenderer.Radius);
        return renderer.Render(projection, new Rect(-.001, -.001, .002, .002),
            1, 1, Solar, options, token, observe: true);
    }

    private static int Red(MarsRenderer.Frame frame) {
        byte[] pixel = new byte[4];
        frame.Image.CopyPixels(pixel, 4, 0);
        return pixel[2];
    }

    [TestCase("mars-mola")]
    [TestCase("mars-hrsc-areoid")]
    public void CpuRidgeObscuresTheSolarDiscAndDarkensTheFrame(string layer) {
        WithRidge(layer, renderer => {
            bool global = layer == "mars-mola";
            foreach (var precision in new[] { Precision.Cell, Precision.Fine }) {
                var options = Options with { Precision = precision };
                int previous = -1;
                foreach (int offset in new[] { -2, 0, 2 }) {
                    var frame = Render(renderer, options, offset);
                    Assert.That(frame.TerrainUsed, Is.EqualTo(global ? 1 : 2));
                    Assert.That(frame.Precision, Is.EqualTo(precision));
                    Assert.That(frame.ShadowPath.Backend, Is.EqualTo("CPU"));
                    Assert.That(frame.UsedGpu || frame.GlobalGpu || frame.RegionalGpu, Is.False);
                    var mask = global ? frame.GlobalOcclusion : frame.RegionalOcclusion;
                    Assert.That(mask[0], Is.EqualTo(offset == 0 ? 127.5 : offset < 0 ? 255 : 0).Within(.5));
                    Assert.That(Red(frame), Is.GreaterThan(previous));
                    previous = Red(frame);
                }
                Assert.That(Red(Render(renderer, options)), Is.LessThan(Red(Render(renderer, Options))));
            }
        });
    }

    [Test]
    public void PreviewAndDisabledStagesPreserveStandardRendering() {
        WithRidge("mars-mola", renderer => {
            Assert.That(Options.Precision, Is.EqualTo(Precision.Standard));
            foreach (var options in new[] { Options with { Moving = true }, Options with { Relief = false },
                    Options with { CastShadows = false }, Options with { Hidden = ["mars-mola"] } }) {
                var frame = Render(renderer, options with { Precision = Precision.Fine });
                Assert.That(frame.GlobalOcclusion, Is.Null);
                Assert.That(frame.Precision, Is.EqualTo(Precision.Standard));
                Assert.That(Red(frame), Is.EqualTo(Red(Render(renderer, options))));
            }
            var cell = Options with { Precision = Precision.Cell };
            Assert.Throws<ArgumentException>(() => Render(renderer, cell with { Camera = null }));
            Assert.Throws<ArgumentException>(() => Render(renderer, cell with { Camera = new(18, 75) }));
            Assert.Throws<OperationCanceledException>(() => Render(renderer, cell, token: new(true)));
            Assert.That(Render(renderer, cell).GlobalOcclusion[0], Is.InRange(127, 128));
        });
    }

    [Test]
    public void UnavailableAdapterRecoversWithTheRequestedCpuTraversal() {
        const string key = "UNPHASED_TERRAIN_ADAPTER";
        string previous = Environment.GetEnvironmentVariable(key);
        try {
            Environment.SetEnvironmentVariable(key, "unsupported");
            WithRidge("mars-mola", renderer => {
                var options = Options with { Precision = Precision.Fine, Gpu = true };
                var first = Render(renderer, options);
                var retry = Render(renderer, options);
                Assert.That(first.ShadowPath.Backend, Is.EqualTo("CPU"));
                Assert.That(first.UsedGpu || retry.UsedGpu, Is.False);
                Assert.That(first.Adapter, Is.Null);
                Assert.That(first.ShadowPath.Reason, Is.Not.Null);
                Assert.That(retry.ShadowPath.Reason, Is.EqualTo("adapter-unavailable"));
                Assert.That(first.GlobalOcclusion[0], Is.InRange(127, 128));
                Assert.That(retry.GlobalOcclusion, Is.EqualTo(first.GlobalOcclusion));
                Assert.That(Red(first), Is.EqualTo(Red(Render(renderer, options with { Gpu = false }))));
            });
        } finally { Environment.SetEnvironmentVariable(key, previous); }
    }

    [Test, Explicit("Requires a working Windows Vulkan terrain adapter.")]
    public void VulkanRidgeMatchesCpuOnTheRenderedFrame() {
        WithRidge("mars-mola", renderer => {
            foreach (var precision in new[] { Precision.Cell, Precision.Fine }) {
                var options = Options with { Precision = precision, Zoom = 1 };
                var cpu = Render(renderer, options);
                var gpu = Render(renderer, options with { Gpu = true });
                TestContext.Progress.WriteLine($"{precision} {gpu.Adapter} CPU={cpu.GlobalOcclusion[0]} " +
                    $"GPU={gpu.GlobalOcclusion?[0]} red={Red(cpu)}/{Red(gpu)} {gpu.ShadowPath.Reason}");
                Assert.That(gpu.ShadowPath.Backend, Is.EqualTo("GPU"));
                Assert.That(gpu.GlobalGpu && gpu.UsedGpu, Is.True);
                Assert.That(gpu.RegionalGpu, Is.False);
                Assert.That(gpu.Adapter, Does.StartWith("Vulkan "));
                Assert.That(gpu.GlobalOcclusion[0], Is.EqualTo(cpu.GlobalOcclusion[0]).Within(1));
                Assert.That(Red(gpu), Is.EqualTo(Red(cpu)).Within(1));
                // Zoom into the blend on the same renderer. Both layers must run on Vulkan.
                var blend = options with { Zoom = 4 };
                var paired = Render(renderer, blend with { Gpu = true });
                var reference = Render(renderer, blend);
                Assert.That(paired.TerrainUsed, Is.EqualTo(3));
                Assert.That(paired.GlobalGpu && paired.RegionalGpu && paired.UsedGpu, Is.True);
                Assert.That(paired.ShadowPath.Backend, Is.EqualTo("GPU"));
                Assert.That(paired.GlobalOcclusion[0], Is.EqualTo(reference.GlobalOcclusion[0]).Within(1));
                Assert.That(paired.RegionalOcclusion[0], Is.Zero);
                Assert.That(Red(paired), Is.EqualTo(Red(reference)).Within(1).And.GreaterThan(Red(gpu)));
                TestContext.Progress.WriteLine($"{precision} MOLA + HRSC {paired.Adapter} " +
                    $"mask={paired.GlobalOcclusion[0]}/{paired.RegionalOcclusion[0]} red={Red(reference)}/{Red(paired)}");
            }
        }, regionalRows: Columns);

        // A single row is CPU-readable but unsupported by Vulkan. Refuse mixed credit
        // even when a previous frame has a valid global mask on the same device.
        WithRidge("mars-mola", renderer => {
            var options = Options with { Precision = Precision.Fine, Gpu = true };
            Assert.That(Render(renderer, options with { Zoom = 1 }).GlobalGpu, Is.True);
            var fallback = Render(renderer, options);
            var reference = Render(renderer, options with { Gpu = false });
            Assert.That(fallback.UsedGpu || fallback.GlobalGpu || fallback.RegionalGpu, Is.False);
            Assert.That(fallback.ShadowPath.Backend, Is.EqualTo("CPU"));
            Assert.That(fallback.ShadowPath.Reason, Is.EqualTo("gpu-render-failed"));
            Assert.That(fallback.Adapter, Is.Null);
            Assert.That(fallback.GlobalOcclusion, Is.EqualTo(reference.GlobalOcclusion));
            Assert.That(fallback.RegionalOcclusion, Is.EqualTo(reference.RegionalOcclusion));
            Assert.That(Red(fallback), Is.EqualTo(Red(reference)));
        }, regionalRows: 1);
    }
}
