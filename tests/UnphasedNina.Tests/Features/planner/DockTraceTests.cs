// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.IO;
using System.Text.Json;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;
using Zakfo.Unphased.Features.planner;

namespace Zakfo.Unphased.Tests.Features.planner;

[TestFixture]
public class DockTraceTests {
    private static readonly DockScene Moon = new("Lunar", "photo", 640, 512, 3, false, false, 1, null);
    private static readonly DockStages Stage = new(DockStage.Unknown, DockStage.NA, DockStage.Reuse);

    [TestCase(1000000)]
    [TestCase(10000000)]
    public void ClockSeparatesWorkerUiAndComposition(long hz) {
        long ms = 0;
        var events = new List<DockEvent>();
        using var trace = new DockTrace(() => ms * (hz / 1000), hz, events.Add);
        var action = trace.Begin("first");
        action.Bind(Moon);
        var job = action.Request("lunar", true);
        job.Mark("queued");
        job.Mark("worker-start");
        ms = 12;
        job.Mark("renderer-complete");
        ms = 15;
        action.Apply(job, Stage, "scene-applied");
        ms = 17;
        Assert.That(action.Compose(action.First));
        Assert.That(action.Compose(action.First), Is.False);
        ms = 42;
        action.Apply(action.Request("photo-detail"), Stage, "crop-applied");
        action.Settle();
        action.Settle();
        Assert.That(action.Compose(action.First), Is.False);
        Assert.That(events.Where(e => e.ElapsedMs > 0).Select(e => e.ElapsedMs),
            Is.EqualTo(new double[] { 12, 15, 17, 42, 42, 42 }));
        Assert.That(events.Single(e => e.Kind == "applied").Parent, Is.EqualTo(job.Id));
        ms = 1;
        trace.Begin("time");
        Assert.That(trace.InvalidClock);
        Assert.That(events.Last().ElapsedMs, Is.Null);
    }

    [Test]
    public void OnlyPendingWholeMoonCanFollowLayout() {
        var events = new List<DockEvent>();
        using var trace = new DockTrace(() => events.Count, 1000, events.Add);
        var action = trace.Begin("redraw");
        var original = Moon with { Width = 974, Height = 906 };
        var reduced = original with { Height = 812 };
        action.Bind(original);
        var disk = action.Request("lunar", true);
        Assert.That(action.TryReflow(reduced));
        Assert.That(action.TryReflow(reduced with { Width = 960 }));
        Assert.That(action.TryReflow(reduced));
        Assert.That(action.LastInput, Is.EqualTo(action.Start));
        Assert.That(disk.Scene, Is.EqualTo(original));
        Assert.That(action.BaseRequest, Is.EqualTo(disk.Id));
        DockScene[] changes = [
            reduced with { Body = "Mars" }, reduced with { Mode = "map" },
            reduced with { TimeToken = 2 }, reduced with { CacheGeneration = 2 },
            reduced with { Zoom = 4 }, reduced with { HorizonUp = true },
            reduced with { ReliefGpu = true }, reduced with { FullShadows = true }
        ];
        foreach (var other in changes) {
            Assert.That(action.TryReflow(other), Is.False);
            Assert.That(disk.Matches(other), Is.False);
        }
        Assert.That(action.TryReflow(reduced with { Width = 0 }), Is.False);
        action.Apply(disk, Stage, "scene-applied");
        Assert.That(action.TryReflow(original), Is.False);
        var crop = action.Request("photo-detail");
        Assert.That(crop.Parent, Is.EqualTo(disk.Id));
        Assert.That(crop.Matches(original), Is.False);
        action.Bind(original);
        action.Apply(crop, Stage, "crop-applied");
        Assert.That(events.Last().Reason, Is.EqualTo("stale-apply"));
        Assert.That(action.Settled, Is.False);
        foreach (var lane in new[] { "mars", "photo-detail", "shadow-detail", "viewport" }) {
            var next = trace.Begin("redraw");
            next.Bind(original);
            next.Request(lane, true);
            Assert.That(next.TryReflow(reduced), Is.False);
        }
    }

    [TestCase("globe-map")]
    [TestCase("globe-photo")]
    public void GlobeReflowRequiresTheSameKnownCamera(string mode) {
        var events = new List<DockEvent>();
        using var trace = new DockTrace(() => events.Count, 1000, events.Add);
        var action = trace.Begin("redraw");
        var unknown = Moon with { Mode = mode };
        action.Bind(unknown);
        action.Request("lunar", true);
        Assert.That(action.TryReflow(unknown with { Height = 412 }), Is.False);
        var camera = unknown with { CameraToken = 1 };
        action.Bind(camera);
        var frame = action.Request("lunar", true);
        Assert.That(action.TryReflow(camera with { Height = 412 }));
        var rotated = camera with { CameraToken = 2, Height = 412 };
        Assert.That(action.TryReflow(rotated), Is.False);
        action.Bind(rotated);
        action.Apply(frame, Stage, "scene-applied");
        Assert.That(events.Last().Reason, Is.EqualTo("stale-apply"));
        Assert.That(action.Settled, Is.False);
    }

    [Test]
    public void OldWorkerCanFinishButCannotPopulateNewScene() {
        long tick = 0;
        var events = new List<DockEvent>();
        using var trace = new DockTrace(() => ++tick, 1000, events.Add);
        var old = trace.Begin("time");
        old.Bind(Moon);
        var late = old.Request("lunar", true);
        var current = trace.Begin("body");
        current.Bind(Moon with { Body = "Mars" });
        late.Mark("renderer-complete");
        late.Discard(false);
        current.Apply(late, Stage, "bad");
        current.Settle();
        Assert.That(events.Single(e => e.Kind == "discarded").Scene, Is.EqualTo(Moon));
        Assert.That(events.Any(e => e.Reason == "stale-apply"));
        Assert.That(events.Any(e => e.Kind == "settled"), Is.False);
        Assert.That(old.Done && current.Done);
    }

    [TestCase("hidden")]
    [TestCase("timed-out")]
    [TestCase("cancelled")]
    [TestCase("incomplete")]
    public void IncompleteResizeCannotSettleOldFrame(string outcome) {
        long tick = 0;
        var events = new List<DockEvent>();
        using var trace = new DockTrace(() => ++tick, 1000, events.Add);
        var current = trace.Begin("resize");
        current.Bind(Moon);
        current.Apply(current.Request("viewport", true), Stage, "reuse");
        current.Commit();
        current.Commit();
        current.Settle();
        current.End(outcome, "test");
        Assert.That(events.Last().Kind, Is.EqualTo(outcome));
        Assert.That(current.Settled, Is.False);
        Assert.That(current.LastInput, Is.GreaterThan(current.Start));
    }

    [Test]
    public async Task CancellationAtQueueDuringWorkerAndAfterWorker() {
        var gate = new AtlasRenderCoordinator();
        using var cancel = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var events = new List<DockEvent>();
        using var trace = new DockTrace(() => events.Count, 1000, events.Add);
        var action = trace.Begin("time");
        var first = action.Request("lunar", true);
        var queued = action.Request("photo-detail");
        var running = gate.RunAsync(() => {
            entered.SetResult();
            cancel.Token.WaitHandle.WaitOne(5000);
            cancel.Token.ThrowIfCancellationRequested();
            return 1;
        }, cancel.Token, first);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var waiting = gate.RunAsync(() => 2, cancel.Token, queued);
        cancel.Cancel();
        foreach (var task in new[] { running, waiting }) {
            try { await task; Assert.Fail("Worker escaped cancellation"); }
            catch (OperationCanceledException) { }
        }
        queued.Discard(true);
        first.Discard(true);
        var last = action.Request("lunar", true);
        await gate.RunAsync(() => 3, CancellationToken.None, last);
        last.Discard(true);
        action.Settle();
        Assert.That(events.Any(e => e.Request == queued.Id && e.Kind == "worker-start"), Is.False);
        Assert.That(events.Single(e => e.Kind == "renderer-complete").Request, Is.EqualTo(last.Id));
        Assert.That(action.Settled, Is.False);
    }

    [Test]
    public async Task ConcurrentDocksCannotShareStageResults() {
        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int ready = 0;
        async Task<string> Run(bool gpu) {
            var events = new List<DockEvent>();
            using var trace = new DockTrace(() => events.Count, 1000, events.Add);
            var action = trace.Begin("body");
            var job = action.Request("mars", true);
            var result = await new AtlasRenderCoordinator().RunAsync(() => {
                if (Interlocked.Increment(ref ready) == 2) barrier.SetResult();
                Assert.That(barrier.Task.Wait(TimeSpan.FromSeconds(5)));
                return new MarsRenderer.Frame(null, gpu, 1, gpu);
            }, CancellationToken.None, job);
            action.Apply(job, LunarAtlasView.MarsStages(result, true), "mars-applied");
            action.Settle();
            return events.Single(e => e.Kind == "first").Stages.Shadow.Path;
        }
        Assert.That(await Task.WhenAll(Run(true), Run(false)), Is.EqualTo(new[] { "GPU", "fallback" }));
    }

    [Test]
    public void StageEvidenceIsLocalToEachResult() {
        var mixed = LunarAtlasView.MarsStages(new(null, true, 3, true, false), true);
        Assert.That(mixed.Shadow.Path, Is.EqualTo("mixed"));
        Assert.That(mixed.Global.Path, Is.EqualTo("GPU"));
        Assert.That(mixed.Regional.Path, Is.EqualTo("fallback"));
        Assert.That(mixed.Regional.Reason, Is.EqualTo("gpu-mask-unavailable"));
        Assert.That(mixed.Slope.Path, Is.EqualTo("CPU"));
        Assert.That(LunarAtlasView.MarsStages(new(null, false, 1), false).Shadow.Path, Is.EqualTo("CPU"));
        var fallback = ViewerRenderPolicy.Select(true).Complete(false, failure: "allocation-failed");
        var observed = LunarAtlasView.MarsStages(new(null, false, 1, ShadowPath: fallback), true).Shadow;
        Assert.That(observed.ObservedBackend, Is.EqualTo("CPU"));
        Assert.That(observed.Reason, Is.EqualTo("allocation-failed"));
        Assert.That(LunarAtlasView.MarsStages(new(null, true), true).Shadow, Is.EqualTo(DockStage.NA));
        Assert.That(DockStage.Compute(false, true, "lighting-gains", "gpu-no-gains").Path, Is.EqualTo("fallback"));
        Assert.That(DockStage.Unknown, Is.Not.EqualTo(DockStage.NA));
    }

    [Test]
    public async Task BoundedQueueMarksLossAndNeverSerializesPaths() {
        var dir = Directory.CreateTempSubdirectory("privacy-sentinel-");
        try {
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var file = new DockTraceFile(dir.FullName, 1, ready.Task);
            using (var trace = new DockTrace(file)) trace.Begin("time").Bind(Moon);
            ready.SetResult();
            await file.Completion.WaitAsync(TimeSpan.FromSeconds(5));
            var text = File.ReadAllLines(dir.GetFiles("*.jsonl").Single().FullName);
            Assert.That(string.Join("", text), Does.Not.Contain("sentinel"));
            using var footer = JsonDocument.Parse(text.Last());
            Assert.That(footer.RootElement.GetProperty("dropped").GetInt32(), Is.EqualTo(2));
            Assert.That(footer.RootElement.GetProperty("complete").GetBoolean(), Is.False);
            var failed = new DockTraceFile(Path.Combine(dir.FullName, "missing"));
            failed.Finish(false);
            await failed.Completion;
            Assert.That(failed.Failed);
        } finally { dir.Delete(true); }
    }
}
