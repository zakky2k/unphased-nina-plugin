// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Moq;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.planner;
using Zakfo.Unphased.Features.settings;

namespace Zakfo.Unphased.Tests.Features.planner;

public partial class PlannerPanelWiringTests {
    [Test]
    public void DefaultAltitudeNamesMatchCurvesAcrossThemesAndOverrides() {
        var profiles = ProfilesWithNoSite();
        using var settings = new PluginSettings(profiles, Path.Combine(TestEnvironment.Root, "altitude-colours.json"));
        settings.Initialize();
        var panel = new PlannerDockableVM(profiles,
            new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object, null, settings);
        var planner = panel.Planner;
        var zone = TimeZoneInfo.Utc;
        var calculator = new NightCalculator(new Site(50.0755, 14.4378), zone);
        planner.ShowWindow([calculator.Compute(NightFrame.NoonForMorning(new DateTime(2026, 3, 29), zone))]);
        planner.SetZoom(1);
        planner.SelectedDateForPicker = new DateTime(2026, 3, 29);
        planner.ShowAllChartElementsCommand.Execute(null);
        settings.Scheme = ChartScheme.Default;
        settings.SunColor = settings.MoonColor = "";
        var root = Panel(panel);
        var chart = Only<NightChartControl>(root);
        planner.SetMouseScrub(360);
        Check("#FFDF40", "#E6E6E6");
        var custom = new ResourceDictionary {
            ["PrimaryBrush"] = Brushes.OrangeRed,
            ["TertiaryBackgroundBrush"] = Brushes.MidnightBlue
        };
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        dictionaries.Add(custom);
        try {
            Assert.That(new PlannerPalette().ChartBackground(ChartScheme.Default), Is.SameAs(Brushes.MidnightBlue));
            Check("#FFDF40", "#E6E6E6");
        } finally {
            dictionaries.Remove(custom);
        }
        settings.SunColor = "#FFE066";
        settings.MoonColor = "#AAEEFF";
        Check("#FFE066", "#AAEEFF");
        settings.SunColor = settings.MoonColor = "";
        Check("#FFDF40", "#E6E6E6");

        void Check(string sun, string moon) {
            chart.InvalidateVisual();
            host.UpdateLayout();
            var items = Drawings(VisualTreeHelper.GetDrawing(chart)).ToList();
            var labels = items.OfType<GlyphRunDrawing>().Where(g => g.GlyphRun.Characters != null)
                .Select(g => (Text: new string(g.GlyphRun.Characters.ToArray()), Ink:g.ForegroundBrush)).ToList();
            foreach (var (name, hex) in new[] { ("Sun", sun), ("Lunar", moon) }) {
                var expected = PlannerPalette.ParseHex(hex).Color;
                Assert.That(labels.Any(l => l.Text == name && l.Ink is SolidColorBrush b && b.Color == expected),
                    Is.True, name + " name chip");
                Assert.That(items.OfType<GeometryDrawing>().Any(g => g.Pen?.Brush is SolidColorBrush b &&
                    b.Color == expected && g.Pen.Thickness == 1.4 && g.Geometry is RectangleGeometry),
                    Is.True, name + " chip border");
                Assert.That(items.OfType<GeometryDrawing>().Any(g => g.Pen?.Brush is SolidColorBrush b &&
                    b.Color == expected && g.Geometry.Bounds.Width > chart.ActualWidth / 2), Is.True, name);
            }
        }

        static IEnumerable<Drawing> Drawings(DrawingGroup group) {
            foreach (Drawing child in group.Children) {
                if (child is DrawingGroup nested) {
                    foreach (var item in Drawings(nested)) yield return item;
                } else yield return child;
            }
        }
    }
}
