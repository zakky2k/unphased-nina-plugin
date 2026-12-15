// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using NUnit.Framework;
using Zakfo.Unphased.Features.planner;

namespace Zakfo.Unphased.Tests.Features.planner;

public class PlannerCacheCapacityTests {
    private static readonly string[] AllPlanets = ["Mercury", "Venus", "Mars", "Jupiter", "Saturn", "Uranus", "Neptune"];
    private static readonly Target[] AllTargets = Enumerable.Range(0, 10)
        .Select(index => new Target($"Target {index + 1}", (index + 1) * 2.1, index * 8 - 30)).ToArray();
    private sealed record Target(string Name, double RaHours, double DecDegrees);

    [Test, Explicit("Run through the Developer cache capacity profiler.")]
    public void MeasureRetainedPlannerCache() {
        var path = Environment.GetEnvironmentVariable("UNPHASED_PLANNER_CAPACITY_OUTPUT");
        Assert.That(path, Is.Not.Null.And.Not.Empty);
        var results = new List<object>();
        var workloads = new[] {
            (Name: "sun-moon", Planets: Array.Empty<string>(), Targets: Array.Empty<Target>()),
            (Name: "three-tracks", Planets: new[] { "Venus", "Jupiter" }, Targets: AllTargets[..1]),
            (Name: "seventeen-tracks", Planets: AllPlanets, Targets: AllTargets)
        };
        var date = new DateOnly(2026, 3, 29);
        foreach (int visible in new[] { 1, 7 }) {
            for (int repeat = 1; repeat <= 3; repeat++) {
                foreach (var workload in workloads)
                    results.AddRange(Measure(workload.Name, workload.Planets, workload.Targets, date, visible, repeat));
            }
        }
        using var output = File.Open(path, FileMode.CreateNew);
        JsonSerializer.Serialize(output, results);
    }

    private static List<object> Measure(string name, string[] planets, Target[] targets, DateOnly first, int visible, int repeat) {
        string Request(DateOnly date, bool warm) => JsonSerializer.Serialize(new {
            Date = date, Nights = visible, TimeZone = "Europe/Prague", SiteLatitude = 50.0755,
            SiteLongitude = 14.4378, SiteElevation = 200, Planets = planets, Targets = targets, Measure = true, Warm = warm
        });
        var initial = Request(first, false);
        var warmRequest = Request(first, true);
        // Prime the parser's buffers as well as the serializers and astronomy.
        JsonDocument.Parse(StandaloneNightPlanner.Compute(initial, CancellationToken.None)).Dispose();
        long baseline = GC.GetTotalMemory(forceFullCollection: true);
        var compute = StandaloneNightPlanner.OpenWithCache(visible + 60, 30);
        int cached;
        using (var firstChart = JsonDocument.Parse(compute(initial, CancellationToken.None)))
            cached = firstChart.RootElement.GetProperty("measurement").GetProperty("cachedNights").GetInt32();
        Assert.That(cached, Is.EqualTo(visible));
        var observations = new List<object>();
        foreach (var radius in new[] { 0, 10, 20, 30 }) {
            var started = Stopwatch.GetTimestamp();
            while (cached < visible + 2 * radius) {
                using var result = JsonDocument.Parse(compute(warmRequest, CancellationToken.None));
                Assert.That(result.RootElement.GetProperty("warmed").GetBoolean(), Is.True);
                var previous = cached;
                cached = result.RootElement.GetProperty("cachedNights").GetInt32();
                Assert.That(cached, Is.EqualTo(previous + 1));
            }
            double refillMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            long retained = GC.GetTotalMemory(forceFullCollection: true) - baseline;
            observations.Add(new { workload = name, visible, repeat, neighbours = radius, cachedNights = cached,
                retainedManagedBytes = retained, refillMs });
        }
        using var complete = JsonDocument.Parse(compute(warmRequest, CancellationToken.None));
        Assert.That(complete.RootElement.GetProperty("complete").GetBoolean(), Is.True);
        foreach (var day in new[] { first.AddDays(-30), first.AddDays(30) }) {
            using var chart = JsonDocument.Parse(compute(Request(day, false), CancellationToken.None));
            var measured = chart.RootElement.GetProperty("measurement");
            Assert.That(measured.GetProperty("hits").GetInt32(), Is.EqualTo(visible));
        }
        return observations;
    }
}
