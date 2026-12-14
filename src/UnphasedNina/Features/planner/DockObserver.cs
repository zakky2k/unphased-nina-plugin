// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Zakfo.Unphased.Features.planner;

// Owned by the loaded view, including the time spent on the Planner tab.
internal sealed class DockObserver : IDisposable {
    private readonly PlannerDockableVM panel;
    private readonly DockTraceFile file;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private FrameworkElement target;
    private int frame;
    private bool opened;
    internal DockTrace Trace { get; }
    internal DockEvidence Evidence => file.Evidence;
    internal DockAction Current => Trace.Current;
    internal int Cache { get; private set; }

    internal static DockObserver Arm(PlannerDockableVM panel) {
        if (Environment.GetEnvironmentVariable("UNPHASED_DOCK_ISOLATED") != "1" || panel.Observation != null)
            return null;
        var path = Environment.GetEnvironmentVariable("UNPHASED_DOCK_TRACE");
        if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path) || !char.IsAsciiLetter(path[0])
            || path[1] != ':') return null;
        try {
            if (new DriveInfo(path[..3]).DriveType != DriveType.Fixed || !Directory.Exists(path)) return null;
            return panel.Observation = new DockObserver(panel, new DockTraceFile(path, evidence:
                Environment.GetEnvironmentVariable("UNPHASED_DOCK_PUBLIC_SITE") == "prague-v1"));
        } catch (Exception) {
            return null;
        }
    }

    private DockObserver(PlannerDockableVM panel, DockTraceFile file) {
        this.panel = panel;
        this.file = file;
        Trace = new(file);
        timer.Tick += Check;
        timer.Start();
    }

    private void Check(object sender, EventArgs e) {
        if (file.Stop || file.Failed) {
            Current?.End("incomplete", file.Failed ? "writer-error" : "disarmed");
            Dispose();
        } else if (Current != null && Stopwatch.GetElapsedTime(Current.LastInput).TotalSeconds >= 120) {
            Current.End("timed-out", "no-settle");
            Detach();
        }
    }

    internal void Activate(bool active, bool scrub) {
        Begin(active ? opened ? "warm" : "first" : "planner",
            active ? scrub ? "scrub" : "current-utc" : "return");
        opened |= active;
    }

    internal DockAction Begin(string kind, string reason = null) {
        Detach();
        return Trace.Begin(kind, reason);
    }

    internal void CacheChanged() {
        Cache++;
        Begin("cache");
    }

    internal void Resize(DockScene pendingScene) {
        if (pendingScene != null && Current?.TryReflow(pendingScene) == true) return;
        // Initial layout is part of activation. A drag retains the first and last input ticks.
        if (Current is { Done: false, Kind: "first" or "warm" or "body", First: 0 }) return;
        if (Current is not { Done: false, Kind: "resize" }) Begin("resize");
        Detach();
        Current.Commit();
    }

    internal void Hidden() {
        if (Current?.Kind == "planner") return;
        Detach();
        Current?.End("hidden", "not-visible");
    }

    internal void PlannerDrawn(FrameworkElement chart) {
        if (Current is not { Kind: "planner", Done: false } || !chart.IsVisible || panel.IsAtlasActive) return;
        Applied(chart, null, new(DockStage.NA, DockStage.NA, DockStage.NA), "chart-drawn");
        Current.Settle();
    }

    internal void Applied(FrameworkElement element, DockRequest request, DockStages stages, string source) {
        if (Current == null) return;
        if (!element.IsVisible) {
            Current.End("hidden", "not-visible");
            return;
        }
        Current.Apply(request, stages, source);
        Detach();
        if (Current.Done) return;
        frame = Current.LastFrame;
        target = element;
        CompositionTarget.Rendering += Rendering;
    }

    private void Rendering(object sender, EventArgs e) {
        if (target?.IsVisible == true && panel.IsAtlasActive == (Current.Kind != "planner"))
            Current.Compose(frame);
        Detach();
    }

    private void Detach() {
        if (target == null) return;
        CompositionTarget.Rendering -= Rendering;
        target = null;
    }

    public void Dispose() {
        Detach();
        timer.Stop();
        timer.Tick -= Check;
        if (panel.Observation == this) panel.Observation = null;
        Trace.Dispose();
    }
}
