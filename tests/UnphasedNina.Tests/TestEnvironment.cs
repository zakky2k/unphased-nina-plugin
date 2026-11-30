// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using NUnit.Framework;
using Zakfo.Unphased.Features.atlas;
using NINA.Core.Utility;
using System.IO;
using System.Windows;

namespace Zakfo.Unphased.Tests {
    [SetUpFixture]
    public class TestEnvironment {
        private string previousRoot;
        private string previousAtlasRoot;
        public static string Root { get; private set; }
        [OneTimeSetUp]
        public void Start() {
            previousRoot = CoreUtil.APPLICATIONTEMPPATH;
            Root = Path.Combine(TestContext.CurrentContext.WorkDirectory, "runtime", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            CoreUtil.APPLICATIONTEMPPATH = Root;
            previousAtlasRoot = LunarAtlasAssets.FolderPath;
            LunarAtlasAssets.FolderPath = Path.Combine(Root, "lunar-atlas");
            var fixtures = Environment.GetEnvironmentVariable("UNPHASED_ATLAS_CACHE_FIXTURES");
            if (!string.IsNullOrEmpty(fixtures)) {
                Directory.CreateDirectory(LunarAtlasAssets.FolderPath);
                foreach (var asset in LunarAtlasAssets.PhotoOptions.Concat(LunarAtlasAssets.ElevationOptions)) {
                    var source = Path.Combine(fixtures, asset.Cache);
                    if (File.Exists(source)) File.Copy(source, asset.Path);
                }
                foreach (var name in new[] { "photo-selected.txt", "elevation-selected.txt", "robbins-v1.gz" }) {
                    var source = Path.Combine(fixtures, name);
                    if (File.Exists(source)) File.Copy(source, Path.Combine(LunarAtlasAssets.FolderPath, name));
                }
            }
        }
        [OneTimeTearDown]
        public void Stop() {
            CoreUtil.APPLICATIONTEMPPATH = previousRoot;
            LunarAtlasAssets.FolderPath = previousAtlasRoot;
            // NINA may retain open log handles until the test process exits.
        }
    }
}
