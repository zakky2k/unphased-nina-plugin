// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ShapePath = System.Windows.Shapes.Path;

namespace Zakfo.Unphased.Tests.Features.settings {
    /// <summary>
    /// The three pillars are how this plugin describes itself, and they are meant to be the
    /// same three on every surface: the plugin's own page in N.I.N.A., the store listing built
    /// from <c>Plugin.props</c>, the README, and whatever documentation comes later.
    /// <para>
    /// Nothing here checks that a person likes the wording. What it checks is the thing that
    /// quietly drifts without a test: the README uses the same feature names and drawings, the page
    /// leads with its settings, stands its three perspectives open below them, and closes with one
    /// ABOUT group. The description prose is split along one line: the listing carries the write-up,
    /// because N.I.N.A. draws the manifest's long description under a heading of its own at the end of the
    /// same tab and in full on the store page, while the page carries what needs a page - the settings, and
    /// the three perspectives with their drawings, which follow the palette. The page has no DESCRIPTION
    /// group, so nothing on that tab is read twice.
    /// N.I.N.A. owns the strip above its
    /// own <em>Options</em> caption and a plugin template
    /// cannot reach above it, so the manifest description is the one opening line that sits there -
    /// and that the three drawings are the same drawings in WPF and in the
    /// <c>assets/pillars/*.svg</c> the README links. Wording drift is invisible - nobody notices the
    /// day the panel starts calling the Moon section something else - so it is pinned here rather
    /// than left to discipline.
    /// </para>
    /// <para>
    /// The drawings are checked against the agreed specification: a 64 x 64 canvas, stroke width
    /// 2, rounded caps and joins, displayed at 48 DIP, drawn with the theme's own foreground so
    /// they follow whatever palette N.I.N.A. is using, and drawn from geometry rather than a font
    /// glyph, an embedded image or a third-party icon package.
    /// </para>
    /// </summary>
    [NonParallelizable, Apartment(ApartmentState.STA)]
    public class PillarIdentityTests {
        /// <summary>The slogan round 12 put in the manifest line. Round 13 retired it: the one line a
        /// plugin can place above N.I.N.A.'s Options caption now says what the plugin does.</summary>
        private const string RetiredTagline = "Visualise the night. Plan your imaging.";

        /// <summary>The title the plugin carried until 0.10.2.1. The rename moved the store page title, the
        /// entry in N.I.N.A.'s plugin list and the folder it loads from, while the GUID, the assembly name and
        /// the Night Planner view all stayed - which is exactly the line these guards keep visible.</summary>
        private const string RetiredTitle = "Unphased Night Planner";

        /// <summary>The plugin's opening sentence. Since round 13 it lives in the manifest, where
        /// N.I.N.A. draws it in italic above its own Options caption, and is deliberately not
        /// repeated at the top of our options page.</summary>
        private const string Lede =
            "Preview the Moon and planets relative to your horizon.";
        private const string PillarsHeading = "Three perspectives. One view of the night.";

        /// <summary>The lines that open the plugin's write-up, in order: a markdown title, one line saying
        /// what it is, then one bullet per view. They are the listing's, not the page's: N.I.N.A. draws the
        /// manifest's long description under a Description heading of its own, below our template on the
        /// plugin's settings tab and in full on the store page. Round 15 emptied that block and put these
        /// sentences in a collapsible group on the page instead; round 16 reversed that, because a block that
        /// cannot be collapsed, moved or removed is the right home for prose that is read once, and the page
        /// then has no copy of it to keep in step. Held as separate lines rather than one string, because the
        /// write-up carries the line endings of the file it is stored in.</summary>
        private static readonly string[] WhatThePluginIs = {
            "# Unphased Nights",
            "A dockable Imaging panel for N.I.N.A.",
            "- Night Planner shows when your target clears the horizon and how much darkness remains before moonrise.",
            "- View from Earth shows the tilt of a crescent or the orientation of a planet relative to your horizon.",
            "- The native Orrery lets you follow planets, moons and spacecraft through time.",
        };
        private const string WhatItPutsInOneChart =
            "Compare twilight, solar and lunar altitude, and Moon phase on one chart to find an imaging window.";

        /// <summary>The pillar copy, in the order the page shows it. This is the one place these
        /// sentences are written in this repository; everything else is asserted against it.</summary>
        private static readonly (string Title, string Body, string Tagline, string Svg)[] Pillars = {
            // The order is a decision, not an accident: the Moon is what decides whether a night is
            // worth setting up for, so it leads. Round 13 put it first and renamed two of the three.
            (
                "Lunar and planetary phases",
                "Explore the dynamic phases of the Moon, Mercury and Venus alongside their altitude curves. Check when the Moon, planets and deep-sky targets clear your horizon and find moonless imaging windows. In the Orrery, follow the moons of Jupiter and Saturn as their shadows cross each planet. Choose View from Earth to zoom in and see how a disc or crescent tilts relative to your horizon. Import optional image packs for more surface detail from space agency maps.",
                "Understand the Moon and inner planets.",
                "lunar-phases.svg"),
            (
                "Astronomical darkness",
                "Visualise the transition from daylight through civil, nautical and astronomical twilight into astronomical darkness. Easily identify when darkness begins, when it ends and how much dark imaging time is available throughout each night.",
                "Understand the darkness.",
                "astronomical-darkness.svg"),
            (
                "Multi-night visualisation",
                "Look beyond tonight and explore how astronomical darkness and the Moon evolve across consecutive nights. Compare upcoming nights and identify favourable windows for future astrophotography sessions.",
                "Plan the nights ahead.",
                "multi-night-visualisation.svg"),
        };

        /// <summary>The words the settings half of the page uses, from the design: what each control
        /// is called is part of the identity as much as the pillars are, and the panel's compact
        /// palette buttons point at these names in their tooltips.</summary>
        private static readonly string[] RequiredControlWords = {
            "Observatory location",
            "Apply location",
            "Use N.I.N.A. profile location",
            "Display palette",
            "N.I.N.A. theme",
            "Night vision",
            "High contrast",
            "Custom chart colours",
            "Solar altitude",
            "Lunar altitude",
            "Horizon",
            "Restore default colours",
            // "Night Planner" and "Lunar Atlas" standing alone as names used to be the bold headings of the
            // page's DESCRIPTION group. That group is gone and those two headings are the listing's instead,
            // so the listing test checks them there; on the page each view's settings sit under NIGHT PLANNER
            // DEFAULTS and LUNAR ATLAS DEFAULTS, and the two names appear inside the pillar copy.
            // Keep the development and data credits visible in About.
            "Development status",
            "Lunar Atlas / Body Viewer data sources",
            "Benchmark",
        };

        /// <summary>The words this page used before the identity pass. They are not wrong, but two
        /// names for one thing is: the panel and the listing both say "Night vision", so a page
        /// saying "Panel night mode" would leave a person hunting for the setting they were told about.</summary>
        private static readonly string[] RetiredWords = {
            "Apply site",
            "Use this profile's site",
            "Panel night mode",
            "Chart palette",
            "Sun path",
            "Moon path",
            "Reset colours to defaults",
            // Round 13 renamed these two pillars; the old titles must not come back on any surface.
            "Lunar conditions",
            "Multi-night planning",
            // Round 13 moved the plugin's opening sentence into the manifest line above N.I.N.A.'s
            // Options caption and retired the slogan it used to quote.
            RetiredTagline,
            Lede,
            // Round 15 made About a group with its own header at the end of the page, so the page names
            // it once. A heading repeating that name inside the group is the duplicate this keeps out.
            $"About {RetiredTitle}",
            "Performance and testing",
        };

        [Test]
        public void ThePillarsStandOnTheOpenPageAndAboutClosesThePage() {
            var flat = Flatten(OptionsPage());

            var seen = Texts(flat).ToList();
            Assert.Multiple(() => {
                Assert.That(seen, Does.Contain(PillarsHeading), "the pillars get their own heading");
                foreach (var pillar in Pillars) {
                    Assert.That(seen, Does.Contain(pillar.Title), $"pillar title: {pillar.Title}");
                    Assert.That(seen, Does.Contain(pillar.Body), $"pillar body: {pillar.Title}");
                    Assert.That(seen, Does.Contain(pillar.Tagline), $"pillar tagline: {pillar.Title}");
                }
            });

            // Order is the actual design decision, not decoration. N.I.N.A. draws the plugin's name,
            // author, version, featured image and manifest description above its own "Options"
            // caption, and a plugin template cannot reach above that caption - so whatever the caption
            // hands us has to start with the real settings. The three perspectives then stand open on
            // the page itself, below the settings: they answer "what is this for",
            // and a closed group would hide the answer. What the page shows in prose is only the part that
            // needs a page, because the drawings follow whatever palette N.I.N.A. is using; the paragraphs
            // and the feature lists live in the manifest's long description, which N.I.N.A. draws under a
            // heading of its own below this template and again, in full, on the store page. The page ends
            // with one ABOUT group covering development and lunar data sources.
            int heading = IndexOfText(flat, PillarsHeading);
            int firstSettingHeading = IndexOfText(flat, "Observatory location");
            int firstOptionButton = IndexOf(flat, b => b is Button { Content: TextBlock });
            var description = GroupNamed(flat, "DESCRIPTION");
            var about = GroupNamed(flat, "ABOUT");
            int aboutStart = about == null ? -1 : flat.IndexOf(about);
            int aboutEnd = about == null ? -1 : SubtreeEnd(flat, about);
            Assert.Multiple(() => {
                Assert.That(firstSettingHeading, Is.GreaterThanOrEqualTo(0), "the settings lead the page");
                Assert.That(firstOptionButton, Is.GreaterThanOrEqualTo(0), "a real control is on the page");
                Assert.That(firstOptionButton, Is.LessThan(heading), "a real control comes before the pillars");
                Assert.That(heading, Is.GreaterThan(firstSettingHeading), "the pillars come after the settings");
                Assert.That(description, Is.Null,
                    "the write-up belongs to the listing, so the page has no description group to read twice");
                Assert.That(aboutStart, Is.GreaterThanOrEqualTo(0), "About is a collapsible group of its own");
                Assert.That(heading, Is.LessThan(aboutStart),
                    "the pillars stand on the open page, above About rather than inside it");
                Assert.That(aboutEnd, Is.EqualTo(flat.Count - 1), "About is the last section on the page");
                foreach (var pillar in Pillars) {
                    Assert.That(IndexOfText(flat, pillar.Title), Is.GreaterThan(heading),
                        $"{pillar.Title} is read after the pillars heading");
                    Assert.That(IndexOfText(flat, pillar.Title), Is.LessThan(aboutStart),
                        $"{pillar.Title} stays outside the About group");
                }
                // And in the order the array above lists them, because that array is also what the
                // README and the store listing are checked against - a page that silently reorders
                // the pillars now has to say so here.
                for (int i = 1; i < Pillars.Length; i++) {
                    Assert.That(IndexOfText(flat, Pillars[i].Title),
                        Is.GreaterThan(IndexOfText(flat, Pillars[i - 1].Title)),
                        $"{Pillars[i].Title} is read after {Pillars[i - 1].Title}");
                }
            });
        }

        [Test]
        public void EachPillarHasItsOwnDrawingAtTheAgreedDisplaySize() {
            var flat = Flatten(OptionsPage());
            var icons = flat.OfType<Viewbox>().ToList();

            Assert.That(icons, Has.Count.EqualTo(Pillars.Length), "one drawing per pillar");
            foreach (var icon in icons) {
                Assert.Multiple(() => {
                    // 48 DIP is the standard display size from the specification; the canvas behind
                    // it is 64 units, which is why the stroke stays 2 units and still lands at
                    // 1.5 device pixels wide on a 96 DPI screen.
                    Assert.That(icon.Width, Is.EqualTo(48.0), "the drawing is shown at 48 DIP");
                    Assert.That(icon.Height, Is.EqualTo(48.0));
                    var canvas = icon.Child as Canvas;
                    Assert.That(canvas, Is.Not.Null, "the drawing is a canvas of geometry, not an image or a glyph");
                    Assert.That(canvas.Width, Is.EqualTo(64.0), "64 unit canvas");
                    Assert.That(canvas.Height, Is.EqualTo(64.0));
                    Assert.That(canvas.Children.OfType<ShapePath>().Count(), Is.InRange(3, 4), "three or four strokes tell the story");
                });
            }
        }

        [Test]
        public void EveryStrokeIsTwoUnitsWithRoundedCapsAndJoins() {
            var paths = Flatten(OptionsPage()).OfType<Viewbox>()
                .SelectMany(icon => ((Canvas)icon.Child).Children.OfType<ShapePath>()).ToList();
            Assert.That(paths, Has.Count.EqualTo(11), "four strokes for darkness, four for the Moon, three for the calendar");

            foreach (var path in paths) {
                Assert.Multiple(() => {
                    Assert.That(path.Data, Is.Not.Null);
                    Assert.That(path.Data.IsEmpty, Is.False, "every drawing is path geometry held in the plugin, not an asset load");
                    Assert.That(path.StrokeThickness, Is.EqualTo(2.0), "stroke width 2 units, as specified");
                    Assert.That(path.StrokeStartLineCap, Is.EqualTo(PenLineCap.Round));
                    Assert.That(path.StrokeEndLineCap, Is.EqualTo(PenLineCap.Round));
                    Assert.That(path.StrokeLineJoin, Is.EqualTo(PenLineJoin.Round));
                    Assert.That(path.Fill, Is.Null, "line art, so nothing is filled in");
                });
            }
        }

        /// <summary>
        /// The drawings have to follow the palette the host is using - that is the night-vision
        /// requirement in the specification - which in WPF means the stroke is a theme resource,
        /// never a literal colour. A bare test host has no theme, so the resolved brush is null
        /// here; what can be checked honestly is what the markup asks for, hence reading the file.
        /// </summary>
        [Test]
        public void TheDrawingsAskForTheThemeForegroundAndNeverALiteralColour() {
            var xaml = File.ReadAllText(OptionsPageXaml());

            var strokes = Regex.Matches(xaml, "Stroke=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
            Assert.That(strokes, Has.Count.EqualTo(11), "every stroke declares its colour the same way");
            Assert.That(strokes, Is.All.EqualTo("{DynamicResource PluginText}"),
                "the drawings inherit the active theme foreground, so a night palette recolours them");

            // Nothing that could quietly turn into an icon font or a bundled picture later.
            var borrowed = new[] { "FontAwesome", "MaterialDesign", "Segoe MDL2", "Segoe Icons", "Fluent Icons" }
                .Where(name => xaml.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();
            Assert.Multiple(() => {
                Assert.That(xaml, Does.Not.Contain("<Image"), "no raster icon on this page");
                Assert.That(xaml, Does.Not.Contain("pack://"), "no packaged image on this page");
                Assert.That(borrowed, Is.Empty,
                    "the drawings are ours, drawn from geometry, with no icon package and no licence to audit");
            });
        }

        /// <summary>
        /// The README and any later documentation link the SVGs under <c>assets/pillars/</c>, so the
        /// pictures on the plugin's page and the pictures outside N.I.N.A. are the same pictures.
        /// One geometry, two renderings - and a test so that editing one of them without the other
        /// is a failure rather than a slow drift nobody notices.
        /// </summary>
        [Test]
        public void TheSvgDrawingsOutsideTheApplicationAreTheSameDrawings() {
            var root = RepositoryRoot();
            Assert.That(root, Is.Not.Null, "this test needs the checkout, not only the test binary");

            var xaml = File.ReadAllText(OptionsPageXaml());
            var blocks = Regex.Matches(xaml, "<Viewbox.*?</Viewbox>", RegexOptions.Singleline)
                .Select(m => GeometryIn(m.Value, "Data=\"([^\"]+)\""))
                .ToList();
            Assert.That(blocks, Has.Count.EqualTo(Pillars.Length), "one Viewbox per pillar, in the order the page shows them");

            foreach (var (pillar, block) in Pillars.Zip(blocks)) {
                var svgPath = Path.Combine(root, "assets", "pillars", pillar.Svg);
                Assert.That(File.Exists(svgPath), Is.True, $"the README links {pillar.Svg}");
                var svg = File.ReadAllText(svgPath);

                Assert.Multiple(() => {
                    Assert.That(GeometryIn(svg, "d=\"([^\"]+)\""), Is.EquivalentTo(block),
                        $"{pillar.Svg} and the drawing on the page must be the same geometry");
                    Assert.That(svg, Does.Contain("viewBox=\"0 0 64 64\""), "same 64 unit canvas");
                    Assert.That(svg, Does.Contain("stroke-width=\"2\""), "same 2 unit stroke");
                    Assert.That(svg, Does.Contain("stroke-linecap=\"round\""));
                    Assert.That(svg, Does.Contain("stroke-linejoin=\"round\""));
                    Assert.That(svg, Does.Contain("stroke=\"#757B85\""),
                        "standalone SVGs need a visible colour on both GitHub themes");
                });
            }
        }

        [Test]
        public void TheReadmeUsesTheSameFeatureNamesAndDrawings() {
            var root = RepositoryRoot();
            if (root == null) {
                Assert.Ignore("the README is not beside this test binary, so there is nothing to compare");
            }

            var readme = File.ReadAllText(Path.Combine(root, "README.md"));
            Assert.Multiple(() => {
                Assert.That(readme, Does.Not.Contain(RetiredTagline), "the retired slogan stays off the README");
                foreach (var pillar in Pillars) {
                    Assert.That(readme, Does.Contain($"### {pillar.Title}"), $"README pillar title: {pillar.Title}");
                    Assert.That(readme, Does.Contain(pillar.Tagline), $"README pillar tagline: {pillar.Title}");
                    Assert.That(readme, Does.Contain($"assets/pillars/{pillar.Svg}"), $"README shows the pillar drawing: {pillar.Svg}");
                }
            });
        }

        [Test]
        public void TheListingCarriesTheWriteUpAndThePageDoesNotRepeatIt() {
            var descriptions = new Plugin().Descriptions;

            Assert.Multiple(() => {
                const string tagline = "Find the right time for your target, even when your target is the Moon.";
                Assert.That(AllWords(OptionsPage()), Does.Contain(tagline));
                const string orrery = "Explore 14 worlds offline in Atlas, or follow moons and spacecraft in the native Orrery.";
                Assert.That(descriptions.ShortDescription, Is.EqualTo($"{tagline} {Lede} {orrery}"));
                Assert.That(descriptions.ShortDescription.Length, Is.LessThanOrEqualTo(256));

                // The long description is the write-up, in markdown: N.I.N.A. renders it with the markdown
                // viewer it ships, under its own Description heading on the plugin's settings tab and in
                // full as the body of the store page. It cannot be collapsed, moved or removed there, so it
                // is where the prose a person reads once lives, and the page has no copy of it. The schema
                // caps it at 10,000 characters.
                var listing = descriptions.LongDescription ?? string.Empty;
                Assert.That(listing, Is.Not.Empty, "the plugin's write-up is the listing's, not the page's");
                Assert.That(listing.Length, Is.LessThanOrEqualTo(10000), "and stays inside what the schema allows");
                foreach (var line in WhatThePluginIs) {
                    Assert.That(listing, Does.Contain(line), "the listing says what the plugin is");
                }
                Assert.That(listing, Does.Contain(WhatItPutsInOneChart), "and what it draws in one chart");
                Assert.That(listing, Does.Contain("Choose a date in Night Planner"),
                    "and how the two views are switched between");
                // Of all the plugin's strings this is the one kept to 7-bit ASCII, because it is the one
                // that leaves the assembly: MSBuild copies it into the manifest, the release build publishes
                // it as a GitHub asset, and somebody else's repository reviews it as a diff before N.I.N.A.
                // downloads it back. A curly apostrophe survives that only while every hop agrees on UTF-8.
                Assert.That(listing.All(c => c < 128), Is.True,
                    "and no character in it relies on the encoding being guessed correctly");

                // Headings rather than bold lines, because this is markdown: they are what makes the same
                // text readable as distinct sections on the store page and on the tab.
                foreach (var heading in new[] {
                    "## Night Planner", "## Orrery", "## Planetary Viewer", "### Lunar Atlas",
                    "## Display and customisation", "## Image credits",
                    "## Observatory location", "## Astronomical calculations", "## Dock size",
                }) {
                    Assert.That(listing, Does.Contain(heading), $"the write-up has the section '{heading}'");
                }
                // Check the reviewed sections individually so a lost entry cannot be hidden by another list.
                foreach (var (section, count) in new[] {
                    ("# Unphased Nights", 3), ("## Night Planner", 3), ("## Orrery", 4),
                    ("## Planetary Viewer", 4), ("### Lunar Atlas", 4), ("## Display and customisation", 5),
                    ("## Observatory location", 2), ("## Astronomical calculations", 2)
                }) {
                    var bullets = listing.Split('\n').SkipWhile(l => l.TrimEnd() != section)
                        .Skip(1).TakeWhile(l => !l.StartsWith("#")).Count(l => l.StartsWith("- "));
                    Assert.That(bullets, Is.EqualTo(count), section);
                }
                Assert.That(listing, Does.Contain("Solar System Scope").And.Contain("CC BY 4.0")
                    .And.Contain("SOURCES.md").And.Not.Contain("NOTE:"));
                // The write-up has to name the plugin the way its own header does: N.I.N.A. draws the
                // assembly title above its Options caption and as the store page title, so the text below
                // it calling the plugin by its retired name is the drift this catches.
                Assert.That(listing, Does.Not.Contain(RetiredTitle), "and the write-up uses the current title");
                // The write-up opens with the plugin's name as a markdown title, which repeats what N.I.N.A.
                // already draws above it - so the guard is that it repeats the current one, not a remembered one.
                Assert.That(listing, Does.Contain("# " + new Plugin().Name), "headed with the manifest title");

                // And none of it came back to the page. Round 15 emptied the listing precisely because the
                // same words were being read twice on one tab, once in a group that closed and once in a
                // block that could not; round 16 solved it the other way round, so the duplication has to
                // stay out in whichever direction the text moves.
                var words = AllWords(OptionsPage());
                foreach (var line in WhatThePluginIs) {
                    Assert.That(words, Does.Not.Contain(line), "the page does not repeat the opening");
                }
                Assert.That(words, Does.Not.Contain(WhatItPutsInOneChart), "nor the one-chart paragraph");
                Assert.That(words, Has.None.StartsWith("- "), "the page keeps no feature list of its own");
            });
        }

        [Test]
        public void IndividualPacksAndBundleOpenTheirRespectiveReleases() {
            const string releases = "https://github.com/zakky2k/unphased-plugin-caches/releases/tag/";
            var links = Flatten(OptionsPage()).OfType<TextBlock>()
                .SelectMany(block => block.Inlines.OfType<System.Windows.Documents.Hyperlink>())
                .ToArray();
            string Target(string caption) => links.Single(link =>
                new System.Windows.Documents.TextRange(link.ContentStart, link.ContentEnd).Text == caption).NavigateUri.AbsoluteUri;
            Assert.That(Target("download individual image packs"), Is.EqualTo(releases + "golden-samples-v1.0.0.0"));
            Assert.That(Target("download the Image Cache bundle"), Is.EqualTo(releases + "golden-samples-bundle-v1.0.0.0"));
        }

        [Test]
        public void AboutKeepsPlanetaryAndLunarCreditsTogetherBehindOneDisclosure() {
            var page = OptionsPage();
            var compatibility = Texts(Flatten(page)).Single(text => text.StartsWith("Requires N.I.N.A."));
            Assert.That(new Plugin().Descriptions.LongDescription, Does.Contain(compatibility));
            var credits = (Expander)page.FindName("SourceCredits");
            Assert.That(credits.IsExpanded, Is.False);
            credits.IsExpanded = true;
            page.UpdateLayout();
            var blocks = ((StackPanel)credits.Content).Children.OfType<TextBlock>().ToArray();
            Assert.That(blocks.Select(block => block.Text), Does.Contain("Planetary maps and Orrery").And.Contain("Lunar maps and features"));
            var links = blocks.SelectMany(block => block.Inlines.OfType<System.Windows.Documents.Hyperlink>())
                .Select(link => link.NavigateUri).ToArray();
            Assert.That(links.All(uri => uri.IsAbsoluteUri && uri.Scheme == "https"), Is.True);
            foreach (var source in new[] { "solarsystemscope.com", "creativecommons.org", "maps.jpl.nasa.gov",
                "astrogeology.usgs.gov", "planetarynames.wr.usgs.gov", "svs.gsfc.nasa.gov", "darts.isas.jaxa.jp" })
                Assert.That(links.Any(uri => uri.Host == source || uri.Host == "www." + source), Is.True, source);
            Assert.That(links.Any(uri => uri.AbsolutePath.EndsWith("/SOURCES.md")), Is.True);
        }

        [Test]
        public void TheSettingsAreCalledWhatTheRestOfThePluginCallsThem() {
            var words = AllWords(OptionsPage());

            Assert.Multiple(() => {
                foreach (var required in RequiredControlWords) {
                    Assert.That(words, Does.Contain(required), $"the page names its controls '{required}'");
                }
                foreach (var retired in RetiredWords) {
                    Assert.That(words, Does.Not.Contain(retired), $"'{retired}' is retired - one name per thing, everywhere");
                }
            });
        }

        /// <summary>The options page, loaded the way N.I.N.A. loads it and laid out, so the visual
        /// tree is real: the template is keyed by the manifest name and there is no application
        /// theme behind it, which is also why the markup cannot rely on implicit styles.</summary>
        private static FrameworkElement OptionsPage() {
            var dictionary = new Zakfo.Unphased.Features.settings.Resources();
            var key = new Plugin().Name + "_Options";
            Assert.That(dictionary.Contains(key), Is.True, $"the options template is keyed '{key}'");

            var root = (FrameworkElement)((DataTemplate)dictionary[key]).LoadContent();

            // Every group on this page launches closed, and a closed body is never measured, so its
            // content is not in the visual tree at all yet. The words, the drawings and their order
            // are properties of the page's content, not of the state it happens to open in - the
            // launch state is CompositionTests' business - so the groups are opened here and the
            // whole page becomes walkable. Repeat layout after opening the groups.
            var opened = new HashSet<Zakfo.Unphased.Features.planner.ControlGroup>();
            for (int pass = 0; pass < 4; pass++) {
                OpenGroups(root, opened);
                root.Measure(new Size(900, 1600));
                root.Arrange(new Rect(0, 0, 900, 1600));
                root.UpdateLayout();
            }
            Assert.That(opened.Select(group => group.Header?.ToString()), Is.EquivalentTo(new[] {
                "DATE AND TIME DISPLAY", "NIGHT PLANNER DEFAULTS", "LUNAR ATLAS DEFAULTS", "ABOUT"
            }));

            root.Measure(new Size(900, 1600));
            root.Arrange(new Rect(0, 0, 900, 1600));
            root.UpdateLayout();
            return root;
        }

        /// <summary>Mark every <c>ControlGroup</c> under <paramref name="node"/> expanded, nested or
        /// not, and remember each one. A group only puts its body into the visual tree once that body
        /// has been measured, so a group inside a group appears to the walk after the layout that
        /// follows - which is why the caller repeats this rather than expecting one pass to find all
        /// five.</summary>
        private static void OpenGroups(
            DependencyObject node, HashSet<Zakfo.Unphased.Features.planner.ControlGroup> opened) {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is Zakfo.Unphased.Features.planner.ControlGroup group) {
                    group.IsExpanded = true;
                    opened.Add(group);
                }
                OpenGroups(child, opened);
            }
        }

        private static string OptionsPageXaml() {
            var root = RepositoryRoot();
            Assert.That(root, Is.Not.Null, "this test reads the markup, so it needs the checkout");
            var path = Path.Combine(
                root, "src", "UnphasedNina", "Features", "settings", "Resources.xaml");
            Assert.That(File.Exists(path), Is.True, path);
            return path;
        }

        private static List<string> GeometryIn(string text, string pattern) =>
            Regex.Matches(text, pattern).Select(m => m.Groups[1].Value.Trim()).ToList();

        /// <summary>Depth-first, in the order the markup declares things, which is the order a
        /// person reads the page top to bottom. Deliberately recursive rather than a queue: a queue
        /// walks a level at a time, and the ordering this file asserts is the reading order.</summary>
        private static List<DependencyObject> Flatten(FrameworkElement root) {
            var all = new List<DependencyObject>();
            AddTree(root, all);
            return all;
        }

        private static void AddTree(DependencyObject node, List<DependencyObject> all) {
            all.Add(node);
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) {
                AddTree(VisualTreeHelper.GetChild(node, i), all);
            }
        }

        /// <summary>The collapsible group on the page with this header, or null. There is exactly one
        /// per header because two groups with the same name on one page would be a bug, not a layout.</summary>
        private static Zakfo.Unphased.Features.planner.ControlGroup GroupNamed(
            List<DependencyObject> flat, string header) =>
            flat.OfType<Zakfo.Unphased.Features.planner.ControlGroup>()
                .SingleOrDefault(group => (group.Header as string) == header);

        /// <summary>The last position in a depth-first <see cref="Flatten"/> still belonging to
        /// <paramref name="node"/>. A depth-first walk puts a whole subtree in one contiguous run, so
        /// that index shows where the group ends on the page.</summary>
        private static int SubtreeEnd(List<DependencyObject> flat, DependencyObject node) {
            int end = flat.IndexOf(node);
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) {
                end = Math.Max(end, SubtreeEnd(flat, VisualTreeHelper.GetChild(node, i)));
            }
            return end;
        }

        private static IEnumerable<string> Texts(IEnumerable<DependencyObject> flat) =>
            flat.OfType<TextBox>().Where(t => t.IsReadOnly)
                .Select(t => (t.Text ?? string.Empty).Trim())
                .Where(t => t.Length > 0);

        /// <summary>Every word-ish string the page shows: static text plus the content of the
        /// buttons, which is where the naming either matches the rest of the plugin or does not.</summary>
        private static List<string> AllWords(FrameworkElement root) {
            var flat = Flatten(root);
            var words = Texts(flat).ToList();
            words.AddRange(flat.OfType<Button>()
                .Select(b => b.Content)
                .OfType<TextBlock>()
                .Select(label => label.Text));
            return words;
        }

        private static int IndexOfText(List<DependencyObject> flat, string text) {
            for (int i = 0; i < flat.Count; i++) {
                if (flat[i] is TextBox { IsReadOnly: true } field && (field.Text ?? string.Empty).Trim() == text) return i;
            }
            return -1;
        }

        private static int IndexOf(List<DependencyObject> flat, Func<DependencyObject, bool> match) {
            for (int i = 0; i < flat.Count; i++) {
                if (match(flat[i])) return i;
            }
            return -1;
        }

        /// <summary>Same walk as <see cref="LicenceHeaderTests"/>: this test reads files from the
        /// checkout rather than trusting the build output, which is what makes the copy comparison
        /// mean anything.</summary>
        private static string RepositoryRoot() {
            foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() }) {
                var dir = new DirectoryInfo(start);
                for (int hop = 0; dir != null && hop < 10; hop++, dir = dir.Parent) {
                    // Post-split: Unphased Core lives in its own
                    // repository, so the plugin solution file alone identifies the plugin root; the
                    // pre-split marker additionally required in-tree Core source.
                    if (File.Exists(Path.Combine(dir.FullName, "UnphasedNina.slnx"))) {
                        return dir.FullName;
                    }
                }
            }
            return null;
        }
    }
}
