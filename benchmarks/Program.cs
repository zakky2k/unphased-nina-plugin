// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Linq;
using System.Threading;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.planner;

internal static class Program
{
    private static StreamWriter csv = null!;
    private static readonly Process Process = Process.GetCurrentProcess();
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public;

    [STAThread]
    private static void Main(string[] args)
    {
        string plugin = Path.GetFullPath(args[0]), nina = Path.GetFullPath(args[1]);
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            foreach (string directory in new[] { plugin, nina })
            {
                string file = Path.Combine(directory, name.Name + ".dll");
                if (File.Exists(file)) return context.LoadFromAssemblyPath(file);
            }
            return null;
        };
        using var output = new StreamWriter(args[2]) { AutoFlush = true };
        csv = output;
        csv.WriteLine("scenario,phase,sample,elapsed_ms,cpu_ms,working_set_mib,private_mib");
        Run();
    }

    private static void Run()
    {
        var assembly = typeof(NightChartControl).Assembly;
        Console.WriteLine($"{assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion} {assembly.Location}");
        Console.WriteLine(System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources["PrimaryBrush"] = Brushes.LightBlue;
        app.Resources["SecondaryBrush"] = Brushes.White;
        app.Resources["TertiaryBackgroundBrush"] = Brushes.DarkSlateGray;
        app.Resources["BorderBrush"] = Brushes.DimGray;
        app.Resources["ButtonBackgroundSelectedBrush"] = Brushes.Orange;

        var site = new Site(50.0755, 14.4378, 250);
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Central Europe Standard Time");
        var calculator = new NightCalculator(site, zone);
        var start = new DateTimeOffset(2026, 11, 24, 12, 0, 0, TimeSpan.FromHours(1));
        NightPayload[] Compute(int count, int offset = 0) => Enumerable.Range(0, count)
            .Select(i => calculator.Compute(start.AddDays(i + offset))).ToArray();
        Measure("Compute one night", 30, i => Compute(1, i % 14), value => Check(value.Length == 1));
        Measure("Compute 31 nights sequentially", 20, _ => Compute(31), value => Check(value.Length == 31));
        var nights = Compute(31);

        NightRowVM MakeRow(int count) =>
            new(NightFrame.For(nights, count), NightChartVM.FrameMinutesAtZoom(count));
        var chartOne = MakeRow(1);
        var chartSeven = MakeRow(7);
        BitmapSource DrawChart(NightRowVM row)
        {
            var chart = new NightChartControl();
            chart.SetRow(row);
            chart.SetScheme(ChartScheme.Default);
            Layout(chart, 1200, 360);
            return Draw(chart, 1200, 360);
        }
        Measure("Paint one-night chart", 30, _ => DrawChart(chartOne), CheckBitmap);
        Measure("Paint seven-night chart", 30, _ => DrawChart(chartSeven), CheckBitmap);
        var scrub = new NightChartControl();
        scrub.SetRow(chartSeven);
        Layout(scrub, 1200, 360);
        Measure("Scrub seven-night chart", 30, i =>
        {
            scrub.SetScrub((i * 137 + 720) % 10000);
            return Draw(scrub, 1200, 360);
        }, CheckBitmap);

        Type Atlas(string name) => assembly.GetType("Zakfo.Unphased.Features.atlas." + name, true)!;
        MethodInfo Method(string type, string name, int count, BindingFlags kind = BindingFlags.Static) =>
            Atlas(type).GetMethods(Hidden | kind).Single(m => m.Name == name && m.GetParameters().Length == count);
        var instant = new DateTimeOffset(2026, 11, 28, 23, 0, 0, TimeSpan.Zero);
        Measure("Compute lunar geometry", 30, i => LunarAtlasGeometry.Calculate(instant.AddHours(i), site), _ => { });
        var geometry = LunarAtlasGeometry.Calculate(instant, site);
        var projection = Activator.CreateInstance(Atlas("LunarProjection"), Hidden | BindingFlags.Instance,
            null, new object[] { geometry, false }, null)!;
        var map = (FrameworkElement)Activator.CreateInstance(Atlas("LunarVectorMap"))!;
        Layout(map, 900, 700);
        Method("LunarVectorMap", "SetFrame", 3, BindingFlags.Instance).Invoke(map, [projection, true, false]);
        Method("LunarVectorMap", "SetLevels", 1, BindingFlags.Instance).Invoke(map, [1d]);
        var viewport = Method("LunarVectorMap", "SetViewport", 3, BindingFlags.Instance);
        Measure("Atlas vector overview", 30, i =>
        {
            viewport.Invoke(map, [new Point(450 + i % 11, 350), 320d, false]);
            return Draw(map, 900, 700);
        }, CheckBitmap);
        Measure("Atlas vector zoom pan", 30, i =>
        {
            viewport.Invoke(map, [new Point(350 + i * 8, 380 - i * 4), 1800d, false]);
            return Draw(map, 900, 700);
        }, CheckBitmap);

        var loadPhoto = Method("LunarAtlasRenderer", "LoadColor", 2);
        object Photo()
        {
            using var stream = assembly.GetManifestResourceStream("LunarAtlas.Color.jpg")!;
            return loadPhoto.Invoke(null, [stream, 8192])!;
        }
        var loadGrid = Method("LunarElevation", "ReadZlib", 3);
        using var gridStream = assembly.GetManifestResourceStream("LunarAtlas.Elevation.zlib")!;
        var grid = loadGrid.Invoke(null, [gridStream, "embedded elevation grid", 1024]);
        var photoRender = Method("LunarAtlasRenderer", "RenderPhoto", 10);
        var full = new Rect(-1, -1, 2, 2);
        var token = CancellationToken.None;
        var photo = Measure("Decode bundled 8K Moon texture", 12, _ => Photo(), value => Check(value != null));
        var lit = photoRender.ReturnType.GetProperty("Lit")!;
        BitmapSource RenderPhoto(Rect bounds, int width, int height) => (BitmapSource)lit.GetValue(photoRender.Invoke(
            null, [projection, bounds, width, height, token, false, photo, grid, false, 1d]))!;
        Measure("Photo overview 1536x1536", 20, _ => RenderPhoto(full, 1536, 1536), CheckBitmap);
        var zoom = new Rect(-0.30, -0.26, 0.72, 0.56);
        Measure("Photo zoom 900x700", 20, _ => RenderPhoto(zoom, 900, 700), CheckBitmap);

        var shadow = Method("LunarShadowRelief", "Render", 8);
        var balanced = ((Rect Bounds, int Width, int Height))Method("AtlasRenderCoordinator", "ShadowCrop", 4)
            .Invoke(null, [zoom, 900, 700, false])!;
        Console.WriteLine($"Balanced shadow raster {balanced.Width}x{balanced.Height}");
        BitmapSource RenderShadow(Rect bounds, int width, int height) =>
            (BitmapSource)shadow.Invoke(null, [projection, bounds, width, height, token, true, grid, true])!;
        Measure("Zoom shadows balanced", 20, _ => RenderShadow(balanced.Bounds, balanced.Width, balanced.Height), CheckBitmap);
        Measure("Zoom shadows full 900x700", 20, _ => RenderShadow(zoom, 900, 700), CheckBitmap);
    }

    private static T Measure<T>(string name, int count, Func<int, T> run, Action<T> validate)
    {
        T One(string phase, int index)
        {
            Process.Refresh();
            var cpuStart = Process.TotalProcessorTime;
            long start = Stopwatch.GetTimestamp();
            T result = run(index);
            double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Process.Refresh();
            double cpu = (Process.TotalProcessorTime - cpuStart).TotalMilliseconds;
            double working = Process.WorkingSet64 / 1048576d;
            double committed = Process.PrivateMemorySize64 / 1048576d;
            validate(result);
            csv.WriteLine(FormattableString.Invariant($"{name},{phase},{index},{elapsed:F4},{cpu:F4},{working:F2},{committed:F2}"));
            return result;
        }
        One("first", 0);
        One("warmup", 1);
        One("warmup", 2);
        T last = default!;
        for (int i = 1; i <= count; i++) last = One("measured", i);
        Console.WriteLine($"{name}: {count} measured samples");
        return last;
    }

    private static void Layout(FrameworkElement element, int width, int height)
    {
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();
    }

    private static RenderTargetBitmap Draw(FrameworkElement element, int width, int height)
    {
        element.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        return bitmap;
    }

    private static void CheckBitmap(BitmapSource bitmap)
    {
        int width = bitmap.PixelWidth, height = bitmap.PixelHeight;
        var row = new byte[width * 4];
        foreach (int y in new[] {height / 4, height / 2, height * 3 / 4})
        {
            bitmap.CopyPixels(new Int32Rect(0, y, width, 1), row, row.Length, 0);
            if (row.Any(b => b != 0)) return;
        }
        throw new InvalidOperationException("Rendered bitmap has no content in sampled rows");
    }

    private static void Check(bool success)
    {
        if (!success) throw new InvalidOperationException("Benchmark output failed validation");
    }
}
