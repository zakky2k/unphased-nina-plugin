// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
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
                    snapshot.Render(atlas.MapSurface);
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
