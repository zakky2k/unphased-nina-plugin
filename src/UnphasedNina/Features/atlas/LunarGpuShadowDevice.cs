// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Runtime.InteropServices;
using System.Text;

namespace Zakfo.Unphased.Features.atlas;

// D3D11 compute runner. Its owner serializes dispatches on the immediate context.

internal unsafe sealed class LunarGpuShadowDevice : IDisposable {
    private const uint R32Uint = 42;
    private nint device, context, shader, refineShader, slopeShader;
    private readonly nint[] terrains = new nint[3], views = new nint[4];
    internal string Adapter { get; }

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

    internal LunarGpuShadowDevice(string code) {
        nint adapter = FindAdapter(out string name);
        Adapter = name;
        try {
            Check(D3D11CreateDevice(adapter, 0, 0, 0, null, 0, 7, out device, out uint level, out context));
            if (level < 0xb000) throw new NotSupportedException("Shader Model 5 is required.");
            shader = Compile(code, "main");
            refineShader = Compile(code, "refine");
            slopeShader = Compile(code, "slopes");
        } catch {
            Dispose();
            throw;
        } finally {
            Release(adapter);
        }
    }

    internal void Upload(int index, byte[] heights, int width, int height) {
        if (width % 2 != 0 || heights.LongLength != (long)width * height * 2)
            throw new ArgumentException("Expected pairs of native 16-bit heights.");
        fixed (byte* bytes = heights) {
            var data = new InitialData { Data = bytes, Pitch = (uint)(width * 2) };
            terrains[index] = Texture(width / 2, height, 1, 8, 0, &data);
        }
        nint view;
        Check(((delegate* unmanaged[Stdcall]<nint, nint, void*, nint*, int>)Slot(device, 7))(device, terrains[index], null, &view));
        views[index] = view;
    }

    internal uint[] Render(ReadOnlySpan<float> constants, int width, int height, bool slopes = false) {
        bool refine = !slopes;
        if (constants.Length != 36 || width <= 0 || height <= 0) throw new ArgumentException("Invalid dispatch.");
        nint output = 0, refined = 0, staging = 0, unordered = 0, refinedUav = 0, buffer = 0;
        try {
            output = Texture(width, height, 0, 128 | (refine ? 8u : 0u), 0, null);
            staging = Texture(width, height, 3, 0, 0x20000, null);
            Check(((delegate* unmanaged[Stdcall]<nint, nint, void*, nint*, int>)Slot(device, 8))(device, output, null, &unordered));
            fixed (float* data = constants) {
                var desc = new BufferDesc { ByteWidth = (uint)(constants.Length * sizeof(float)), Usage = 1, BindFlags = 4 };
                var initial = new InitialData { Data = data };
                Check(((delegate* unmanaged[Stdcall]<nint, BufferDesc*, InitialData*, nint*, int>)Slot(device, 3))(
                    device, &desc, &initial, &buffer));
            }
            ((delegate* unmanaged[Stdcall]<nint, uint, uint, nint*, void>)Slot(context, 71))(context, 0, 1, &buffer);
            Dispatch(slopes ? slopeShader : shader, unordered, width, height);
            if (refine) {
                refined = Texture(width, height, 0, 128, 0, null);
                Check(((delegate* unmanaged[Stdcall]<nint, nint, void*, nint*, int>)Slot(device, 8))(device, refined, null, &refinedUav));
                nint input;
                Check(((delegate* unmanaged[Stdcall]<nint, nint, void*, nint*, int>)Slot(device, 7))(device, output, null, &input));
                views[3] = input;
                Dispatch(refineShader, refinedUav, width, height);
            }
            ((delegate* unmanaged[Stdcall]<nint, nint, nint, void>)Slot(context, 47))(context, staging, refine ? refined : output);
            Mapped mapped;
            Check(((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, uint, Mapped*, int>)Slot(context, 14))(
                context, staging, 0, 1, 0, &mapped));
            try {
                var mask = new uint[width * height];
                for (int y = 0; y < height; y++) {
                    var row = (uint*)((byte*)mapped.Data + y * mapped.RowPitch);
                    new ReadOnlySpan<uint>(row, width).CopyTo(mask.AsSpan(y * width, width));
                }
                return mask;
            } finally {
                ((delegate* unmanaged[Stdcall]<nint, nint, uint, void>)Slot(context, 15))(context, staging, 0);
            }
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

    private nint Texture(int width, int height, uint usage, uint bind, uint cpu, InitialData* data) {
        var desc = new TextureDesc {
            Width = (uint)width, Height = (uint)height, MipLevels = 1, ArraySize = 1, Format = R32Uint,
            SampleCount = 1, Usage = usage, BindFlags = bind, CpuAccess = cpu
        };
        nint texture;
        Check(((delegate* unmanaged[Stdcall]<nint, TextureDesc*, InitialData*, nint*, int>)Slot(device, 5))(device, &desc, data, &texture));
        return texture;
    }

    private nint Compile(string code, string entry) {
        var bytes = Encoding.UTF8.GetBytes(code);
        int hr = D3DCompile(bytes, (nuint)bytes.Length, null, 0, 0, entry, "cs_5_0", 0x8000, 0, out nint blob, out nint errors);
        try {
            if (hr < 0 && errors != 0)
                throw new InvalidOperationException(Marshal.PtrToStringAnsi((nint)BlobData(errors)));
            Check(hr);
            nint compiled;
            var count = ((delegate* unmanaged[Stdcall]<nint, nuint>)Slot(blob, 4))(blob);
            Check(((delegate* unmanaged[Stdcall]<nint, void*, nuint, nint, nint*, int>)Slot(device, 18))(
                device, BlobData(blob), count, 0, &compiled));
            return compiled;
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

    private static nint Slot(nint instance, int index) => (*(nint**)instance)[index];
    private static void Check(int hr) => Marshal.ThrowExceptionForHR(hr);
    private static void Release(nint pointer) {
        if (pointer != 0) Marshal.Release(pointer);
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
    }

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory1(ref Guid id, out nint factory);

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int D3D11CreateDevice(nint adapter, uint type, nint module, uint flags,
        void* levels, uint count, uint sdkVersion, out nint device, out uint level, out nint context);

    [DllImport("d3dcompiler_47.dll", ExactSpelling = true, CharSet = CharSet.Ansi)]
    private static extern int D3DCompile(byte[] code, nuint length, string file, nint defines, nint includes,
        string entry, string target, uint flags1, uint flags2, out nint blob, out nint errors);
}
