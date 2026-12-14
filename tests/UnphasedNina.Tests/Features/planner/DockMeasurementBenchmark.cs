// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NUnit.Framework;

namespace Zakfo.Unphased.Tests.Features.planner;

public partial class PlannerPanelWiringTests {
    // Deliberately independent of the diagnostic API. This same test runs against the parent build.
    [Test, Explicit("Isolated Compact dock control, one fresh panel per arm"), NonParallelizable]
    public void MeasureDockObservationCost() {
        var root = Environment.GetEnvironmentVariable("UNPHASED_LUNAR_ACCEL_OUTPUT")
            ?? throw new InvalidOperationException("Set an unused output folder.");
        var order = Environment.GetEnvironmentVariable("UNPHASED_DOCK_ORDER") ?? "A";
        Assert.That(order, Does.Match("^[AB]+$"));
        string[] names = ["UNPHASED_LUNAR_ACCEL_OUTPUT", "UNPHASED_DOCK_TRACE", "UNPHASED_DOCK_ISOLATED"];
        var saved = names.Select(Environment.GetEnvironmentVariable).ToArray();
        try {
            for (int i = 0; i < order.Length; ++i) {
                var dir = Path.Combine(root, $"{i:D2}-{order[i]}");
                Assert.That(Directory.Exists(dir), Is.False);
                Directory.CreateDirectory(dir);
                Environment.SetEnvironmentVariable(names[0], dir);
                Environment.SetEnvironmentVariable(names[1], order[i] == 'B' ? dir : null);
                Environment.SetEnvironmentVariable(names[2], "1");
                var samples = new List<object>();
                RunInteractionBenchmark((panel, _, atlas) => {
                    var night = panel.Planner.SelectedNight;
                    panel.Planner.SetMouseScrub((InteractionInstant - night.Payload.FrameNoon).TotalMinutes);
                    void Measure(string name, Action input, Func<bool> ready) {
                        var bytes = GC.GetAllocatedBytesForCurrentThread();
                        var start = Stopwatch.GetTimestamp();
                        input();
                        host.UpdateLayout();
                        PumpInteractionUi();
                        WaitInteraction(ready, atlas, name);
                        var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
                        host.UpdateLayout();
                        PumpInteractionUi();
                        var bitmap = new RenderTargetBitmap(InteractionWidth, InteractionHeight, 96, 96, PixelFormats.Pbgra32);
                        bitmap.Render(atlas.MapSurface);
                        var pixels = new byte[InteractionWidth * InteractionHeight * 4];
                        bitmap.CopyPixels(pixels, InteractionWidth * 4, 0);
                        Assert.That(pixels.Any(b => b != 0), Is.True);
                        samples.Add(new { name, ms, bytes, camera = new[] { atlas.DiskPosition.X,
                            atlas.DiskPosition.Y, atlas.Disk.Width, panel.AtlasZoom }, sha256 = Convert.ToHexString(SHA256.HashData(pixels)) });
                    }
                    Measure("first", () => panel.ShowAtlasCommand.Execute(null),
                        () => atlas.IsVisible && atlas.Map.ShadowMask != null && atlas.Status.Text.Length == 0);
                    Assert.That(panel.AtlasInstant, Is.EqualTo(InteractionInstant));
                    SelectDisplayMode(atlas, "Photo");
                    WaitInteraction(() => atlas.IsPhotoViewportSettled, atlas, "photo");
                    var mask = atlas.Map.ShadowMask;
                    Measure("time", () => panel.AtlasInstant = InteractionInstant.AddMinutes(2),
                        () => atlas.IsPhotoViewportSettled && !ReferenceEquals(mask, atlas.Map.ShadowMask));
                    mask = atlas.Map.ShadowMask;
                    Measure("restore-time", () => panel.AtlasInstant = InteractionInstant,
                        () => atlas.IsPhotoViewportSettled && !ReferenceEquals(mask, atlas.Map.ShadowMask));
                    panel.ShowPlannerCommand.Execute(null);
                    host.UpdateLayout();
                    PumpInteractionUi();
                    Measure("warm", () => panel.ShowAtlasCommand.Execute(null),
                        () => atlas.IsVisible && atlas.IsPhotoViewportSettled);
                    panel.ShowPlannerCommand.Execute(null);
                    PumpInteractionUi();
                    return [];
                }, loadPlanner: true);
                PumpInteractionUi();
                File.WriteAllText(Path.Combine(dir, "control.json"), JsonSerializer.Serialize(samples));
                TestContext.Progress.WriteLine($"Dock control {i} {order[i]}");
            }
        } finally {
            for (int i = 0; i < names.Length; i++) Environment.SetEnvironmentVariable(names[i], saved[i]);
        }
    }
}
