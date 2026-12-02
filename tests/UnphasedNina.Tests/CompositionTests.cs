// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Moq;
using NUnit.Framework;
using NINA.Profile.Interfaces;
using NINA.Equipment.Interfaces.Mediator;
using NINA.Equipment.Interfaces.ViewModel;
using NINA.WPF.Base.Interfaces.Mediator;
using NINA.WPF.Base.Interfaces.ViewModel;
using NINA.Plugin.Interfaces;
using System.ComponentModel.Composition;
using System.ComponentModel.Composition.Hosting;
using System.Reflection;
using System.Windows;

namespace Zakfo.Unphased.Tests {
    [NonParallelizable, Apartment(ApartmentState.STA)]
    public class CompositionTests {
        private static CompositionContainer Create(Mock<ITelescopeMediator> telescope) {
            var container = new CompositionContainer(new AssemblyCatalog(typeof(Plugin).Assembly));
            var profile = new Mock<IProfile>();
            profile.SetupGet(p => p.PluginSettings).Returns(new NINA.Profile.PluginSettings());
            var profiles = new Mock<IProfileService>();
            profiles.SetupGet(p => p.ActiveProfile).Returns(profile.Object);
            container.ComposeExportedValue(profiles.Object);
            container.ComposeExportedValue(telescope.Object);
            container.ComposeExportedValue(Mock.Of<IImageSaveMediator>());
            container.ComposeExportedValue(Mock.Of<IOptionsVM>());
            container.ComposeExportedValue(Mock.Of<IMessageBroker>());
            return container;
        }
        [Test]
        public async Task ComposesManifestAndPartsInSeparateHostCatalogs() {
            var telescope = new Mock<ITelescopeMediator>();
            using var manifestCatalog = Create(telescope);
            using var partsCatalog = Create(telescope);
            var manifest = manifestCatalog.GetExportedValue<IPluginManifest>();
            var panels = partsCatalog.GetExportedValues<IDockableVM>().ToList();
            Assert.That(panels, Is.Not.Empty);
            await manifest.Initialize();
            await manifest.Teardown();
        }
        /// <summary>
        /// The WPF Application every interface test shares lives in <see cref="WpfHost"/>;
        /// this is the only suite that needs it before touching N.I.N.A. markup.
        /// </summary>
        private static void EnsureWpfHost() => WpfHost.Ensure();

        [Test]
        public void ExportedResourceDictionariesAndTemplatesConstruct() {
            EnsureWpfHost();
            foreach (var type in typeof(Plugin).Assembly.GetTypes().Where(t => typeof(ResourceDictionary).IsAssignableFrom(t))) {
                var dictionary = (ResourceDictionary)Activator.CreateInstance(type);
                foreach (var key in dictionary.Keys) {
                    if (dictionary[key] is not DataTemplate template) continue;
                    var content = template.LoadContent();
                    Assert.That(content, Is.Not.Null, type.FullName);
                    if (key.ToString().EndsWith("_Dockable", StringComparison.Ordinal)) {
                        var root = (FrameworkElement)content;
                        var plannerView = (FrameworkElement)root.FindName("PlannerView");
                        Assert.That(plannerView, Is.Not.Null);
                        Assert.That(Zakfo.Unphased.Features.planner.PlannerViewGlue.GetKeyboardScope(plannerView), Is.True);
                        Assert.That(Zakfo.Unphased.Features.planner.PlannerViewGlue.GetKeyboardScope(root), Is.False,
                            "planner shortcuts must stay out of the atlas and mode switch");
                    }
                    // The options dictionary re-keys OptionsTemplate to "<plugin name>_Options"
                    // in its constructor, so that is the name to look for here.
                    if (key.ToString().EndsWith("_Options", StringComparison.Ordinal))
                        AssertTheOptionsPageIsStillInTheRoundEightShape(content);
                }
            }
        }

        /// <summary>
        /// The options page as the round-7 review asked for it: the site fields are the
        /// narrow N.I.N.A. unit fields rather than two boxes stretched across the tab, the
        /// colours are clickable swatches rather than a hex box plus a separate button, and
        /// the palette can actually be reached and read - which is why it is three named
        /// buttons now rather than the CheckBox it used to be, whose N.I.N.A. template has
        /// no ContentPresenter and therefore never showed a label of its own.
        /// </summary>
        private static void AssertTheOptionsPageIsStillInTheRoundEightShape(DependencyObject root) {
            var all = Descendants(root).ToList();
            var cacheSettings = all.OfType<Zakfo.Unphased.Features.settings.LunarAtlasCacheSettings>().Single();
            var cacheButtons = Descendants(cacheSettings).OfType<System.Windows.Controls.Button>().ToArray();
            var fields = all.OfType<System.Windows.Controls.TextBox>().Where(field => !field.IsReadOnly).ToList();
            var buttons = all
                .OfType<System.Windows.Controls.Primitives.ButtonBase>()
                // The chart defaults use switches with their own checked state.
                .Where(b => b is not System.Windows.Controls.Primitives.ToggleButton)
                .Where(b => !cacheButtons.Contains(b))
                .ToList();
            // The template is loaded without a DataContext, so the commands are still just
            // bindings - which is what to look at, since the point is which lever each
            // control pulls and that is fixed in the template.
            var commands = buttons
                .Select(b => b.GetBindingExpression(System.Windows.Controls.Primitives.ButtonBase.CommandProperty))
                .Select(expression => expression?.ParentBinding?.Path?.Path ?? string.Empty)
                .ToList();

            Assert.Multiple(() => {
                Assert.That(
                    fields.All(f => f is NINA.CustomControlLibrary.UnitTextBox),
                    "every site field must be N.I.N.A.'s UnitTextBox, and no colour may still be a hex box");
                Assert.That(fields, Has.Count.EqualTo(2), "latitude and longitude, nothing else typed");
                Assert.That(
                    fields.All(f => !double.IsNaN(f.Width) && f.Width <= 160),
                    "UnitTextBox sizes itself to its content, so the width has to be stated");
                Assert.That(
                    commands.OrderBy(p => p, StringComparer.Ordinal),
                    Is.EquivalentTo(new[] {
                        "Settings.ApplySiteCommand", "Settings.DefaultSchemeCommand",
                        "Settings.EnhancedSchemeCommand", "Settings.NightSchemeCommand",
                        "Settings.PickHorizonColorCommand", "Settings.PickMoonColorCommand",
                        "Settings.PickSunColorCommand", "Settings.ResetColorsCommand",
                        "Settings.ResetSiteCommand", "Settings.ResetAtlasColoursCommand",
                    }),
                    "each Options button has a settings command");
                Assert.That(
                    buttons
                        .Where(b => (b.GetBindingExpression(System.Windows.Controls.Primitives.ButtonBase.CommandProperty)
                            ?.ParentBinding?.Path?.Path ?? string.Empty).Contains("Pick", StringComparison.Ordinal))
                        .All(b => b.Content is System.Windows.Controls.Border),
                    "a colour's button is its own swatch, not a decorative box beside a text field");
                var preset = all.OfType<System.Windows.Controls.ContentControl>().Single(control =>
                    control.GetBindingExpression(System.Windows.Controls.ContentControl.ContentProperty)
                        ?.ParentBinding?.Path?.Path == "Settings.ChartDefaults");
                Assert.That(preset.ContentTemplate, Is.Not.Null, "the default visibility editor uses the chart element controls");
                var groups = all.OfType<Zakfo.Unphased.Features.planner.ControlGroup>().ToList();
                Assert.That(groups.Select(group => group.Header),
                    Is.EquivalentTo(new[] { "NIGHT PLANNER DEFAULTS", "LUNAR ATLAS DEFAULTS", "LUNAR ATLAS CACHES",
                        "ABOUT", "PERFORMANCE COMPARISON" }));
                Assert.That(cacheButtons.Select(button => button.Content), Is.EquivalentTo(new[] {
                    "Export caches…", "Import caches…", "Use best installed caches", "Open cache folder", "Cancel transfer"
                }));
                var about = groups.Single(group => (group.Header as string) == "ABOUT");
                var comparison = groups.Single(group => (group.Header as string) == "PERFORMANCE COMPARISON");
                Assert.That(AncestorChain(comparison).Contains(about), Is.True,
                    "the comparison table is a section of About, not another block beside it");
                Assert.That(groups.All(group => !group.IsExpanded), Is.True,
                    "every Options group opens collapsed, so the page starts short");
                Assert.That(groups.All(group =>
                        group.GetBindingExpression(Zakfo.Unphased.Features.planner.ControlGroup.IsExpandedProperty) == null),
                    Is.True, "the collapsed start is stated on each group, not saved or bound state");
                var zonePicker = (System.Windows.Controls.ComboBox)((FrameworkElement)root).FindName("ObservatoryTimeZonePicker");
                var entry = new System.Windows.Controls.ContentPresenter { ContentTemplate = zonePicker.ItemTemplate };
                entry.Content = new System.Collections.Generic.KeyValuePair<string, string>("Pacific Standard Time", "Pacific Time");
                entry.Measure(new Size(260, 30));
                Assert.That(((System.Windows.Controls.TextBlock)System.Windows.Media.VisualTreeHelper.GetChild(entry, 0)).ToolTip as string,
                    Does.Contain("Pacific Standard Time"));
                entry.Content = new System.Collections.Generic.KeyValuePair<string, string>("", "Windows local time");
                entry.Measure(new Size(260, 30));
                Assert.That(((System.Windows.Controls.TextBlock)System.Windows.Media.VisualTreeHelper.GetChild(entry, 0)).ToolTip,
                    Is.EqualTo("Follow the time zone currently configured in Windows."));
                var atlasColours = (System.Windows.Controls.ContentControl)((FrameworkElement)root).FindName("AtlasDefaultsColours");
                Assert.That(Descendants(atlasColours.ContentTemplate.LoadContent() as DependencyObject)
                    .OfType<System.Windows.Controls.Button>()
                    .Select(button => button.GetBindingExpression(System.Windows.Controls.Primitives.ButtonBase.CommandProperty)
                        ?.ParentBinding?.Path?.Path),
                    Is.EquivalentTo(new[] { "PickAtlasOverlayColorCommand", "PickAtlasGridColorCommand",
                        "PickAtlasSurfaceColorCommand", "PickAtlasMareColorCommand" }));
                Assert.That(
                    buttons
                        .Where(b => (b.GetBindingExpression(System.Windows.Controls.Primitives.ButtonBase.CommandProperty)
                            ?.ParentBinding?.Path?.Path ?? string.Empty).EndsWith("SchemeCommand", StringComparison.Ordinal))
                        .Select(b => ((System.Windows.Controls.TextBlock)b.Content).Text),
                    Is.EquivalentTo(new[] { "N.I.N.A. theme", "Night vision", "High contrast" }),
                    "each palette is named on the button that selects it, in the words the description "
                    + "and the README use - the panel abbreviates them and says so in its tooltips");
            });
        }

        /// <summary>
        /// N.I.N.A.'s UnitTextBox styles itself from its own theme dictionary, which is only
        /// pulled in when the control is measured. A control that finds no template paints
        /// nothing, so the site fields would have vanished into thin air rather than been
        /// merely wide. This measures the real page and checks the number box and its ° unit
        /// both came out.
        /// </summary>
        [Test]
        public void TheSiteFieldsGetNinasOwnFieldTemplate() {
            EnsureWpfHost();
            var dictionary = new Zakfo.Unphased.Features.settings.Resources();
            var key = new Plugin().Name + "_Options";
            var page = (System.Windows.FrameworkElement)((DataTemplate)dictionary[key]).LoadContent();
            page.Measure(new Size(600, 600));
            page.Arrange(new Rect(new Point(0, 0), page.DesiredSize));

            var fields = Descendants(page).OfType<NINA.CustomControlLibrary.UnitTextBox>().ToList();
            Assert.That(fields, Has.Count.EqualTo(2));
            foreach (var field in fields) {
                Assert.That(
                    VisualDescendants(field).OfType<System.Windows.Controls.TextBox>().Count(),
                    Is.GreaterThanOrEqualTo(2),
                    "the field must paint its own number box plus the unit box, not an empty rectangle");
            }
        }

        private static IEnumerable<DependencyObject> VisualDescendants(DependencyObject root) {
            var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
            for (var i = 0; i < count; i++) {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
                yield return child;
                foreach (var deeper in VisualDescendants(child)) yield return deeper;
            }
        }

        private static IEnumerable<DependencyObject> Descendants(DependencyObject root) {
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()) {
                yield return child;
                foreach (var deeper in Descendants(child)) yield return deeper;
            }
        }

        /// <summary>The parents a part sits inside, in the logical tree. Logical rather than visual
        /// because the page's groups launch closed, and a closed body has no visual children yet -
        /// while its place in the markup, which is the arrangement being asserted, is already fixed.</summary>
        private static IEnumerable<DependencyObject> AncestorChain(DependencyObject node) {
            for (var parent = LogicalTreeHelper.GetParent(node); parent != null; parent = LogicalTreeHelper.GetParent(parent)) {
                yield return parent;
            }
        }
    }
}
