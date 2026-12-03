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

    internal static string CreateDevice(out nint device, out nint context) {
        nint adapter = FindAdapter(out string name);
        device = context = 0;
        try {
            Check(D3D11CreateDevice(adapter, 0, 0, 0, null, 0, 7, out device, out uint level, out context));
            if (level < 0xb000) throw new NotSupportedException("Shader Model 5 is required.");
            return name;
        } finally {
            Release(adapter);
        }
    }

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

    internal static nint Compile(nint device, string code, string entry) {
        var bytes = Encoding.UTF8.GetBytes(code);
        int hr = D3DCompile(bytes, (nuint)bytes.Length, null, 0, 0, entry, "cs_5_0", 0x8000, 0, out nint blob, out nint errors);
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

    private static nint FindAdapter(out string name) {
        var id = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        Check(CreateDXGIFactory1(ref id, out nint factory));
        nint best = 0;
        nuint memory = 0;
        name = "";
        try {
            for (uint index = 0; ; index++) {
                nint adapter;
                int hr = ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(factory, 12))(factory, index, &adapter);
                if (hr == unchecked((int)0x887A0002)) break;
                Check(hr);
                try {
                    AdapterDesc desc;
                    Check(((delegate* unmanaged[Stdcall]<nint, AdapterDesc*, int>)Slot(adapter, 10))(adapter, &desc));
                    if ((desc.Flags & 2) != 0 || desc.VideoMemory < (4ul << 30)
                        || (best != 0 && desc.VideoMemory <= memory)) continue;
                    name = new string(desc.Description).TrimEnd('\0');
                    memory = desc.VideoMemory;
                    Release(best);
                    best = adapter;
                    adapter = 0;
                } finally {
                    Release(adapter);
                }
            }
            return best != 0 ? best : throw new NotSupportedException("No hardware DXGI adapter with 4 GiB dedicated memory.");
        } catch {
            Release(best);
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
