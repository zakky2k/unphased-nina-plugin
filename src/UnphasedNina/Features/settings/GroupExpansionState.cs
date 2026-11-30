// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using NINA.Core.Utility;
using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Zakfo.Unphased.Features.settings {
    /// <summary>
    /// Which way each collapsible group on the panel is sitting: the six header clusters and the
    /// Overlays and Chart elements blocks on the night planner screen. A group the owner has
    /// never toggled falls back to a screen-size default - expanded on a tall display, collapsed
    /// below <see cref="LowResolutionScreenHeight"/> - so a 1080-tall laptop opens to the
    /// compact header without anyone configuring anything, and a first toggle replaces the
    /// heuristic with the choice, persisted in settings.json like the colours.
    ///
    /// The indexer is the storage, but XAML binds to the named per-key properties (`Groups.DATE`,
    /// TwoWay): a WPF path that ends in an indexer (`Groups[DATE]`) reads once and writes back
    /// fine, but never reacts to the source changing - measured, no notification name refreshes
    /// it. So the properties are the binding surface, and a write through either door raises
    /// PropertyChanged under the key's name, which is where the persist callback fires.
    /// </summary>
    public sealed class GroupExpansionState : BaseINPC {
        /// <summary>
        /// The screen height, in DIP, at which the groups stop defaulting to collapsed. 1080 is
        /// the figure the owner asked for; note it counts DIP, so a physically-1080 panel under
        /// 125 % scaling (864 DIP of room) counts as low resolution - which is the honest
        /// judgement, because that is exactly the cramped case the feature exists for.
        /// </summary>
        public const double LowResolutionScreenHeight = 1080.0;

        private readonly Dictionary<string, bool> values = new();
        private readonly Action persist;
        private readonly bool defaultExpanded;

        public GroupExpansionState(Action persist, bool defaultExpanded) {
            this.persist = persist;
            this.defaultExpanded = defaultExpanded;
        }

        /// <summary>The heuristic itself, kept apart from SystemParameters so tests pin the number.</summary>
        public static bool DefaultExpandedForScreenHeight(double screenHeight) => screenHeight >= LowResolutionScreenHeight;

        /// <summary>
        /// One group's expansion by its stable key (DATE, ZOOM, TIME, PALETTE, COLOURS, CONSOLE,
        /// OVERLAYS, CHART). Unset reads the screen-size default; a write records the choice.
        /// </summary>
        public bool this[string key] {
            get => values.TryGetValue(key, out bool expanded) ? expanded : defaultExpanded;
            set {
                if (values.TryGetValue(key, out bool recorded) && recorded == value) return;
                values[key] = value;
                RaisePropertyChanged(key);
                persist();
            }
        }

        /// <summary>
        /// The bound view of the indexer, one property per stable key, named exactly as the key
        /// in settings.json. Binding to these rather than to `Groups[key]` is what makes the
        /// state-to-panel direction work (see the class summary).
        /// </summary>
        public bool DATE { get => this[nameof(DATE)]; set => this[nameof(DATE)] = value; }
        public bool ZOOM { get => this[nameof(ZOOM)]; set => this[nameof(ZOOM)] = value; }
        public bool TIME { get => this[nameof(TIME)]; set => this[nameof(TIME)] = value; }
        public bool PALETTE { get => this[nameof(PALETTE)]; set => this[nameof(PALETTE)] = value; }
        public bool COLOURS { get => this[nameof(COLOURS)]; set => this[nameof(COLOURS)] = value; }
        public bool CONSOLE { get => this[nameof(CONSOLE)]; set => this[nameof(CONSOLE)] = value; }
        public bool OVERLAYS { get => this[nameof(OVERLAYS)]; set => this[nameof(OVERLAYS)] = value; }
        public bool CHART { get => this[nameof(CHART)]; set => this[nameof(CHART)] = value; }

        /// <summary>What has actually been chosen - only these go into the settings file.</summary>
        public IReadOnlyDictionary<string, bool> Snapshot() => new Dictionary<string, bool>(values);

        /// <summary>Fed from the `groupsExpanded` object in settings.json, if an older file has none: nothing to read.</summary>
        internal void LoadFrom(JsonElement element) {
            if (element.ValueKind != JsonValueKind.Object) return;
            foreach (var property in element.EnumerateObject())
                values[property.Name] = property.Value.ValueKind == JsonValueKind.True;
        }
    }
}
