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

        private void OnViewModeClick(object sender, RoutedEventArgs e) {
            var button = (Button)sender;
            OpenMenu(button, button.ContextMenu);
        }

        // Both print routes ask what the paper should get before the dialog opens: how much lighter the
        // picture goes, and whether the labels are drawn larger. The atlas offers brightness in either
        // mode, because its grey fills print dark too; the night chart is line work on white paper and
        // has nothing to lighten. Nothing here changes what is on screen.
        private void OnPrintAtlas(object sender, RoutedEventArgs e) {
            if (sender is not Button { CommandParameter: LunarAtlasView atlas }
                || atlas.CapturePrintJob() is not { } job) return;
            var owner = Window.GetWindow(atlas);
            var options = PrintOptionsDialog.Show(owner, true, atlas.DefaultPrintOptions(), job.Preview);
            if (options != null) ChartPrint.Show(owner, () => job.Page(options));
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
