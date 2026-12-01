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

        private void OnPrintAtlas(object sender, RoutedEventArgs e) {
            if (sender is Button { CommandParameter: LunarAtlasView atlas })
                ChartPrint.Show(Window.GetWindow(atlas), atlas.CreatePrintPage);
        }

        private void OnPrintPlanner(object sender, RoutedEventArgs e) {
            if (sender is not Button { CommandParameter: NightChartControl chart } button || chart.Row == null) return;
            var menu = new ContextMenu();
            var paper = new MenuItem { Header = "Print on white background…" };
            var screen = new MenuItem { Header = "Print with screen colors…" };
            paper.Click += (_, _) => ChartPrint.Show(Window.GetWindow(chart), () => chart.CreatePrintPage(paper: true));
            screen.Click += (_, _) => ChartPrint.Show(Window.GetWindow(chart), () => chart.CreatePrintPage(paper: false));
            menu.Items.Add(paper);
            menu.Items.Add(screen);
            OpenMenu(button, menu);
        }

        private static void OpenMenu(Button button, ContextMenu menu) {
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }
}
