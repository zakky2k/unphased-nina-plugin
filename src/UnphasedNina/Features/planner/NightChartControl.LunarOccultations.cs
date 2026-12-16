// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Zakfo.Unphased.Features.planner {
    public partial class NightChartControl {
        private readonly List<(Rect Bounds, LunarOccultation Event)> occultationMarkers = new();
        private LunarOccultation shownOccultation;

        private void DrawLunarOccultations(DrawingContext dc, double width, double height, double sx, double sy,
            double spanMinutes) {
            if (hookedPlanner == null) return;
            foreach (var occurrence in hookedPlanner.LunarOccultations) {
                var track = VisibleOverlays.FirstOrDefault(track => ReferenceEquals(track.Choice, occurrence.Choice));
                if (track == null) continue;
                double altitude = NightChartVM.AltitudeAt(track.Samples, occurrence.Closest);
                double y = NightChartVM.YSun(altitude) * sy;
                var minutes = (occurrence.Closest - row.Payload.FrameNoon).TotalMinutes;
                if (!InChart(y, height) || minutes < 0 || minutes > spanMinutes) continue;
                const double diameter = 17;
                double x = NightChartVM.XAtMinutes(minutes, spanMinutes) * sx;
                var bounds = new Rect(Math.Clamp(x - diameter / 2, 0, Math.Max(0, width - diameter)),
                    Math.Clamp(y - diameter / 2, 0, Math.Max(0, height - diameter)), diameter, diameter);
                var ink = OverlayStyle.BrushFor(occurrence.Choice.StyleIndex, scheme, palette.Paper);
                dc.DrawRoundedRectangle(palette.ChipFill(scheme), new Pen(ink, 1.4), bounds, 4, 4);
                var label = DrawText("!", TipFs, palette.Ink(scheme));
                dc.DrawText(label, new Point(bounds.Left + (diameter - label.Width) / 2,
                    bounds.Top + (diameter - label.Height) / 2));
                occultationMarkers.Add((bounds, occurrence));
            }
        }

        private LunarOccultation OccultationAt(Point position) {
            if (resizeTimer.IsEnabled) position = resizePreview.ToScenePoint(position, new Rect(RenderSize));
            return occultationMarkers.LastOrDefault(marker => marker.Bounds.Contains(position)).Event;
        }

        private void ShowLunarOccultation(LunarOccultation occurrence, bool activate = false) {
            if (ReferenceEquals(shownOccultation, occurrence) && !activate) return;
            if (ToolTip is ToolTip previous) previous.IsOpen = false;
            shownOccultation = occurrence;
            ToolTip = null;
            if (occurrence == null) return;

            var tooltip = new ToolTip { Content = occurrence.FormatDetails(row.Chart.Display), PlacementTarget = this };
            ToolTip = tooltip;
            if (!activate) return;

            hookedPlanner.SetMouseScrub((occurrence.Closest - row.Payload.FrameNoon).TotalMinutes);
            var marker = occultationMarkers.First(item => ReferenceEquals(item.Event, occurrence));
            tooltip.Placement = PlacementMode.Bottom;
            tooltip.PlacementRectangle = marker.Bounds;
            tooltip.IsOpen = true;
        }

        private bool OpenNextLunarOccultation() {
            if (occultationMarkers.Count == 0) return false;
            var current = occultationMarkers.FindIndex(marker => ReferenceEquals(marker.Event, shownOccultation));
            ShowLunarOccultation(occultationMarkers[(current + 1) % occultationMarkers.Count].Event, activate: true);
            return true;
        }
    }
}
