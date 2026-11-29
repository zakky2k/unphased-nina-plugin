// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Windows.Controls;
using System.Windows.Input;

namespace Zakfo.Unphased.Features.atlas {
    public sealed class AtlasTimeBox : TextBox {
        protected override void OnKeyDown(KeyEventArgs e) {
            if (e.Key == Key.Enter) {
                GetBindingExpression(TextProperty)?.UpdateSource();
                e.Handled = true;
            } else if (e.Key == Key.Escape) {
                GetBindingExpression(TextProperty)?.UpdateTarget();
                e.Handled = true;
            }
            base.OnKeyDown(e);
        }
    }
}
