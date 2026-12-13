// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NUnit.Framework;
using Zakfo.Unphased.Features.atlas;

namespace Zakfo.Unphased.Tests.Features.planner {
    public partial class PlannerPanelWiringTests {
        [Test, Explicit("Capture the N.I.N.A. viewport for cross-host Atlas Viewer image comparisons.")]
        public void CaptureStandaloneViewerReference() => RunInteractionBenchmark((panel, _, atlas) => {
            string output = Environment.GetEnvironmentVariable("UNPHASED_LUNAR_ACCEL_OUTPUT")!;
            var viewport = atlas.Viewport;
            double previousWidth = viewport.Width, previousHeight = viewport.Height;
            try {
                viewport.Width = viewport.Height = 512;
                host.UpdateLayout();
                panel.ShowAtlasCommand.Execute(null);
                panel.AtlasInstant = InteractionInstant;
                panel.AtlasSettings.AtlasLandings = false;
                panel.AtlasSettings.AtlasGrid = false;
                WaitInteraction(() => atlas.Map.ShadowMask != null, atlas, "initial Moon");
                foreach (string mode in new[] { "Atlas", "Photo", "Globe view", "Globe photo" }) {
                    SelectDisplayMode(atlas, mode);
                    var oldMask = atlas.Map.ShadowMask;
                    panel.AtlasInstant = InteractionInstant.AddMinutes(2);
                    WaitInteraction(() => atlas.Map.ShadowMask is { } mask && !ReferenceEquals(mask, oldMask),
                        atlas, mode + " changed time");
                    var changedMask = atlas.Map.ShadowMask;
                    panel.AtlasInstant = InteractionInstant;
                    WaitInteraction(() => atlas.Map.ShadowMask is { } mask && !ReferenceEquals(mask, changedMask)
                        && (!mode.StartsWith("Globe", StringComparison.Ordinal) || mask.PixelWidth == LunarAtlasView.GlobeShadowSize)
                        && atlas.Status.Text.Length == 0 && (!mode.Contains("photo", StringComparison.OrdinalIgnoreCase)
                        || atlas.IsPhotoViewportSettled), atlas, mode + " settled frame");
                    host.UpdateLayout();
                    PumpInteractionUi();
                    var snapshot = new RenderTargetBitmap(512, 512, 96, 96, PixelFormats.Pbgra32);
                    var settledMask = atlas.Map.ShadowMask;
                    snapshot.Render(atlas.MapSurface);
                    if (mode == "Photo") {
                        // Read the presented request rather than inferring the displayed time from the controls.
                        // Keep this test-only observation next to the explicit capture.
                        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                        var shown = (ITuple)typeof(LunarAtlasView).GetField("displayed", flags)!.GetValue(atlas)!;
                        var pan = (System.Windows.Vector)typeof(LunarAtlasView).GetField("pan", flags)!.GetValue(atlas)!;
                        var settings = panel.AtlasSettings;
                        var dpi = VisualTreeHelper.GetDpi(viewport);
                        var site = settings.EffectiveAtlasSite()!.Value;
                        Assert.That(shown.Length, Is.EqualTo(10));
                        Assert.That(shown[1], Is.EqualTo(site));
                        File.WriteAllText(Path.Combine(output, "photo-evidence.json"), JsonSerializer.Serialize(new {
                            Instant = (System.DateTimeOffset)shown[0]!, HorizonUp = (bool)shown[2]!,
                            NightVision = (bool)shown[3]!, Photo = (bool)shown[4]!, Globe = shown[8] != null,
                            Preview = (bool)shown[9]!, Zoom = panel.AtlasZoom, PanX = pan.X, PanY = pan.Y,
                            SiteLatitude = site.Lat, SiteLongitude = site.Lon, SiteElevation = site.Elev,
                            Grid = settings.AtlasGrid, Landings = settings.AtlasLandings,
                            OverlayDetail = atlas.FeatureDetail.Value, ShadowIntensity = atlas.ShadowLevel.Value,
                            LabelSize = settings.AtlasLabelSize, NightLabels = settings.AtlasNightLabels,
                            HighContrastLabels = settings.AtlasHighContrastLabels,
                            UseGpu = settings.AtlasGpuPhoto || settings.AtlasGpuRelief,
                            FullResolutionShadows = panel.AtlasFullShadowResolution,
                            Width = viewport.ActualWidth, Height = viewport.ActualHeight,
                            DpiX = snapshot.DpiX, DpiY = snapshot.DpiY, HostScale = dpi.DpiScaleX,
                            Settled = atlas.IsPhotoViewportSettled && atlas.Status.Text.Length == 0,
                            Fresh = !ReferenceEquals(changedMask, settledMask) && ReferenceEquals(settledMask, atlas.Map.ShadowMask),
                            PreviousInstant = InteractionInstant.AddMinutes(2),
                            Software = System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(host).Handle)
                                .CompositionTarget.RenderMode == System.Windows.Interop.RenderMode.SoftwareOnly
                        }));
                    }
                    using var file = File.Create(Path.Combine(output, mode.ToLowerInvariant().Replace(' ', '-') + ".png"));
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(snapshot));
                    encoder.Save(file);
                }
                File.WriteAllText(Path.Combine(output, "scene.json"), JsonSerializer.Serialize(new {
                    Width = 512, Height = 512, Instant = InteractionInstant, Zoom = 1, HorizonUp = true,
                    SiteLatitude = 50.0755, SiteLongitude = 14.4378, SiteElevation = panel.AtlasSettings.EffectiveAtlasSite()?.Elev,
                    Grid = false, Landings = false, OverlayDetail = atlas.FeatureDetail.Value, ShadowIntensity = .7
                }));
                return [];
            } finally {
                viewport.Width = previousWidth;
                viewport.Height = previousHeight;
                host.UpdateLayout();
            }
        }, loadPlanner: false);
    }
}
