// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Moq;
using NINA.Profile.Interfaces;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Markup;

namespace Zakfo.Unphased.Tests.Features.settings {
    /// <summary>
    /// Visual smoke test, not part of the automated run: renders the plugin's own options page - the
    /// real <c>OptionsTemplate</c>, with the real settings object behind it - to PNGs in %TEMP% so the
    /// page can be eyeballed without starting N.I.N.A.
    /// <para>
    /// The identity tests say the words are there and in the right order; a picture is the only way to
    /// see whether the page reads as intended: whether the settings lead, whether the three perspectives
    /// stand open between the settings and About, whether the three drawings are legible at 48 DIP, and
    /// whether a wrapped paragraph has become a column three words wide. Those are the failures a wiring
    /// test cannot see.
    /// </para>
    /// <para>
    /// The third picture is the page with About open as well: About is a group like the others now, and
    /// the only way to see the credits, the measurements and the comparison header as a person meets
    /// them at the bottom of the tab is to lay the page out with it open. The fourth picture is the
    /// drawings alone at the specification's large size, and it is not only
    /// for looking at: the test counts the pixels they paint, so a drawing that resolves to nothing -
    /// a theme brush the host does not have, a path string the parser rejected - fails here with a
    /// number rather than showing up as quiet blank space in a screenshot.
    /// </para>
    /// </summary>
    [Explicit("Writes PNGs to %TEMP%; run by hand to eyeball the options page.")]
    [NonParallelizable]
    public class OptionsPageRenderSmoke {
        [Test]
        public void RenderTheOptionsPageAndTheThreeDrawings() {
            var paths = new List<string>();
            var worker = new System.Threading.Thread(() => paths.AddRange(RenderAll()));
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
            worker.Join();

            Assert.That(paths, Has.Count.EqualTo(6));
            foreach (var path in paths) Assert.That(new FileInfo(path).Length, Is.GreaterThan(2000), path);
            TestContext.Progress.WriteLine(string.Join(Environment.NewLine, paths));
        }

        private static IEnumerable<string> RenderAll() {
            // Stand-in theme. Inside N.I.N.A. these come from its own theme dictionaries; without
            // them every DynamicResource on the page resolves to nothing, which on a bare host means
            // black text on transparent and strokes that are not painted at all. The point of the
            // picture is the layout and the drawings, so the host supplies a dark theme in the
            // colours this plugin is seen in - not N.I.N.A.'s real chrome, which a test host cannot have.
            var navy = new SolidColorBrush(Color.FromRgb(0x16, 0x1B, 0x24));
            var ink = new SolidColorBrush(Color.FromRgb(0xE8, 0xEE, 0xF6));
            var muted = new SolidColorBrush(Color.FromRgb(0x9C, 0xAC, 0xC2));
            var line = new SolidColorBrush(Color.FromArgb(0x80, 0x5A, 0x6E, 0x8C));

            var profiles = new Mock<IProfileService>();
            var profile = new Mock<IProfile>();
            profile.SetupGet(p => p.PluginSettings).Returns(new NINA.Profile.PluginSettings());
            var astro = new Mock<IAstrometrySettings>();
            astro.SetupGet(a => a.Latitude).Returns(50.08804);
            astro.SetupGet(a => a.Longitude).Returns(14.42076);
            profile.SetupGet(p => p.AstrometrySettings).Returns(astro.Object);
            profiles.SetupGet(p => p.ActiveProfile).Returns(profile.Object);

            // The real settings object, initialised: the readouts below the site fields and the
            // palette buttons are what a person actually sees, and they only have text in them when
            // the settings have been loaded.
            var settings = new Zakfo.Unphased.Features.settings.PluginSettings(profiles.Object);
            settings.Initialize();

            var dictionary = new Zakfo.Unphased.Features.settings.Resources();
            var key = new Plugin().Name + "_Options";
            var page = (FrameworkElement)((DataTemplate)dictionary[key]).LoadContent();
            page.DataContext = new { Settings = settings };

            foreach (var width in new[] { 860 }) {
                var host = new Grid { Background = navy, Width = width };
                host.Resources["PrimaryBrush"] = ink;
                host.Resources["SecondaryBrush"] = muted;
                host.Resources["BorderBrush"] = line;
                host.Resources["BackgroundBrush"] = navy;
                host.Resources["SecondaryBackgroundBrush"] = new SolidColorBrush(Color.FromRgb(0x22, 0x2A, 0x38));
                host.Children.Add(page);
                host.Measure(new Size(width, double.PositiveInfinity));
                host.Arrange(new Rect(new Point(), host.DesiredSize));
                host.UpdateLayout();
                var slider = (Slider)page.FindName("DeepSkyClearance");
                Assert.That(slider.Value, Is.EqualTo(settings.DeepSkyClearanceArcminutes));
                var clearance = settings.DeepSkyClearanceArcminutes;
                try {
                    foreach (int endpoint in new[] { 1, 300 }) {
                        slider.SetCurrentValue(Slider.ValueProperty, (double)endpoint);
                        slider.GetBindingExpression(Slider.ValueProperty).UpdateSource();
                        Assert.That(settings.DeepSkyClearanceArcminutes, Is.EqualTo(endpoint));
                    }
                } finally {
                    settings.DeepSkyClearanceArcminutes = clearance;
                }
                // The Atlas defaults block is the second live control on the page: these sliders
                // say where Lunar Atlas Reset All comes back to, so they have to write through to
                // the same settings object the panel reads, and not merely display a number.
                var defaultDetail = (Slider)page.FindName("DefaultOverlayDetail");
                double detailWas = settings.AtlasDefaultOverlayDetail;
                try {
                    defaultDetail.SetCurrentValue(Slider.ValueProperty, 0.6);
                    defaultDetail.GetBindingExpression(Slider.ValueProperty).UpdateSource();
                    Assert.That(settings.AtlasDefaultOverlayDetail, Is.EqualTo(0.6),
                        "the slider writes through to the settings the panel reads");
                } finally {
                    settings.AtlasDefaultOverlayDetail = detailWas;
                }
                host.UpdateLayout();

                // First the page exactly as it launches - every group closed - because that is the
                // height a person meets when they open the Options tab.
                int launchHeight = (int)Math.Ceiling(host.ActualHeight);
                TestContext.Progress.WriteLine($"options page as it launches: {width} x {launchHeight} DIP, every group closed");
                yield return Save(host, width, launchHeight, "options-page-at-860");

                // A closed group is never measured, so its text cannot be selected and the place its
                // heading reports is not a place anything was drawn. About is the only prose group left on
                // the page - the feature lists are the manifest's long description now, which N.I.N.A.
                // renders below this template - so it is the group these pictures open.
                var groups = Groups(page).ToList();
                var about = groups.SingleOrDefault(group => (group.Header as string) == "ABOUT");
                Assert.That(about, Is.Not.Null,
                    $"the page has an ABOUT group among {string.Join(", ", groups.Select(g => g.Header))}");
                Assert.That(groups.Any(group => (group.Header as string) == "DESCRIPTION"), Is.False,
                    "and no DESCRIPTION group, because that write-up belongs to the listing");

                var copyable = FindText(page, t => t.Text.StartsWith("Explore the dynamic phases"));
                Assert.That(copyable, Is.Not.Null, "the pillar copy is displayed in a selectable text box");
                copyable.Select(0, "Explore".Length);
                string copied = null;
                DataObject.AddCopyingHandler(copyable, (_, args) => {
                    copied = args.DataObject.GetData(DataFormats.UnicodeText) as string;
                    args.CancelCommand();
                });
                var copy = System.Windows.Input.ApplicationCommands.Copy;
                Assert.That(copy.CanExecute(null, copyable), Is.True);
                copy.Execute(null, copyable);
                Assert.That(copied, Is.EqualTo("Explore"));
                copyable.Select(0, 0);
                host.UpdateLayout();
                double height = Math.Ceiling(host.ActualHeight);
                TestContext.Progress.WriteLine(
                    $"options page laid out at {width} x {height} DIP with the pillars standing open");

                // The three perspectives on their own: the part of the tab only the page can draw, at the
                // size it is read at. It sits below the settings now, so this band is cut where the heading
                // actually is rather than from the top of the page, which would show latitude boxes instead.
                var heading = FindText(page, t => t.Text != null && t.Text.StartsWith("Three perspectives"));
                Assert.That(heading, Is.Not.Null, "the pillars heading is on the page");
                int top = (int)Math.Floor(heading.TransformToVisual(host).Transform(new Point(0, 0)).Y);
                int band = Math.Min((int)height - top, 520);
                TestContext.Progress.WriteLine($"pillar band from y={top} for {band} DIP");
                yield return SaveBand(host, width, (int)height, top, band, "options-page-pillars-at-860");
                var maps = (StackPanel)page.FindName("PreparedAtlasMaps");
                int mapsTop = (int)Math.Floor(maps.TransformToVisual(host).Transform(new Point()).Y);
                yield return SaveBand(host, width, (int)height, mapsTop, (int)Math.Ceiling(maps.ActualHeight),
                    "options-page-atlas-caches");

                // The page's last section, opened. About is a group like the ones above it now, so its
                // credits, its measurements and the comparison header nested inside it only appear once
                // it is expanded - and where it starts is the point of the picture, because it has to
                // sit below everything else the page says about itself.
                about.IsExpanded = true;
                host.UpdateLayout();
                int open = (int)Math.Ceiling(host.ActualHeight);
                int aboutTop = (int)Math.Floor(about.TransformToVisual(host).Transform(new Point(0, 0)).Y);
                int aboutBand = Math.Min(open - aboutTop, 900);
                TestContext.Progress.WriteLine(
                    $"options page laid out at {width} x {open} DIP with About open; about section from y={aboutTop} for {aboutBand} DIP");
                yield return SaveBand(host, width, open, aboutTop, aboutBand, "options-page-about-at-860");

                var sources = (Expander)page.FindName("SourceCredits");
                Assert.That(sources.IsExpanded, Is.False);
                sources.IsExpanded = true;
                host.UpdateLayout();
                int expanded = (int)Math.Ceiling(host.ActualHeight);
                Assert.That(expanded, Is.GreaterThan(open));
                yield return SaveBand(host, width, expanded, aboutTop, expanded - aboutTop, "options-page-credits-at-860");
                sources.IsExpanded = false;
                host.UpdateLayout();
                Assert.That((int)Math.Ceiling(host.ActualHeight), Is.EqualTo(open));
            }

            // The drawings at the specification's large size, 64 DIP, taken from the markup itself
            // rather than redrawn here - so what is measured is what the page draws.
            yield return RenderDrawings(ink, navy);
        }

        /// <summary>
        /// Pull each <c>Viewbox</c> out of the page's own markup, show it at 64 DIP, and count the
        /// pixels it paints. A stroke that resolves to nothing paints nothing, and that is exactly the
        /// mistake this catches.
        /// </summary>
        private static string RenderDrawings(SolidColorBrush ink, SolidColorBrush navy) {
            var xaml = File.ReadAllText(OptionsPageXaml());
            var blocks = System.Text.RegularExpressions.Regex.Matches(xaml, "<Viewbox.*?</Viewbox>",
                    System.Text.RegularExpressions.RegexOptions.Singleline)
                .Cast<System.Text.RegularExpressions.Match>()
                .Select(m => m.Value)
                .ToList();
            Assert.That(blocks, Has.Count.EqualTo(3), "one drawing per pillar, in the order the page shows them");

            var host = new Canvas { Width = 260, Height = 96, Background = navy };
            // Isolated Viewboxes have no PluginContrast ancestor to provide this brush.
            host.Resources["PluginText"] = ink;

            int x = 14;
            foreach (var block in blocks) {
                // A Border has a content property, so the fragment parses with the Viewbox as its
                // child; the Viewbox itself is what the page draws, unchanged.
                var box = (Border)XamlReader.Parse(
                    "<Border xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">"
                    + block + "</Border>");
                var icon = (Viewbox)box.Child;
                // Detach it from the throwaway Border, or WPF refuses to parent it twice.
                box.Child = null;
                icon.Width = 64;
                icon.Height = 64;
                Canvas.SetLeft(icon, x);
                Canvas.SetTop(icon, 16);
                host.Children.Add(icon);
                x += 82;
            }

            host.Measure(new Size(260, 96));
            host.Arrange(new Rect(0, 0, 260, 96));
            host.UpdateLayout();

            var path = Save(host, 260, 96, "pillar-icons-at-64");

            // Count what the strokes actually painted, against the background colour.
            var rtb = new RenderTargetBitmap(260, 96, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(host);
            var pixels = new byte[260 * 96 * 4];
            rtb.CopyPixels(pixels, 260 * 4, 0);
            int painted = 0;
            for (int i = 0; i < pixels.Length; i += 4) {
                // Pbgra32: blue first, then green, then red.
                if (Math.Abs(pixels[i] - navy.Color.B) > 24
                    || Math.Abs(pixels[i + 1] - navy.Color.G) > 24
                    || Math.Abs(pixels[i + 2] - navy.Color.R) > 24) painted++;
            }
            TestContext.Progress.WriteLine($"the three drawings painted {painted} pixels at 64 DIP (260 x 96 frame)");
            Assert.That(painted, Is.GreaterThan(1200),
                "the strokes painted nothing: a theme brush that does not resolve, or geometry the parser rejected");
            return path;
        }

        private static string Save(FrameworkElement host, int width, int height, string name) {
            var path = Path.Combine(Path.GetTempPath(), name + ".png");
            var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(host);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using (var stream = File.Create(path)) encoder.Save(stream);
            return path;
        }

        /// <summary>Render the whole page, then keep only the rows between <paramref name="top"/> and
        /// <paramref name="band"/> - so a block in the middle of a long page can be looked at close up.</summary>
        private static string SaveBand(FrameworkElement host, int width, int height, int top, int band, string name) {
            var path = Path.Combine(Path.GetTempPath(), name + ".png");
            var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(host);
            var crop = new CroppedBitmap(rtb, new Int32Rect(0, top, width, band));
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(crop));
            using (var stream = File.Create(path)) encoder.Save(stream);
            return path;
        }

        /// <summary>Depth-first search of the laid-out page for the first text block matching
        /// <paramref name="match"/>, so the picture can be cut relative to something on the page
        /// instead of relative to a guessed pixel offset.</summary>
        /// <summary>The collapsible groups on the page, in reading order, so the picture can be taken
        /// of the page open the way the test means to look at it.</summary>
        private static IEnumerable<Zakfo.Unphased.Features.planner.ControlGroup> Groups(DependencyObject node) {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is Zakfo.Unphased.Features.planner.ControlGroup group) yield return group;
                foreach (var nested in Groups(child)) yield return nested;
            }
        }

        private static TextBox FindText(DependencyObject node, Func<TextBox, bool> match) {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is TextBox { IsReadOnly: true } box && match(box)) return box;
                var found = FindText(child, match);
                if (found != null) return found;
            }
            return null;
        }

        private static string OptionsPageXaml() {
            foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() }) {
                var dir = new DirectoryInfo(start);
                for (int hop = 0; dir != null && hop < 10; hop++, dir = dir.Parent) {
                    var candidate = Path.Combine(
                        dir.FullName, "src", "UnphasedNina", "Features", "settings", "Resources.xaml");
                    if (File.Exists(candidate)) return candidate;
                }
            }
            Assert.Fail("the page's own markup was not found beside this test binary");
            return null;
        }
    }
}
