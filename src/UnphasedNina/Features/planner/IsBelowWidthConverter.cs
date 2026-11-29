// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System;
using System.Globalization;
using System.Windows.Data;

namespace Zakfo.Unphased.Features.planner {
    /// <summary>True when the bound width is below the ConverterParameter threshold.
    /// Used to hide the atlas colour pickers in the shared header when the panel is
    /// too narrow to seat them beside the palette without stealing a whole row from
    /// the disc.</summary>
    public sealed class IsBelowWidthConverter : IValueConverter {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is double width && double.TryParse(parameter as string, NumberStyles.Float, CultureInfo.InvariantCulture, out var threshold)
            && width < threshold;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
