// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading.Channels;

namespace Zakfo.Unphased.Features.planner;

// Only these records cross the writer boundary. No settings objects, path, exception or log text.
internal sealed record DockScene(string Body, string Mode, int Width, int Height, double Zoom,
    bool PhotoGpu, bool ReliefGpu, int CacheGeneration, DateTimeOffset? ReferenceUtc, int TimeToken = 0,
    bool FullShadows = false, bool HorizonUp = false, bool Shadows = false, bool Recipe = false,
    int CameraToken = 0);
internal sealed record DockStage(string Path, string Source, string Reason = null) {
    public string ObservedBackend => Path == "fallback" ? "CPU" : Path;
    public bool? GpuPathTried => Path switch { "GPU" or "fallback" => true, "CPU" => false, _ => null };
    internal static readonly DockStage NA = new("inapplicable", "stage-not-required");
    internal static readonly DockStage Unknown = new("unknown", "none", "no-stage-evidence");
    internal static readonly DockStage Reuse = new("reuse", "verified-cache");
    internal static DockStage Compute(bool gpu, bool attempted, string source, string fallback) =>
        gpu ? new("GPU", source) : attempted ? new("fallback", source, fallback) : new("CPU", source);
}
internal sealed record DockStages(DockStage Photo, DockStage Shadow, DockStage Slope,
    DockStage Global = null, DockStage Regional = null);
internal sealed record DockEvent(long Sequence, long Ticks, int Action, int Request, int Frame,
    string Kind, string Lane, string Reason, DockScene Scene, DockStages Stages, double? ElapsedMs,
    int Parent, long? LastInputTicks);

internal sealed class DockTrace : IDisposable {
    private readonly Func<long> clock;
    private readonly long origin, frequency;
    private readonly Action<DockEvent> sink;
    private readonly object gate = new();
    private readonly DockTraceFile file;
    private long sequence, last;
    private int actions, requests, frames;
    private bool closed;
    internal DockAction Current { get; private set; }
    internal bool InvalidClock { get; private set; }
    internal Task Completion => file?.Completion ?? Task.CompletedTask;

    internal DockTrace(Func<long> clock, long frequency, Action<DockEvent> sink) {
        this.clock = clock;
        this.frequency = frequency;
        this.sink = sink;
        last = origin = clock();
    }

    internal DockTrace(DockTraceFile file) : this(Stopwatch.GetTimestamp, Stopwatch.Frequency, file.Append) {
        this.file = file;
    }

    // Only the UI changes the action, frames and terminal state. Workers can emit request events.
    internal DockAction Begin(string kind, string reason = null) {
        Current?.End("superseded", "new-input");
        Current = new DockAction(this, ++actions, kind);
        Current.Start = Current.LastInput = Emit(Current, "input", reason: reason);
        return Current;
    }

    internal DockRequest Request(DockAction action, string lane, int parent) =>
        new(this, action, ++requests, lane, parent);

    internal int NextFrame() => ++frames;

    internal long Emit(DockAction action, string kind, DockRequest request = null, int frame = 0,
            string reason = null, DockStages stages = null) {
        lock (gate) {
            if (closed) return last;
            long now = clock();
            if (now < last) InvalidClock = true;
            last = now;
            var input = kind == "input";
            sink(new(++sequence, now - origin, action.Id, request?.Id ?? 0, frame, kind,
                request?.Lane ?? action.Kind, reason, frame > 0 ? action.Scene : request?.Scene ?? action.Scene, stages,
                InvalidClock ? null : input ? 0 : (now - action.Start) * 1000d / frequency,
                request?.Parent ?? 0, input || kind == "commit" ? now - origin : (request?.Input ?? action.LastInput) - origin));
            return now;
        }
    }

    public void Dispose() {
        Current?.End("incomplete", "dock-unloaded");
        lock (gate) {
            if (closed) return;
            closed = true;
            file?.Finish(InvalidClock);
        }
    }
}

internal sealed class DockAction(DockTrace owner, int id, string kind) {
    internal int Id { get; } = id;
    internal string Kind { get; } = kind;
    internal long Start, LastInput;
    internal DockScene Scene { get; private set; }
    internal bool Done { get; private set; }
    internal int First { get; private set; }
    internal int LastFrame { get; private set; }
    private DockRequest primaryRequest;
    internal int BaseRequest => primaryRequest?.Id ?? 0;
    internal void Commit() {
        LastFrame = 0;
        primaryRequest = null;
        LastInput = owner.Emit(this, "commit");
    }
    // A whole-disk Moon render has no viewport crop. Keep its input and request
    // identity while WPF lays out the new controls. Record the layout tick separately.
    internal bool TryReflow(DockScene scene) {
        if (Done || First != 0 || scene is not { Body: "Lunar", Width: > 0, Height: > 0 }
            || !(scene.Mode is "photo" or "map" ||
                 (scene.Mode is "globe-photo" or "globe-map" && scene.CameraToken > 0))
            || primaryRequest is not { Lane: "lunar" } || !primaryRequest.Matches(scene)) return false;
        Scene = scene;
        owner.Emit(this, "scene", reason: "viewport-reflow");
        return true;
    }
    internal void Bind(DockScene scene) {
        if (Done || Scene == scene) return;
        Scene = scene;
        owner.Emit(this, "scene");
    }
    internal DockRequest Request(string lane, bool primary = false) {
        if (Done) return null;
        var job = owner.Request(this, lane, primary ? 0 : BaseRequest);
        if (primary) {
            primaryRequest = job;
            LastFrame = 0;
        }
        job.Mark("requested");
        return job;
    }
    internal void Apply(DockRequest request, DockStages stages, string source) {
        if (Done || this != owner.Current || (request != null && (request.Action != this ||
            !request.Matches(Scene) || (request.Parent == 0 ? request.Id : request.Parent) != BaseRequest))) {
            owner.Emit(this, "failed", request, reason: "stale-apply");
            Done = true;
            Settled = false;
            return;
        }
        LastFrame = owner.NextFrame();
        owner.Emit(this, First == 0 ? "first" : "applied", request, LastFrame, source, stages);
        if (First == 0) First = LastFrame;
    }
    private int composed;
    internal bool Compose(int frame) {
        if (composed == frame) return false;
        if (frame == 0 || frame != LastFrame || this != owner.Current || (Done && !Settled)) return false;
        composed = frame;
        owner.Emit(this, "composition-proxy", frame: frame, reason: "wpf-rendering");
        return true;
    }
    internal bool Settled { get; private set; }
    internal void Settle() {
        if (Done || LastFrame == 0 || owner.Current != this) return;
        Settled = true;
        End("settled", "ui-applied");
    }
    internal void End(string outcome, string reason) {
        if (Done) return;
        Done = true;
        owner.Emit(this, outcome, frame: LastFrame, reason: reason);
    }
}

internal sealed class DockRequest(DockTrace owner, DockAction action, int id, string lane, int parent) {
    internal DockAction Action { get; } = action;
    internal DockScene Scene { get; } = action.Scene;
    internal int Id { get; } = id;
    internal string Lane { get; } = lane;
    internal int Parent { get; } = parent;
    internal long Input { get; } = action.LastInput;
    // The full lunar disk is independent of viewport size. Its initial request can precede WPF layout.
    internal bool Matches(DockScene scene) => Scene == scene || (Lane == "lunar" && Scene != null && scene != null
        && Scene with { Width = scene.Width, Height = scene.Height } == scene);
    internal void Mark(string kind) => owner.Emit(Action, kind, this);
    internal void Discard(bool cancelled) => Mark(cancelled ? "cancelled" : "discarded");
    internal void Failed() {
        Mark("render-error");
        if ((Parent == 0 ? Id : Parent) == Action.BaseRequest) Action.End("failed", "renderer-error");
    }
}

// One non-blocking producer queue per dock. A missing footer or a .partial file cannot be a complete trace.
internal sealed class DockTraceFile {
    private readonly Channel<DockEvent> queue;
    private int dropped;
    private bool invalidClock;
    internal volatile bool Failed;
    internal volatile bool Stop;
    internal Task Completion { get; }
    internal DockEvidence Evidence { get; }
    private readonly string session = Guid.NewGuid().ToString("N");
    internal DockTraceFile(string directory, int capacity = 2048, Task ready = null, bool evidence = false) {
        if (evidence) Evidence = new(directory, session,
            Environment.GetEnvironmentVariable("UNPHASED_DOCK_IMAGES") == "1");
        queue = Channel.CreateBounded<DockEvent>(new BoundedChannelOptions(capacity) {
            SingleReader = true, AllowSynchronousContinuations = false
        });
        Completion = Task.Run(async () => {
            if (ready != null) await ready.ConfigureAwait(false);
            await Write(directory).ConfigureAwait(false);
        });
    }
    internal void Append(DockEvent item) {
        if (!queue.Writer.TryWrite(item)) Interlocked.Increment(ref dropped);
    }
    internal void Finish(bool invalid) {
        invalidClock = invalid;
        queue.Writer.TryComplete();
    }
    private async Task Write(string directory) {
        try {
            var path = Path.Combine(directory, "dock-" + session + ".jsonl");
            var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
            using (var stream = new StreamWriter(new FileStream(path + ".partial", FileMode.CreateNew,
                       FileAccess.Write, FileShare.Read))) {
                stream.AutoFlush = true;
                var clock = Stopwatch.Frequency;
                long min = long.MaxValue, last = Stopwatch.GetTimestamp();
                for (int i = 0; i < 1024; i++) {
                    var next = Stopwatch.GetTimestamp();
                    if (next > last) min = Math.Min(min, next - last);
                    last = next;
                }
                stream.WriteLine(JsonSerializer.Serialize(new { version = 1, session, dock = 1, kind = "header",
                    clock = "Stopwatch", frequency = clock, tickMs = 1000d / clock,
                    observedResolutionMs = min == long.MaxValue ? (double?)null : min * 1000d / clock }));
                using var stop = new Timer(_ => {
                    if (File.Exists(Path.Combine(directory, session + ".stop"))) Stop = true;
                }, null, 500, 500);
                await foreach (var item in queue.Reader.ReadAllAsync().ConfigureAwait(false))
                    stream.WriteLine(JsonSerializer.Serialize(item, options));
                stream.WriteLine(JsonSerializer.Serialize(new { kind = "footer", dropped, invalidClock,
                    complete = dropped == 0 && !invalidClock }));
            }
            File.Move(path + ".partial", path);
            if (Evidence != null) await Evidence.Finish(options).ConfigureAwait(false);
        } catch (Exception) {
            // Diagnostics must never propagate a writer failure into the dock or expose a path.
            Failed = true;
            queue.Writer.TryComplete();
        }
    }
}
