// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, you can obtain one at https://mozilla.org/MPL/2.0/.

using System.Globalization;
using System.Windows.Data;

namespace Zakfo.Unphased.Features {
    /// <summary>Formats tooltips for WPF's object-valued ToolTip property.</summary>
    public sealed class FormatToolTipConverter : IValueConverter {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is string text ? string.Format(culture, (string)parameter, text) : null;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
