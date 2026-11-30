// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Zakfo.Unphased.Tests {
    /// <summary>
    /// A TextBlock style written out in markup replaces the theme's own text style, and with it
    /// the colour the theme chose. Two combo boxes lost their entries to black on navy this way,
    /// so every item template that writes a style also has to write the ink.
    /// </summary>
    public class MarkupInkTests {
        [TestCase(@"src\UnphasedNina\Features\settings\Resources.xaml")]
        [TestCase(@"src\UnphasedNina\Features\planner\Resources.xaml")]
        [TestCase(@"src\UnphasedNina\Features\atlas\LunarAtlasView.xaml")]
        public void TemplateTextThatWritesItsOwnStyleAlsoWritesItsInk(string relative) {
            var path = SourceFile(relative);
            var markup = File.ReadAllText(path);
            foreach (Match template in Regex.Matches(markup, @"<DataTemplate>.*?</DataTemplate>", RegexOptions.Singleline)) {
                if (!template.Value.Contains("<Style TargetType=\"TextBlock\"")) continue;
                var opening = Regex.Match(template.Value, @"<TextBlock[^>]*", RegexOptions.Singleline).Value;
                Assert.That(
                    opening.Contains("Foreground=") || template.Value.Contains("Property=\"Foreground\""),
                    Is.True, $"{Path.GetFileName(path)}: the templated text at line "
                        + $"{markup.Substring(0, template.Index).Split('\n').Length} sets a style but not an ink, "
                        + "so the theme's colour is dropped and the text falls back to black");
            }
        }

        private static string SourceFile(string relative) {
            foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() }) {
                var dir = new DirectoryInfo(start);
                for (int hop = 0; dir != null && hop < 10; hop++, dir = dir.Parent) {
                    var candidate = Path.Combine(dir.FullName, relative);
                    if (File.Exists(candidate)) return candidate;
                }
            }
            Assert.Fail($"{relative} was not found beside this test binary");
            return null;
        }
    }
}
