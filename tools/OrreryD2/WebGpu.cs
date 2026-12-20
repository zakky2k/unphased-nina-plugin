// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using Microsoft.ClearScript.JavaScript;
using Microsoft.ClearScript.V8;
using System.Diagnostics;
using System.Numerics;
using SkiaSharp;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

sealed partial class Gpu : IDisposable {
    const string Lib = "atlas_d2";
    [DllImport(Lib)] static extern nint openD2(int backend, int lowPower, string globe, string ship, StringBuilder name);
    [DllImport(Lib)] static extern void closeD2(nint ctx);
    [DllImport(Lib)] static extern nint uploadD2(nint ctx, int w, int h, byte[] rgba);
    [DllImport(Lib, EntryPoint="uploadD2")] static extern nint UploadView(nint ctx, int w, int h, nint rgba);
    [DllImport(Lib)] static extern void releaseD2(nint view);
    [DllImport(Lib)] static extern nint meshD2(nint ctx, int kind, nint tex, nint normal, int count, float[]? data);
    [DllImport(Lib)] static extern void freeD2(nint mesh);
    [DllImport(Lib)] static extern int beginD2(nint ctx, int size, int ship);
    [DllImport(Lib)] static extern void drawD2(nint ctx, nint mesh, float[] parameters);
    [DllImport(Lib)] static extern int readD2(nint ctx, int size, [Out] byte[] pixels);

    readonly bool directUpload = Environment.GetEnvironmentVariable("ORRERY_DIRECT_UPLOAD") == "1";
    readonly bool reuse = Environment.GetEnvironmentVariable("ORRERY_REUSE_PIXELS") == "1";
    byte[] readPixels = [], averaged = [];
    readonly nint ctx;
    readonly Drawing draw;
    readonly byte[] assets;
    readonly JsonElement offsets;
    readonly Dictionary<int,nint> globes = new();
    readonly List<nint> maps = new();
    readonly List<nint> meshes = new();
    public Gpu(string folder, Drawing drawing, byte[] models, string catalogue) {
        draw = drawing; assets = models;
        offsets = JsonSerializer.Deserialize<JsonElement>(catalogue).GetProperty("assets");
        var name = new StringBuilder(256);
        string Shader(string key) => File.ReadAllText(Path.Combine(Path.GetDirectoryName(typeof(Gpu).Assembly.Location)!, key+".wgsl"));
        var start = Stopwatch.GetTimestamp();
        int backend = Environment.GetEnvironmentVariable("ORRERY_D2") == "dx12" ? 12 : 6;
        int lowPower = Environment.GetEnvironmentVariable("ORRERY_LOW_POWER") == "1" ? 1 : 0;
        ctx = openD2(backend, lowPower, Shader("globe"), Shader("ship"), name);
        if (ctx == 0) throw new InvalidOperationException("D2 adapter or pipeline unavailable");
        Console.WriteLine($"D2 {name} pipelines {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F2} ms");
        Texture(1,1,[255,255,255,255]);
#if !PLUGIN_DOCK
        if(Environment.GetEnvironmentVariable("ORRERY_D2_RINGS")=="1") draw.Projector=this;
#endif
    }
    nint Mesh(int kind, nint tex, nint normal, int count, float[]? data) {
        var mesh = meshD2(ctx,kind,tex,normal,count,data);
        return mesh != 0 ? mesh : throw new OutOfMemoryException();
    }
    public void Register(V8ScriptEngine js) {
        js.Script.sphere = new Action<int,int,int,string>(Sphere);
        js.Script.texture = new Action<int,int,int,IArrayBufferView>((key,w,h,buf) => {
            if(w<=0 || h<=0 || buf.Size!=checked((ulong)w*(ulong)h*4)) throw new InvalidDataException();
            // The queue copies the source during WriteTexture. Never retain a pointer into V8.
            var tex = directUpload
                ? buf.InvokeWithDirectAccess(ptr => UploadView(ctx,w,h,ptr))
                : Upload(w,h,buf.GetBytes());
            try { globes.Add(key,Mesh(0,tex,0,3,null)); }
            finally { releaseD2(tex); }
        });
        js.Script.forget = new Action<int>(key => { if (globes.Remove(key,out var m)) freeD2(m); });
        js.Script.ship = new Action<int,string,int,string>(Ship);
    }
    nint Upload(int w,int h,byte[] pixels) {
        if(w<=0 || h<=0 || pixels.Length!=checked(w*h*4)) throw new InvalidDataException();
        return uploadD2(ctx,w,h,pixels);
    }
    int Texture(int w,int h,byte[] pixels) {
        maps.Add(Upload(w,h,pixels));
        return maps.Count-1;
    }
    static void Set(float[] p,int i,Vector3 v) {
        p[i]=v.X; p[i+1]=v.Y; p[i+2]=v.Z;
    }
    void Begin(int width,int ship) {
        if(beginD2(ctx,width,ship)==0) throw new InvalidOperationException($"D2 target unavailable ({width})");
    }
    void Sphere(int tile,int key,int size,string json) {
        var state=JsonSerializer.Deserialize<JsonElement>(json);
        var p=new float[40];
        int i=0;
        foreach(var k in new[]{"east","north","prime","light"}) Set(p,4*i++,Vec(state.GetProperty(k)));
        i=0;
        foreach(var c in state.GetProperty("casters").EnumerateArray()) {
            if(i>=4) throw new InvalidDataException();
            Set(p,16+4*i,Vec(c.GetProperty("delta")));
            p[19+4*i]=c.GetProperty("radius").GetSingle();
            p[32+i++]=c.GetProperty("spread").GetSingle();
        }
        p[36]=state.GetProperty("emissive").GetBoolean()?1:0; p[37]=i;
        Begin(size,0);
        drawD2(ctx,globes[key],p);
        Read(tile,size,1);
    }
    void Ship(int tile,string name,int size,string json) {
        if(!models.TryGetValue(name,out var model)) models[name]=model=Load(name);
        var state=JsonSerializer.Deserialize<JsonElement>(json);
        Vector3 Dir(string k) { var v=Vec(state.GetProperty(k)); return new(v.X,v.Z,-v.Y); }
        var eye=Dir("view");
        var right=Vector3.Normalize(Vector3.Cross(Math.Abs(eye.Y)>.9999?Vector3.UnitZ:Vector3.UnitY,eye));
        int factor=size<=256?4:2;
        Begin(size*factor,1);
        var p=new float[40];
        Set(p,0,model.Center); p[3]=model.Radius;
        Set(p,4,right); Set(p,8,Vector3.Cross(eye,right)); Set(p,12,eye); Set(p,16,Dir("light"));
        foreach(var part in model.Parts) {
            Set(p,20,part.Tint);
            p[24]=part.Metal; p[25]=part.Roughness; p[26]=part.NormalScale; p[27]=part.Normal!=0?1:0;
            drawD2(ctx,meshes[part.Vao],p);
        }
        Read(tile,size,factor);
    }
    byte[] Scratch(ref byte[] cached,int length) {
        if(!reuse) return new byte[length];
        if(cached.Length!=length) cached=new byte[length];
        return cached;
    }
    void Read(int tile,int size,int factor) {
        int width=size*factor;
        var pixels=Scratch(ref readPixels,width*width*4);
        var start=Stopwatch.GetTimestamp();
        if(readD2(ctx,width,pixels)==0) throw new InvalidOperationException("D2 readback failed");
        Timings.Read(start);
        if(factor==1) { draw.Put(tile,size,size,pixels); return; }
        var small=Scratch(ref averaged,size*size*4);
        for(int y=0;y<size;y++)
            for(int x=0;x<size;x++)
                for(int c=0;c<4;c++) {
                    int sum=0;
                    for(int dy=0;dy<factor;dy++)
                        for(int dx=0;dx<factor;dx++)
                            sum+=pixels[((y*factor+dy)*width+x*factor+dx)*4+c];
                    small[(y*size+x)*4+c]=(byte)(sum/(factor*factor));
                }
        draw.Put(tile,size,size,small);
    }
#if !PLUGIN_DOCK
    SKImage? ringSource;
    SKBitmap? projected;
    SKMatrix lastMatrix;
    SKRect lastRect;
    int lastX,lastY, projections;
    nint ringMesh;
    // Preserve Skia front/back and moving shadow clips, project once per transform.
    public bool Ring(SKCanvas canvas, SKImage image, SKBitmap source, SKRect dst, SKPaint paint, int w, int h) {
        var matrix=canvas.TotalMatrix;
        if(!matrix.TryInvert(out var inv)) return false;
        var bounds=matrix.MapRect(dst);
        int x=Math.Max(0,(int)Math.Floor(bounds.Left)), y=Math.Max(0,(int)Math.Floor(bounds.Top));
        int size=Math.Max(Math.Min(w,(int)Math.Ceiling(bounds.Right))-x, Math.Min(h,(int)Math.Ceiling(bounds.Bottom))-y);
        if(size<=0 || size>1024) return false;
        if(ringSource!=image) {
            if(ringMesh!=0) { freeD2(ringMesh); ringMesh=0; }
            var view=Upload(source.Width,source.Height,source.Bytes);
            ringMesh=Mesh(0,view,0,3,null);
            releaseD2(view);
            ringSource=image;
            projected?.Dispose(); projected=null;
        }
        if(projected==null || projected.Width!=size || !lastMatrix.Equals(matrix) || lastRect!=dst || x!=lastX || y!=lastY) {
            float[] p=new float[40];
            var origin=inv.MapPoint(x,y);
            Set(p,0,new(inv.ScaleX/dst.Width,inv.SkewX/dst.Width,(origin.X-dst.Left)/dst.Width));
            Set(p,4,new(inv.SkewY/dst.Height,inv.ScaleY/dst.Height,(origin.Y-dst.Top)/dst.Height));
            p[38]=1;
            Begin(size,0);
            drawD2(ctx,ringMesh,p);
            var bytes=new byte[size*size*4];
            var start=Stopwatch.GetTimestamp();
            if(readD2(ctx,size,bytes)==0) throw new InvalidOperationException("Ring readback failed");
            Timings.Read(start);
            if(projected?.Width!=size) {
                projected?.Dispose();
                projected=new SKBitmap(size,size,SKColorType.Rgba8888,SKAlphaType.Premul);
            }
            Marshal.Copy(bytes,0,projected.GetPixels(),bytes.Length);
            projected.NotifyPixelsChanged();
            lastMatrix=matrix; lastRect=dst; lastX=x; lastY=y;
            projections++;
        }
        canvas.Save(); canvas.ResetMatrix(); canvas.DrawBitmap(projected,x,y,paint); canvas.Restore();
        return true;
    }
#endif
    public void Dispose() {
#if !PLUGIN_DOCK
        if(ringMesh!=0) { freeD2(ringMesh); Console.WriteLine($"Ring projections {projections}"); }
        projected?.Dispose();
#endif
        foreach(var mesh in globes.Values) freeD2(mesh);
        foreach(var mesh in meshes) freeD2(mesh);
        foreach(var map in maps) releaseD2(map);
        closeD2(ctx);
    }
}
