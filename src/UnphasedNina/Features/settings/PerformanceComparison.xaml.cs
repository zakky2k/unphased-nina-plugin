// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Newtonsoft.Json;

namespace Zakfo.Unphased.Features.settings;

public partial class PerformanceComparison : UserControl {
    private const string Suite = "unphased-performance-v1";
    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "NINA", "UnphasedPerformance");

    public PerformanceComparison() {
        InitializeComponent();
        Refresh();
    }

    private void ImportResult(object sender, RoutedEventArgs args) {
        var picker = new OpenFileDialog { Filter = "Unphased benchmark JSON (*.json)|*.json", CheckFileExists = true };
        if (picker.ShowDialog() != true) return;
        string staging = null;
        try {
            var result = Read(picker.FileName);
            Directory.CreateDirectory(Folder);
            staging = Path.Combine(Folder, Guid.NewGuid() + ".tmp");
            File.WriteAllText(staging, JsonConvert.SerializeObject(result));
            File.Move(staging, Path.Combine(Folder, result.Computer + ".json"), overwrite: true);
            Refresh();
        } catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException) {
            Status.Text = $"Import failed. {error.Message}";
        } finally {
            if (staging != null) {
                try { File.Delete(staging); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private static Result Read(string path) {
        using var stream = File.OpenRead(path);
        if (stream.Length > 128 * 1024) throw new InvalidDataException("The benchmark result exceeds 128 KiB.");
        using var text = new StreamReader(stream);
        using var json = new JsonTextReader(text) { MaxDepth = 16 };
        var result = new JsonSerializer { CheckAdditionalContent = true }.Deserialize<Result>(json);
        if (result == null || result.Suite != Suite || result.Computer is not ("MeLE" or "Desktop")
            || string.IsNullOrWhiteSpace(result.Build) || result.Runtime != "8.0.31"
            || !ValidHash(result.PluginSha256) || !ValidHash(result.CoreSha256) || !ValidHash(result.AstronomySha256)
            || result.Rows?.Length != 13 || result.Rows.Any(row => row == null || !row.IsValid())
            || result.Rows.Select(row => row.Scenario).Distinct(StringComparer.Ordinal).Count() != result.Rows.Length)
            throw new InvalidDataException("Choose a completed Unphased performance v1 result.");
        return result;
    }

    private static bool ValidHash(string hash) => hash?.Length == 64 && hash.All(Uri.IsHexDigit);

    private static Result ReadSaved(string computer) {
        try { return Read(Path.Combine(Folder, computer + ".json")); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private void Refresh() {
        var mele = ReadSaved("MeLE");
        var desktop = ReadSaved("Desktop");
        MeLESummary.Text = Describe("MeLE", mele);
        DesktopSummary.Text = Describe("Desktop", desktop);
        var first = mele?.Rows ?? [];
        var second = desktop?.Rows ?? [];
        Comparison.ItemsSource = first.Select(row => row.Scenario).Union(second.Select(row => row.Scenario), StringComparer.Ordinal)
            .Select(scenario => new ComparisonRow(scenario,
                Cell(first.FirstOrDefault(row => row.Scenario == scenario)),
                Cell(second.FirstOrDefault(row => row.Scenario == scenario))));
        Status.Text = mele == null && desktop == null
            ? "Import a result from each computer to compare them."
            : mele != null && desktop != null && (mele.PluginSha256 != desktop.PluginSha256
                    || mele.CoreSha256 != desktop.CoreSha256 || mele.AstronomySha256 != desktop.AstronomySha256)
                ? "The results use different Unphased binaries. Use the same build for a hardware comparison."
                : "Times are in milliseconds. Memory is the highest post-sample reading in MiB.";
    }

    private static string Describe(string label, Result result) => result == null
        ? $"{label} · awaiting result"
        : $"{label} · {DescribeHardware(result)} · Unphased {result.Build.Split('+')[0]} · NINA {result.Nina} · {result.TimestampUtc:u}";

    private static string DescribeHardware(Result result) => result.Computer switch {
        "Desktop" when result.Cpu?.Contains("9950X3D", StringComparison.OrdinalIgnoreCase) == true
            => "Ryzen 9 9950X3D + RTX 4090",
        "MeLE" when result.Cpu?.Contains("N100", StringComparison.OrdinalIgnoreCase) == true
            => "MeLE Quieter 4C · Intel N100 · 16 GB RAM",
        _ => result.Cpu
    };

    private static string Cell(Row row) => row == null ? "—" :
        $"First {row.FirstMs:0.###} / median {row.MedianMs:0.###} / p95 {row.P95Ms:0.###}\n"
        + $"Mean CPU {row.MeanCpuMs:0.###} · working set {row.SampledWorkingSetMiB:0} · private {row.SampledPrivateMiB:0}";

    public sealed record Result(string Suite, string Computer, DateTimeOffset TimestampUtc, string Build,
        string PluginSha256, string CoreSha256, string AstronomySha256, string Nina, string Runtime,
        string Cpu, int LogicalProcessors, string PowerPlan, Row[] Rows);
    public sealed record Row(string Scenario, int Samples, double FirstMs, double MedianMs, double P95Ms,
        double MeanCpuMs, double SampledWorkingSetMiB, double SampledPrivateMiB) {
        internal bool IsValid() => !string.IsNullOrWhiteSpace(Scenario) && Samples >= 12
            && new[] { FirstMs, MedianMs, P95Ms, MeanCpuMs, SampledWorkingSetMiB, SampledPrivateMiB }
                .All(value => double.IsFinite(value) && value >= 0);
    }
    public sealed record ComparisonRow(string Scenario, string MeLE, string Desktop);
}
