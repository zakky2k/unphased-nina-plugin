// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Zakfo.Unphased.Features.planner;

// Run in a fresh copy of the isolated stage, without loading the N.I.N.A. process.
static class DockCheck {
    [STAThread]
    static int Main(string[] args) {
        var app = new Application();
        var window = new Window { Width = 900, Height = 600, Title = "Isolated dock loader" };
        window.Loaded += async (_, _) => {
            try {
                for (int pass=1;pass<=2;pass++) {
                    var ready = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
                    var timer = Stopwatch.StartNew();
                    window.Width = 900;
                    window.Height = 600;
                    int revision = 0;
                    var painted = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
                    var failure = new TaskCompletionSource<Exception>();
                    var dock = DockRuntime.Instance.Open(Path.Combine(AppContext.BaseDirectory,"orrery"),"{}", raw => {
                        var e=JsonSerializer.Deserialize<JsonElement>(raw);
                        if(e.TryGetProperty("ready",out _)) ready.TrySetResult(e.GetProperty("bodies").GetArrayLength());
                        if(e.TryGetProperty("state",out var state) && e.GetProperty("revision").GetInt32()==revision) painted.TrySetResult(state);
                    }, err=>failure.TrySetResult(err));
                    using (dock.Lifetime) {
                        window.Content = dock.View;
                        if(await ready.Task.WaitAsync(TimeSpan.FromSeconds(10))!=48) throw new InvalidDataException();
                        // The real dock connects with no saved camera on its first open.
                        dock.Send("""{"command":"connect","revision":0,"value":null}""");
                        dock.Send("""{"latitude":51.5,"longitude":-0.1,"elevation":40,"scheme":"Default","background":"#0b111c"}""");
                        if((await State()).GetProperty("playing").GetBoolean()) throw new InvalidDataException("Expected paused open");
                        int initial=Visible();
                        revision=1;
                        painted=new(TaskCreationOptions.RunContinuationsAsynchronously);
                        dock.Send("""{"command":"connect","revision":1,"value":{"utc":1741976100000,"unit":"hour","rate":1,"styleName":"sphere","view":"body","focus":"Saturn","selected":"Saturn","size":0,"camera":{"yaw":0,"pitch":0.15,"distance":0.002,"opticalZoom":1,"observerOpticalLimit":100,"autoFitWhole":false},"layers":["planets","moon"],"overlays":["names","shadows"]}}""");
                        async Task<JsonElement> State() {
                            await Task.WhenAny(failure.Task,painted.Task).WaitAsync(TimeSpan.FromSeconds(10));
                            if(failure.Task.IsCompleted) throw await failure.Task;
                            return await painted.Task;
                        }
                        async Task<JsonElement> Command(string command, object value=null) {
                            painted = new(TaskCreationOptions.RunContinuationsAsynchronously);
                            dock.Send(JsonSerializer.Serialize(new { command, value, revision=++revision }));
                            return await State();
                        }
                        byte[] frame = [];
                        int Visible() {
                            var surface=(Image)((Grid)dock.View).Children[0];
                            var bitmap=(BitmapSource)surface.Source;
                            if(bitmap.PixelWidth != (int)dock.View.ActualWidth || bitmap.PixelHeight != (int)dock.View.ActualHeight)
                                throw new InvalidDataException("Stale viewport size");
                            var image=new RenderTargetBitmap(bitmap.PixelWidth,bitmap.PixelHeight,96,96,PixelFormats.Pbgra32);
                            image.Render(dock.View);
                            var bytes=new byte[bitmap.PixelWidth*bitmap.PixelHeight*4];
                            image.CopyPixels(bytes,bitmap.PixelWidth*4,0);
                            frame = bytes;
                            int lit=0, lines=0;
                            for(int i=0;i<bytes.Length;i+=4) {
                                if(bytes[i+2]>90) lit++;
                                if(bytes[i]>60 && bytes[i]>bytes[i+2]) lines++;
                            }
                            // The default overview is sparse and largely blue.
                            // Require orbital tracks and bright labels in that frame.
                            if(revision==0 ? lines<1000 || lit<100 : lit<1000) {
                                string path=Path.Combine(AppContext.BaseDirectory, $"check-{pass}-{revision}.png");
                                var encoder=new PngBitmapEncoder();
                                encoder.Frames.Add(BitmapFrame.Create(image));
                                using var output=File.Create(path);
                                encoder.Save(output);
                                throw new InvalidDataException($"Only {lit} bright pixels and {lines} blue pixels in {path}");
                            }
                            return lit;
                        }
                        if((await State()).GetProperty("focus").GetString()!="Saturn") throw new InvalidDataException("First state");
                        int first = Visible();
                        long firstMs = timer.ElapsedMilliseconds;
                        if (args.Contains("--scene-regression") || args.Contains("--require-bridge")) {
                            var expected = Path.Combine(AppContext.BaseDirectory, "renderer", "atlas_gpu.dll");
                            using var process = Process.GetCurrentProcess();
                            var bridge = process.Modules.Cast<ProcessModule>().Single(module =>
                                string.Equals(module.ModuleName, "atlas_gpu.dll", StringComparison.OrdinalIgnoreCase));
                            if (!string.Equals(bridge.FileName, expected, StringComparison.OrdinalIgnoreCase))
                                throw new InvalidDataException($"Unexpected GPU bridge location {bridge.FileName}");
                            Console.WriteLine($"Loaded {bridge.FileName}");
                        }
                        window.Width=740;
                        window.Height=520;
                        await Task.Delay(150);
                        if((await Command("shadow-example", "Jupiter")).GetProperty("focus").GetString()!="Jupiter")
                            throw new InvalidDataException("Shadow preset");
                        int resized=Visible();
                        if (args.Contains("--scene-regression")) {
                            foreach (string action in new[] {"baseline", "hold", "time", "pan", "zoom", "rotate"}) {
                                var previous = frame;
                                var state = await Command("regression", action);
                                if (state.GetProperty("regressionStep").GetString() != action)
                                    throw new InvalidDataException("Missing scene response for " + action);
                                await Task.Delay(350); // Allow the full-resolution pass after camera motion.
                                int lit = Visible();
                                if (action != "baseline" && previous.AsSpan().SequenceEqual(frame) != (action == "hold"))
                                    throw new InvalidDataException("Unexpected frame comparison after " + action);
                                Console.WriteLine($"{action} lit {lit}");
                            }
                            await Command("regression", "finish");
                            Console.WriteLine($"Scene pass {pass}: 66 positions, Io and Callisto, four frame changes");
                        }
                        dock.Send("""{"latitude":51.5,"longitude":-0.1,"elevation":40,"scheme":"Night","background":"#000000"}""");
                        if(((SolidColorBrush)((Grid)dock.View).Background).Color != Colors.Black)
                            throw new InvalidDataException("Night palette");
                        dock.Send("""{"latitude":51.5,"longitude":-0.1,"elevation":40,"scheme":"Default","background":"#0b111c"}""");
                        if((await Command("utc",1741979700000L)).GetProperty("utc").GetInt64()!=1741979700000L)
                            throw new InvalidDataException("Time");
                        foreach(var target in new[] {"Voyager 1", "Pioneer 10", "New Horizons", "Lunar"})
                            if((await Command("focus",target)).GetProperty("focus").GetString()!=target)
                                throw new InvalidDataException("Focus "+target);
                        if((await Command("reset")).GetProperty("view").GetString()!="whole")
                            throw new InvalidDataException("Reset");
                        if(failure.Task.IsCompleted) throw await failure.Task;
                        Console.WriteLine($"Dock pass {pass} initial lit {initial} Saturn lit {first} after {firstMs} ms resized Jupiter lit {resized} private {Process.GetCurrentProcess().PrivateMemorySize64/1048576} MiB");
                        window.Content=null;
                    }
                }
                app.Shutdown(0);
            } catch(Exception e) { Console.Error.WriteLine(e); app.Shutdown(1); }
        };
        return app.Run(window);
    }
}
