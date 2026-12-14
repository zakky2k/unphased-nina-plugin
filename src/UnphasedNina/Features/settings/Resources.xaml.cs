// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.ComponentModel.Composition;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Navigation;
using NINA.Core.Utility;

namespace Zakfo.Unphased.Features.settings {
    [Export(typeof(ResourceDictionary))]
    public partial class Resources : ResourceDictionary {
        public Resources() { InitializeComponent(); this[new Plugin().Name + "_Options"] = this["OptionsTemplate"]; Remove("OptionsTemplate"); }

        private static ScrollViewer FindTimeZoneScrollViewer(DependencyObject root) {
            if (root is ScrollViewer scroll) return scroll;
            for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++) {
                var viewer = FindTimeZoneScrollViewer(VisualTreeHelper.GetChild(root, index));
                if (viewer != null) return viewer;
            }
            return null;
        }

        private static ScrollViewer GetTimeZoneScrollViewer(ComboBox picker) {
            // N.I.N.A.'s template calls the popup "Popup". The stock template uses "PART_Popup".
            var popup = picker.Template?.FindName("Popup", picker) as Popup
                ?? picker.Template?.FindName("PART_Popup", picker) as Popup;
            return popup?.Child is UIElement child ? FindTimeZoneScrollViewer(child) : null;
        }

        private void HookObservatoryTimeZonePopup(object sender, System.EventArgs e) {
            if (sender is ComboBox picker && GetTimeZoneScrollViewer(picker) is ScrollViewer scroll) {
                MouseWheelEventHandler handler = ScrollTimeZonePopup;
                scroll.RemoveHandler(Mouse.PreviewMouseWheelEvent, handler);
                scroll.AddHandler(Mouse.PreviewMouseWheelEvent, handler, handledEventsToo: true);
            }
        }

        private void ScrollObservatoryTimeZoneList(object sender, MouseWheelEventArgs e) {
            if (sender is ComboBox { IsDropDownOpen: true } picker &&
                GetTimeZoneScrollViewer(picker) is ScrollViewer scroll &&
                (e.OriginalSource is not Visual source ||
                 PresentationSource.FromVisual(source) != PresentationSource.FromVisual(scroll))) {
                // Mouse capture can route a wheel event to the picker instead of the popup.
                ScrollTimeZonePopup(scroll, e);
            }
        }

        private static void ScrollTimeZonePopup(object sender, MouseWheelEventArgs e) {
            if (sender is not ScrollViewer scroll || e.Delta == 0 ||
                !new Rect(scroll.RenderSize).Contains(e.GetPosition(scroll))) return;

            e.Handled = true;
            int lines = SystemParameters.WheelScrollLines;
            if (lines < 0) {
                if (e.Delta > 0) scroll.PageUp();
                else scroll.PageDown();
                return;
            }
            for (int line = 0; line < lines; line++) {
                if (e.Delta > 0) scroll.LineUp();
                else scroll.LineDown();
            }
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
