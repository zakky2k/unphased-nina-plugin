// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.ComponentModel.Composition;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Zakfo.Unphased.Features.atlas;

namespace Zakfo.Unphased.Features.planner {
    [Export(typeof(ResourceDictionary))]
    public partial class Resources : ResourceDictionary {
        public Resources() {
            InitializeComponent();
            // Pane template selector resolves "<VM type full name>_Dockable".
            this[typeof(PlannerDockableVM).FullName + "_Dockable"] = this["PlannerDockableTemplate"];
            Remove("PlannerDockableTemplate");
        }

        private void PauseOrreryForEdit(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e) {
            if (sender is FrameworkElement { DataContext: PlannerDockableVM { IsOrreryActive: true } panel })
                panel.Orrery.Send("pause");
        }

        private void OnPlannerMenu(object sender, RoutedEventArgs e) {
            if (sender is not Button { DataContext: PlannerDockableVM panel } button) return;
            var menu = new ContextMenu();
            menu.Items.Add(new MenuItem { Header = "Night Planner", Command = panel.ShowPlannerCommand });
            menu.Items.Add(new MenuItem { Header = "Orrery", Command = panel.ShowOrreryCommand });
            OpenMenu(button, menu);
        }

        // Atlas printing inherits the on-screen labels and previews the selected brightness. The page
        // and the preview capture the view when they are asked for it, so the popup's Fit full disk can
        // reset the zoom and centring and have the next render follow the whole disk.
        private void OnAtlasBodyMenu(object sender, RoutedEventArgs e) {
            if (sender is Button { CommandParameter: LunarAtlasView atlas } button)
                atlas.OpenBodyMenu(button);
        }

        private void OnPrintAtlas(object sender, RoutedEventArgs e) {
            if (sender is not Button { CommandParameter: LunarAtlasView atlas }
                || atlas.CapturePrintJob() is not { } initial) return;
            var owner = Window.GetWindow(atlas);
            var current = initial;
            var options = PrintOptionsDialog.Show(owner, true, atlas.DefaultPrintOptions(),
                (chosen, token) => current.Preview(chosen, token),
                () => current = atlas.FitForPrint(current));
            if (options != null) ChartPrint.Show(owner, () => current.Page(options), options.Orientation);
        }

        private void OnPrintPlanner(object sender, RoutedEventArgs e) {
            if (sender is not Button { CommandParameter: NightChartControl chart } button || chart.Row == null) return;
            var owner = Window.GetWindow(chart);
            var menu = new ContextMenu();
            var paper = new MenuItem { Header = "Print on white background…" };
            var screen = new MenuItem { Header = "Print with screen colors…" };
            paper.Click += (_, _) => PrintPlanner(owner, chart, true);
            screen.Click += (_, _) => PrintPlanner(owner, chart, false);
            menu.Items.Add(paper);
            menu.Items.Add(screen);
            OpenMenu(button, menu);
        }

        // The planner has no photo to lighten, so its dialog offers the label size only.
        private static void PrintPlanner(Window owner, NightChartControl chart, bool paper) {
            var options = PrintOptionsDialog.Show(owner, false, chart.DefaultPrintOptions());
            if (options != null) ChartPrint.Show(owner, () => chart.CreatePrintPage(paper, options));
        }

        private static void OpenMenu(Button button, ContextMenu menu) {
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }
}
