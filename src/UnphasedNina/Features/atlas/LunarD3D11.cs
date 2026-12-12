// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Runtime.InteropServices;
using System.Text;

namespace Zakfo.Unphased.Features.atlas;

internal static unsafe class LunarD3D11 {
    internal const uint R32Uint = 42, Rgba32Float = 2;
    internal const uint ShaderResource = 8, UnorderedAccess = 128, CpuRead = 0x20000;

    [StructLayout(LayoutKind.Sequential)]
    private struct TextureDesc {
        internal uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality;
        internal uint Usage, BindFlags, CpuAccess, MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InitialData {
        internal void* Data;
        internal uint Pitch, SlicePitch;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BufferDesc {
        internal uint ByteWidth, Usage, BindFlags, CpuAccess, MiscFlags, Stride;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Box {
        internal uint Left, Top, Front, Right, Bottom, Back;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Mapped {
        internal void* Data;
        internal uint RowPitch, DepthPitch;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct AdapterDesc {
        internal fixed char Description[128];
        internal uint Vendor, Device, Subsystem, Revision;
        internal nuint VideoMemory, SystemMemory, SharedMemory;
        internal long Luid;
        internal uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceOptions2 {
        internal int PixelShaderStencilRef, AdditionalTypedUavFormats, RasterizerOrderedViews;
        internal int ConservativeRasterizationTier, TiledResourcesTier, MapOnDefaultTextures, StandardSwizzle, Uma;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VideoMemory {
        internal ulong Budget, CurrentUsage, AvailableForReservation, CurrentReservation;
    }

    private readonly record struct AdapterCandidate(nint Pointer, string Name, ulong DedicatedBytes);

    internal static string CreateDevice(out nint device, out nint context, out nint memoryAdapter,
        out ulong dedicatedBytes, uint? vendor = null, bool requireDedicated = true) {
        var candidates = FindAdapters(vendor);
        bool benchmarkSharedMemory = AppContext.TryGetSwitch("Unphased.Benchmark.AllowIntegratedGpu", out bool allowIntegrated)
            && allowIntegrated;
        device = context = memoryAdapter = 0;
        dedicatedBytes = 0;
        int deviceFailure = 0;
        try {
            foreach (var adapter in candidates.OrderByDescending(candidate => candidate.DedicatedBytes)) {
                nint created = 0, immediate = 0, residency = 0;
                try {
                    int hr = D3D11CreateDevice(adapter.Pointer, 0, 0, 0, null, 0, 7, out created, out uint level, out immediate);
                    if (IsDriverFailure(hr)) deviceFailure = hr;
                    if (hr < 0 || level < 0xb000) continue;
                    bool requiresDiscrete = requireDedicated && !benchmarkSharedMemory;
                    if (requiresDiscrete && !IsDiscrete(created)) continue;
                    var id = new Guid("645967a4-1392-4310-a798-8053ce3e93fd");
                    if (Marshal.QueryInterface(adapter.Pointer, ref id, out residency) < 0) continue;
                    if (!TryQueryMemory(residency, out var memory)) continue;
                    ulong limit = benchmarkSharedMemory && !IsDiscrete(created) ? memory.Budget : adapter.DedicatedBytes;
                    (device, context, memoryAdapter, dedicatedBytes) = (created, immediate, residency, limit);
                    created = immediate = residency = 0;
                    return adapter.Name;
                } catch (Exception ex) when (IsDriverFailure(ex.HResult)) {
                    deviceFailure = ex.HResult;
                } finally {
                    Release(residency);
                    Release(immediate);
                    Release(created);
                }
            }
            if (deviceFailure != 0) Check(deviceFailure);
            throw new NotSupportedException(requireDedicated && !benchmarkSharedMemory
                ? "No dedicated Direct3D 11 adapter with a readable local memory budget."
                : "No matching Direct3D 11 hardware adapter with a readable local memory budget.");
        } finally {
            foreach (var adapter in candidates) Release(adapter.Pointer);
        }
    }

    private static bool IsDiscrete(nint device) {
        DeviceOptions2 options = default;
        const uint options2 = 14;  // D3D11_FEATURE_D3D11_OPTIONS2
        int hr = ((delegate* unmanaged[Stdcall]<nint, uint, DeviceOptions2*, uint, int>)Slot(device, 33))(
            device, options2, &options, (uint)sizeof(DeviceOptions2));
        if (IsDriverFailure(hr)) Check(hr);
        return hr >= 0 && options.Uma == 0;
    }

    internal static bool TryQueryMemory(nint adapter, out VideoMemory memory) {
        VideoMemory info = default;
        // IDXGIAdapter3, node zero and the local (dedicated) memory segment.
        int hr = ((delegate* unmanaged[Stdcall]<nint, uint, uint, VideoMemory*, int>)Slot(adapter, 14))(adapter, 0, 0, &info);
        if (IsDriverFailure(hr)) Check(hr);
        memory = info;
        return hr >= 0;
    }

    internal static bool IsDriverFailure(int hr) => (uint)hr is 0x887a0005 or 0x887a0006 or 0x887a0007 or 0x887a0020;

    internal static nint Texture(nint device, int width, int height, uint format,
        uint bind, uint usage = 0, uint cpu = 0, int slices = 1, void* data = null, int pitch = 0) {
        var desc = new TextureDesc {
            Width = (uint)width, Height = (uint)height, MipLevels = 1, ArraySize = (uint)slices, Format = format,
            SampleCount = 1, Usage = usage, BindFlags = bind, CpuAccess = cpu
        };
        var initial = new InitialData { Data = data, Pitch = (uint)pitch };
        nint result;
        Check(((delegate* unmanaged[Stdcall]<nint, TextureDesc*, InitialData*, nint*, int>)Slot(device, 5))(
            device, &desc, data == null ? null : &initial, &result));
        return result;
    }

    internal static nint View(nint device, nint texture, bool unordered = false) {
        nint view;
        Check(((delegate* unmanaged[Stdcall]<nint, nint, void*, nint*, int>)Slot(device, unordered ? 8 : 7))(
            device, texture, null, &view));
        return view;
    }

    internal static nint Constants(nint device, ReadOnlySpan<float> values) {
        var desc = new BufferDesc { ByteWidth = (uint)(values.Length * sizeof(float)), Usage = 1, BindFlags = 4 };
        fixed (float* data = values) {
            var initial = new InitialData { Data = data };
            nint buffer;
            Check(((delegate* unmanaged[Stdcall]<nint, BufferDesc*, InitialData*, nint*, int>)Slot(device, 3))(
                device, &desc, &initial, &buffer));
            return buffer;
        }
    }

    internal static void UploadTile(nint context, nint texture, int slice, ReadOnlySpan<uint> pixels, int width, int height) {
        var box = new Box { Right = (uint)width, Bottom = (uint)height, Back = 1 };
        fixed (uint* data = pixels)
            ((delegate* unmanaged[Stdcall]<nint, nint, uint, Box*, void*, uint, uint, void>)Slot(context, 48))(
                context, texture, (uint)slice, &box, data, (uint)(width * sizeof(uint)), 0);
    }

    internal static void CopyTile(nint context, nint destination, int to, nint source, int from) =>
        ((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, uint, uint, nint, uint, Box*, void>)Slot(context, 46))(
            context, destination, (uint)to, 0, 0, 0, source, (uint)from, null);

    internal static void Flush(nint context) => ((delegate* unmanaged[Stdcall]<nint, void>)Slot(context, 111))(context);

    internal static void ClearUint(nint context, nint view) {
        uint* values = stackalloc uint[4] { 0, 0, 0, 0 };
        ((delegate* unmanaged[Stdcall]<nint, nint, uint*, void>)Slot(context, 51))(context, view, values);
    }

    internal static uint[] Read(nint context, nint texture, nint staging, int width, int height) {
        ((delegate* unmanaged[Stdcall]<nint, nint, nint, void>)Slot(context, 47))(context, staging, texture);
        Mapped mapped;
        Check(((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, uint, Mapped*, int>)Slot(context, 14))(
            context, staging, 0, 1, 0, &mapped));
        try {
            var result = new uint[checked(width * height)];
            for (int y = 0; y < height; y++) {
                var row = (uint*)((byte*)mapped.Data + y * mapped.RowPitch);
                new ReadOnlySpan<uint>(row, width).CopyTo(result.AsSpan(y * width, width));
            }
            return result;
        } finally {
            ((delegate* unmanaged[Stdcall]<nint, nint, uint, void>)Slot(context, 15))(context, staging, 0);
        }
    }

    internal static nint Compile(nint device, string code, string entry, bool optimizeForThroughput = true) {
        var bytes = Encoding.UTF8.GetBytes(code);
        const uint optimizationLevel3 = 0x8000;
        int hr = D3DCompile(bytes, (nuint)bytes.Length, null, 0, 0, entry, "cs_5_0",
            optimizeForThroughput ? optimizationLevel3 : 0, 0, out nint blob, out nint errors);
        try {
            if (hr < 0 && errors != 0)
                throw new InvalidOperationException(Marshal.PtrToStringAnsi((nint)BlobData(errors)));
            Check(hr);
            nint result;
            var count = ((delegate* unmanaged[Stdcall]<nint, nuint>)Slot(blob, 4))(blob);
            Check(((delegate* unmanaged[Stdcall]<nint, void*, nuint, nint, nint*, int>)Slot(device, 18))(
                device, BlobData(blob), count, 0, &result));
            return result;
        } finally {
            Release(errors);
            Release(blob);
        }
    }

    private static void* BlobData(nint blob) => ((delegate* unmanaged[Stdcall]<nint, void*>)Slot(blob, 3))(blob);

    private static List<AdapterCandidate> FindAdapters(uint? vendor) {
        var id = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        Check(CreateDXGIFactory1(ref id, out nint factory));
        var adapters = new List<AdapterCandidate>();
        try {
            for (uint index = 0; ; index++) {
                nint adapter;
                int hr = ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(factory, 12))(factory, index, &adapter);
                if (hr == unchecked((int)0x887A0002)) break;
                Check(hr);
                try {
                    AdapterDesc desc;
                    Check(((delegate* unmanaged[Stdcall]<nint, AdapterDesc*, int>)Slot(adapter, 10))(adapter, &desc));
                    if ((desc.Flags & 2) != 0 || desc.VideoMemory == 0 || (vendor.HasValue && desc.Vendor != vendor.Value)) continue;
                    adapters.Add(new(adapter, new string(desc.Description).TrimEnd('\0'), desc.VideoMemory));
                    adapter = 0;
                } finally {
                    Release(adapter);
                }
            }
            return adapters;
        } catch {
            foreach (var adapter in adapters) Release(adapter.Pointer);
            throw;
        } finally {
            Release(factory);
        }
    }

    internal static nint Slot(nint instance, int index) => (*(nint**)instance)[index];
    internal static void Check(int hr) => Marshal.ThrowExceptionForHR(hr);
    internal static void Release(nint pointer) {
        if (pointer != 0) Marshal.Release(pointer);
    }

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory1(ref Guid id, out nint factory);

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int D3D11CreateDevice(nint adapter, uint type, nint module, uint flags,
        void* levels, uint count, uint sdkVersion, out nint device, out uint level, out nint context);

    [DllImport("d3dcompiler_47.dll", ExactSpelling = true, CharSet = CharSet.Ansi)]
    private static extern int D3DCompile(byte[] source, nuint size, string name, nint defines, nint include,
        string entry, string target, uint flags1, uint flags2, out nint code, out nint errors);
}
