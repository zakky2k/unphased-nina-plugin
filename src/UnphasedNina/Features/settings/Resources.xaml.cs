// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.ComponentModel.Composition;
using System.Diagnostics;
using System.Windows;
using System.Windows.Navigation;
using NINA.Core.Utility;
using Zakfo.Unphased.Features.planner;

namespace Zakfo.Unphased.Features.settings {
    [Export(typeof(ResourceDictionary))]
    public partial class Resources : ResourceDictionary {
        public Resources() { InitializeComponent(); this[new Plugin().Name + "_Options"] = this["OptionsTemplate"]; Remove("OptionsTemplate"); }

        private void ResetPerformanceComparisonWhenHidden(object sender, DependencyPropertyChangedEventArgs e) {
            if (e.NewValue is false) ((ControlGroup)sender).IsExpanded = false;
        }

        private void OpenSource(object sender, RequestNavigateEventArgs e) {
            e.Handled = true;
            try {
                Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            } catch (System.ComponentModel.Win32Exception ex) {
                Logger.Error("Unphased could not open the data source link.", ex);
            }
        }
    }
}
