// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Windows;
using System.Windows.Controls;

namespace Zakfo.Unphased.Features.planner {
    /// <summary>
    /// One labelled cluster of controls with a readout underneath: a small caption, a row of
    /// buttons, and a thin outlined box holding the dynamic status for that cluster. The panel
    /// header is four of these side by side, so "which buttons belong to which readout" is
    /// carried by the shape rather than by counting rows.
    ///
    /// It is a control rather than four copies of the same markup for one reason: the grammar is
    /// the point. Every cluster has to have the same caption height, the same gap to the buttons,
    /// and a status box that stretches to exactly the width of the buttons above it. Written four
    /// times by hand, those numbers drift the moment someone adds a fifth cluster.
    ///
    /// The buttons themselves live in Content, supplied by the panel template, and this control
    /// never sets a Style or a Template on them. N.I.N.A. styles its own buttons through an
    /// implicit style keyed by the control type, and a plugin template that puts a style on a
    /// Button replaces that chrome with whatever the plugin wrote: the buttons lose their border
    /// and go flat. So the symmetry lives in the container - caption, row, outlined box - and the
    /// buttons keep the chrome N.I.N.A. gave them, sized by attributes on each one.
    ///
    /// Its own look is one ControlTemplate in Features/planner/Resources.xaml, keyed to this type,
    /// which also means the night palette applies to it like anything else in the panel: every
    /// brush in the template is a DynamicResource on a N.I.N.A. key.
    /// </summary>
    public class ControlGroup : HeaderedContentControl {
        static ControlGroup() =>
            DefaultStyleKeyProperty.OverrideMetadata(typeof(ControlGroup), new FrameworkPropertyMetadata(typeof(ControlGroup)));

        /// <summary>
        /// The text in the outlined box under the controls - what that cluster currently says,
        /// not a description of what the buttons do. Kept separate from Header so a cluster can
        /// say "1 night" without the caption having to become a sentence. Null hides the row.
        /// </summary>
        public static readonly DependencyProperty StatusProperty =
            DependencyProperty.Register(nameof(Status), typeof(string), typeof(ControlGroup), new PropertyMetadata(string.Empty));

        public string Status {
            get => (string)GetValue(StatusProperty);
            set => SetValue(StatusProperty, value);
        }

        /// <summary>Optional controls beside the caption that stay visible when collapsed.</summary>
        public static readonly DependencyProperty HeaderAccessoryProperty =
            DependencyProperty.Register(nameof(HeaderAccessory), typeof(object), typeof(ControlGroup));

        public object HeaderAccessory {
            get => GetValue(HeaderAccessoryProperty);
            set => SetValue(HeaderAccessoryProperty, value);
        }

        /// <summary>Optional control to the left of the status readout.</summary>
        public static readonly DependencyProperty StatusActionProperty =
            DependencyProperty.Register(nameof(StatusAction), typeof(object), typeof(ControlGroup));

        public object StatusAction {
            get => GetValue(StatusActionProperty);
            set => SetValue(StatusActionProperty, value);
        }

        /// <summary>Optional content below the status row, visible when expanded.</summary>
        public static readonly DependencyProperty FooterContentProperty =
            DependencyProperty.Register(nameof(FooterContent), typeof(object), typeof(ControlGroup));

        public object FooterContent {
            get => GetValue(FooterContentProperty);
            set => SetValue(FooterContentProperty, value);
        }

        /// <summary>
        /// Which way the status box reaches inside the frame. Every cluster stretches it full
        /// width, but the LUNAR CONSOLE only ever puts the cursor's coordinates in it - a short,
        /// fixed-shape string - so that one box stops just past the text instead of leaving a
        /// long run of empty outline. The box's own bottom always sits on the frame's bottom
        /// edge, so the six boxes share one baseline whatever the clusters above them do.
        /// </summary>
        public static readonly DependencyProperty StatusHorizontalAlignmentProperty =
            DependencyProperty.Register(nameof(StatusHorizontalAlignment), typeof(HorizontalAlignment), typeof(ControlGroup),
                new PropertyMetadata(HorizontalAlignment.Stretch));

        public HorizontalAlignment StatusHorizontalAlignment {
            get => (HorizontalAlignment)GetValue(StatusHorizontalAlignmentProperty);
            set => SetValue(StatusHorizontalAlignmentProperty, value);
        }

        /// <summary>
        /// Whether the status text can be selected and copied like the console's text boxes.
        /// Only the LUNAR CONSOLE turns this on: its status line carries the cursor's
        /// selenographic position, which is data worth copying; the other groups' statuses
        /// are running notes that stay plain labels.
        /// </summary>
        public static readonly DependencyProperty StatusSelectableProperty =
            DependencyProperty.Register(nameof(StatusSelectable), typeof(bool), typeof(ControlGroup),
                new PropertyMetadata(false));

        public bool StatusSelectable {
            get => (bool)GetValue(StatusSelectableProperty);
            set => SetValue(StatusSelectableProperty, value);
        }

        /// <summary>
        /// A fixed width for the status box, for groups whose readout is a closed set of
        /// strings that can be measured once. The LUNAR CONSOLE sets this to the widest
        /// cursor readout the coordinate format can ever print ("90.00°N 180.00°W", 96 DIP
        /// at the box's 12-point font) plus the box's own padding and a 5 DIP buffer, so
        /// the box never jitters as the pointer crosses the disc. NaN, the default, keeps
        /// the usual content-sized or stretched box.
        /// </summary>
        public static readonly DependencyProperty StatusWidthProperty =
            DependencyProperty.Register(nameof(StatusWidth), typeof(double), typeof(ControlGroup),
                new PropertyMetadata(double.NaN));

        public double StatusWidth {
            get => (double)GetValue(StatusWidthProperty);
            set => SetValue(StatusWidthProperty, value);
        }

        /// <summary>
        /// Whether the cluster shows its body and status row. A collapsed frame
        /// contains the caption, chevron and any header accessory. The panel binds this property to the
        /// persisted per-group state, which defaults to expanded at 1080 DIP and above.
        /// </summary>
        public static readonly DependencyProperty IsExpandedProperty =
            DependencyProperty.Register(nameof(IsExpanded), typeof(bool), typeof(ControlGroup), new PropertyMetadata(true));

        public bool IsExpanded {
            get => (bool)GetValue(IsExpandedProperty);
            set => SetValue(IsExpandedProperty, value);
        }
    }
}
