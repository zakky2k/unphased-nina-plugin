// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using Zakfo.Unphased.Core;
#if !VULKAN_TERRAIN
using static Zakfo.Unphased.Features.atlas.LunarD3D11;
#endif

namespace Zakfo.Unphased.Features.atlas;

#if VULKAN_TERRAIN
internal static class LunarGpuShadowDevice {
    internal static (string, Action<int, float[], int, int>, Func<TerrainShadowRequest, uint[]>, IDisposable)
        OpenPlanet(ulong bytes) {
        var terrain = VulkanTerrain.OpenPlanet(bytes);
        return (terrain.Adapter, (slot, data, w, h) => terrain.UploadOverview(data, w, h, slot),
            scene => terrain.Render(scene), terrain);
    }
}
#else
// Its owner serializes dispatches on the immediate context.
internal unsafe sealed class LunarGpuShadowDevice : IDisposable {
    private nint device, context, memoryAdapter, shader, refineShader, slopeShader;
    private readonly nint[] terrains = new nint[3], views = new nint[4];
    private readonly bool planetTerrain;
    internal string Adapter { get; }

    // The standalone helper loads the same device and embedded shader as the Moon.
    // Only the descriptor and height units change for other spherical bodies.
    internal static (string, Action<int, float[], int, int>, Func<TerrainShadowRequest, uint[]>, IDisposable)
        OpenPlanet(ulong bytes) {
        using var source = new StreamReader(typeof(LunarGpuShadowDevice).Assembly.GetManifestResourceStream("LunarAtlas.GpuShadow.hlsl"));
        var gpu = new LunarGpuShadowDevice(source.ReadToEnd(), bytes, floatOverview: true, maskOnly: true);
        return (gpu.Adapter, (slot, data, w, h) => gpu.UploadOverview(data, w, h, slot),
            scene => gpu.Render(scene), gpu);
    }

    internal LunarGpuShadowDevice(string code, ulong terrainBytes, bool floatOverview = false, bool maskOnly = false,
        ulong? availableLimit = null) {
        planetTerrain = maskOnly;
        try {
            Adapter = CreateDevice(out device, out context, out memoryAdapter, out ulong dedicatedBytes);
            bool queried = TryQueryMemory(memoryAdapter, out var memory);
            ulong budget = Math.Min(dedicatedBytes, memory.Budget);
            ulong available = queried && memory.CurrentUsage < budget ? budget - memory.CurrentUsage : 0;
            if (Math.Min(available, availableLimit ?? ulong.MaxValue) < terrainBytes + (128UL << 20))
                throw new OutOfMemoryException("Insufficient local GPU memory for the selected elevation maps.");
            if (maskOnly) code = "#define PLANET_TERRAIN\n" + code;
            if (floatOverview) code = "#define FLOAT_OVERVIEW\n" + code;
            // The compact Viewer grid dispatches quickly at the default optimization level.
            // Higher optimization substantially delays the first GPU frame when opening a cache.
            shader = Compile(device, code, "main", optimizeForThroughput: !floatOverview);
            refineShader = Compile(device, code, "refine", optimizeForThroughput: !floatOverview);
            if (!maskOnly) slopeShader = Compile(device, code, "slopes", optimizeForThroughput: !floatOverview);
        } catch {
            Dispose();
            throw;
        }
    }

    internal void Upload(int index, byte[] heights, int width, int height) {
        if (width % 2 != 0 || heights.LongLength != (long)width * height * 2)
            throw new ArgumentException("Expected pairs of native 16-bit heights.");
        fixed (byte* bytes = heights)
            terrains[index] = Texture(device, width / 2, height, R32Uint, ShaderResource, usage: 1,
                data: bytes, pitch: width * 2);
        views[index] = View(device, terrains[index]);
    }

    internal void UploadOverview(ReadOnlySpan<float> heights, int width, int height, int index = 0) {
        if (heights.Length != width * height) throw new ArgumentException("Expected one float height per sample.");
        fixed (float* samples = heights)
            terrains[index] = Texture(device, width, height, R32Uint, ShaderResource, usage: 1,
                data: samples, pitch: width * sizeof(float));
        views[index] = View(device, terrains[index]);
    }

    internal uint[] Render(TerrainShadowRequest request, bool slopes = false) {
        if (planetTerrain != request.Planet.HasValue || planetTerrain && slopes)
            throw new ArgumentException("Terrain request does not match the shader variant.");
        Span<float> constants = stackalloc float[TerrainShadowRequest.ConstantCount];
        request.Pack(constants);
        int width = request.Geometry.Width, height = request.Geometry.Height;
        bool refine = !slopes;
        nint output = 0, refined = 0, staging = 0, unordered = 0, refinedUav = 0, buffer = 0;
        try {
            output = Texture(device, width, height, R32Uint, UnorderedAccess | (refine ? ShaderResource : 0));
            staging = Texture(device, width, height, R32Uint, 0, usage: 3, cpu: CpuRead);
            unordered = View(device, output, unordered: true);
            buffer = Constants(device, constants);
            ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)Slot(context, 71))(context, 0, 1, &buffer);
            Dispatch(slopes ? slopeShader : shader, unordered, width, height);
            if (refine) {
                refined = Texture(device, width, height, R32Uint, UnorderedAccess);
                refinedUav = View(device, refined, unordered: true);
                views[3] = View(device, output);
                Dispatch(refineShader, refinedUav, width, height);
            }
            return Read(context, refine ? refined : output, staging, width, height);
        } finally {
            var none = (nint)0;
            ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)Slot(context, 67))(context, 3, 1, &none);
            Release(views[3]); views[3] = 0;
            Release(buffer);
            Release(unordered);
            Release(refinedUav);
            Release(staging);
            Release(refined);
            Release(output);
        }
    }

    private void Dispatch(nint entry, nint unordered, int width, int height) {
        fixed (nint* input = views)
            ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)Slot(context, 67))(context, 0, 4, input);
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void*, void>)Slot(context, 68))(context, 0, 1, &unordered, null);
        ((delegate* unmanaged[Stdcall]<nint, nint, void*, uint, void>)Slot(context, 69))(context, entry, null, 0);
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, uint, void>)Slot(context, 41))(context, (uint)(width + 7) / 8, (uint)(height + 7) / 8, 1);
        var none = (nint)0;
        ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void*, void>)Slot(context, 68))(context, 0, 1, &none, null);
    }

    public void Dispose() {
        for (int i = 0; i < terrains.Length; i++) {
            Release(views[i]); views[i] = 0;
            Release(terrains[i]); terrains[i] = 0;
        }
        Release(shader); shader = 0;
        Release(refineShader); refineShader = 0;
        Release(slopeShader); slopeShader = 0;
        Release(context); context = 0;
        Release(device); device = 0;
        Release(memoryAdapter); memoryAdapter = 0;
    }
}
#endif
