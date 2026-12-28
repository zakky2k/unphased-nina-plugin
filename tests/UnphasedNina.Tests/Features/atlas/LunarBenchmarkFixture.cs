// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Text.Json;
using NUnit.Framework;
using Zakfo.Unphased.Features.atlas;

namespace UnphasedNina.Tests.Features.atlas;

public abstract class LunarBenchmarkFixture {
    private string previousCache;

    [SetUp]
    public void ReadBenchmarkCache() {
        string cache = Environment.GetEnvironmentVariable("UNPHASED_LUNAR_PERF_CACHE");
        if (string.IsNullOrEmpty(cache)) return;
        previousCache = LunarAtlasAssets.FolderPath;
        LunarAtlasAssets.FolderPath = cache;
    }

    [TearDown]
    public void RestoreBenchmarkCache() {
        if (previousCache == null) return;
        LunarAtlasAssets.FolderPath = previousCache;
        previousCache = null;
    }

    protected static void Record(string name, params double[] milliseconds) {
        var path = Environment.GetEnvironmentVariable("UNPHASED_LUNAR_PERF_METRICS");
        if (string.IsNullOrEmpty(path)) return;
        string row = JsonSerializer.Serialize(new { Name = name, Unit = "ms", Samples = milliseconds });
        File.AppendAllText(path, row + Environment.NewLine);
    }

    protected static void RequireHardware() {
        // Standalone runs can include machines that use the CPU fallback in Atlas.
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("UNPHASED_LUNAR_PERF_METRICS"))) return;
        try {
#if VULKAN_TERRAIN
            using var session = new Zakfo.Unphased.Core.VulkanTerrain.PhotoSession();
            TestContext.Progress.WriteLine($"Atlas adapter {session.Adapter}.");
#else
            string adapter = LunarD3D11.CreateDevice(out nint device, out nint context, out nint budget, out _);
            LunarD3D11.Release(context);
            LunarD3D11.Release(device);
            LunarD3D11.Release(budget);
            TestContext.Progress.WriteLine($"Atlas Direct3D adapter {adapter}.");
#endif
        } catch (NotSupportedException ex) {
            Assert.Ignore(ex.Message);
        }
    }
}
