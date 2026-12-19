// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.planner;

namespace Zakfo.Unphased.Features.atlas;

public partial class LunarAtlasView {
    private sealed record BodyHeader(string Name, ImageSource Image, bool Child, bool Last, Button Disclosure);
    private readonly Dictionary<string, BitmapImage> bodyIcons = new();
    private readonly HashSet<string> expandedFamilies = new();

    private BitmapImage BodyIcon(string id) {
        if (bodyIcons.TryGetValue(id, out var cached)) return cached;
        string resource = $"AtlasMenu.{id}.jpg";
        using var stream = typeof(LunarAtlasView).Assembly.GetManifestResourceStream(resource);
        if (stream == null) return null;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelHeight = 48;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return bodyIcons[id] = image;
    }

    internal void OpenBodyMenu(Button button) {
        if (changingCache) return;
        // The Atlas view itself can be collapsed while the planner is active.
        FrameworkElement dock = button;
        while (!PlannerViewGlue.GetTrackDockSize(dock) && VisualTreeHelper.GetParent(dock) is FrameworkElement next)
            dock = next;
        ControlTemplate Template(string key) => (ControlTemplate)FindResource(key);
        var menu = new ContextMenu {
            Template = Template("AtlasBodyPopup"), FontSize = 13,
            MaxHeight = SystemParameters.WorkArea.Height * .9
        };
        var families = new List<Action<bool>>();
        var added = new HashSet<string>();
        void Heading(string text) => menu.Items.Add(new MenuItem {
            Header = text, Template = Template("AtlasBodyHeading"), IsEnabled = false, Focusable = false
        });

        MenuItem Add(string id, bool child = false, bool last = false, Button disclosure = null) {
            var body = AtlasBodies.All[id];
            added.Add(id);
            var (isMars, isRaster, folder) = body.Adapter switch {
                "lunar" => (false, false, LunarAtlasAssets.FolderPath),
                "martian" => (true, false, MarsFolder),
                _ when body.UsesRasterWorkspace() => (false, true, RasterFolder(id)),
                _ => throw new InvalidDataException($"Missing Atlas reader for {id}")
            };
            string label = AtlasCachePackage.CacheLabel(folder, isMars, isRaster, id);
            var row = MenuAction(body.Title, label, () => ShowBody(isMars, isRaster, id));
            row.Tag = id;
            TextSearch.SetText(row, body.Name);
            row.IsCheckable = true;
            row.IsChecked = ActiveBodyId == id;
            row.Template = Template("AtlasBodyRow");
            row.Header = new BodyHeader(id == "lunar" ? "Moon" : body.Name, BodyIcon(id), child, last, disclosure);
            row.InputGestureText = label;
            AutomationProperties.SetName(row, $"{body.Title}, {label}");
            menu.Items.Add(row);
            return row;
        }

        void Family(string id, params string[] moons) {
            var toggle = new Button {
                Focusable = false, Margin = new Thickness(7, 0, 0, 0), MinWidth = 45,
                Template = Template("AtlasFamilyButton")
            };
            var planet = Add(id, disclosure: toggle);
            var children = moons.Select(moon => Add(moon, true, moon == moons[^1])).ToArray();
            if (children.Any(row => row.IsChecked)) expandedFamilies.Add(id);
            void Update(bool compact) {
                bool open = compact || expandedFamilies.Contains(id);
                toggle.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
                toggle.Content = $"{moons.Length} {(open ? "▾" : "▸")}";
                toggle.ToolTip = $"{(open ? "Hide" : "Show")} moons of {BodyName(id)}";
                AutomationProperties.SetName(toggle, (string)toggle.ToolTip);
                foreach (var row in children) row.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            }
            families.Add(Update);
            void Expand(bool open) {
                if (open) expandedFamilies.Add(id);
                else expandedFamilies.Remove(id);
                Update(false);
            }
            toggle.Click += (_, e) => { e.Handled = true; Expand(!expandedFamilies.Contains(id)); };
            planet.PreviewKeyDown += (_, e) => {
                if (toggle.Visibility != Visibility.Visible || e.Key is not (Key.Right or Key.Left)) return;
                e.Handled = true;
                if (e.Key == Key.Right && expandedFamilies.Contains(id)) children[0].Focus();
                else Expand(e.Key == Key.Right);
            };
            foreach (var row in children) row.PreviewKeyDown += (_, e) => {
                if (e.Key != Key.Left) return;
                e.Handled = true;
                planet.Focus();
            };
        }

        Heading("INNER PLANETS");
        Add("mercury");
        Add("venus");
        Heading("⊕   Earth");
        Add("lunar", true, true);
        Add("mars");
        Heading("GAS GIANTS");
        Family("jupiter", "io", "europa", "ganymede", "callisto");
        Family("saturn", new[] { "enceladus", "titan" }.Where(AtlasBodies.All.ContainsKey).ToArray());
        if (AtlasBodies.All.ContainsKey("uranus") || AtlasBodies.All.ContainsKey("neptune")) {
            Heading("ICE GIANTS");
            if (AtlasBodies.All.ContainsKey("uranus")) Add("uranus");
            if (AtlasBodies.All.ContainsKey("neptune")) Add("neptune");
        }
        foreach (var id in AtlasBodies.All.Keys.Where(id => !added.Contains(id))) Add(id);
        AddImport(menu);
        var import = (MenuItem)menu.Items[^1];
        import.Template = Template("AtlasMenuImport");
        import.Margin = new Thickness(0, 5, 0, 0);
        void Layout() {
            bool compact = dock.ActualWidth < PlannerViewGlue.CompactDockWidth;
            menu.Width = compact ? Math.Clamp(dock.ActualWidth - 12, 265, 328) : 360;
            foreach (var update in families) update(compact);
        }
        void Resize(object sender, SizeChangedEventArgs e) => Layout();
        Layout();
        dock.SizeChanged += Resize;
        menu.Closed += (_, _) => {
            dock.SizeChanged -= Resize;
            button.ContextMenu = null;
        };
        OpenMenu(button, menu);
    }
}
