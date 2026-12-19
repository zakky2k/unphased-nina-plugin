// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Moq;
using NUnit.Framework;
using Zakfo.Unphased.Core;
using Zakfo.Unphased.Features.atlas;
using Zakfo.Unphased.Features.planner;
using Zakfo.Unphased.Features.settings;

namespace Zakfo.Unphased.Tests.Features.planner;

public partial class PlannerPanelWiringTests {
    [Test]
    public void HeldShadowCannotPublishAfterShadowsTurnOff() {
        var profiles = ProfilesWithNoSite();
        using var settings = new PluginSettings(profiles, Path.Combine(TestEnvironment.Root, "shadow-ownership.json"));
        settings.Initialize();
        settings.SiteLatOverride = "50.0755";
        settings.SiteLonOverride = "14.4378";
        var panel = new PlannerDockableVM(profiles,
            new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object, null, settings);
        var atlas = Only<LunarAtlasView>(Panel(panel));
        var held = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var published = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        atlas.BeforeShadowPublication = () => {
            held.TrySetResult(true);
            return release.Task;
        };
        atlas.ShadowPublication = accepted => published.TrySetResult(accepted);
        try {
            panel.ShowAtlasCommand.Execute(null);
            AwaitFrame(held.Task, atlas.Dispatcher);
            atlas.ShadowLevel.Value = 0;
            var before = atlas.Map.ShadowMask;
            release.TrySetResult();
            Assert.That(AwaitFrame(published.Task, atlas.Dispatcher), Is.False);
            Assert.That(atlas.Map.ShadowMask, Is.SameAs(before));
        } finally {
            atlas.BeforeShadowPublication = null;
            atlas.ShadowPublication = null;
            release.TrySetResult();
            panel.ShowPlannerCommand.Execute(null);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void HeldFrameCannotPublishAfterBodySwitch(bool startMars) {
        PluginSettings.Shared?.Dispose();
        var panel = new PlannerDockableVM(ProfilesWithNoSite(),
            new Mock<NINA.Equipment.Interfaces.Mediator.ITelescopeMediator>().Object);
        using var settings = panel.AtlasSettings;
        settings.SiteLatOverride = "50.0755";
        settings.SiteLonOverride = "14.4378";
        var atlas = Only<LunarAtlasView>(Panel(panel));
        atlas.MarsFolder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var held = new TaskCompletionSource<ViewerRenderOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var replacement = new TaskCompletionSource<ViewerRenderOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldPublication = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var initial = new TaskCompletionSource<ViewerRenderOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldTime = new DateTimeOffset(2026, 12, 13, 6, 0, 0, TimeSpan.Zero);
        var newTime = oldTime.AddHours(1);
        string oldBody = startMars ? "mars" : "lunar";
        string newBody = startMars ? "lunar" : "mars";
        atlas.BeforeFramePublication = outcome =>
            outcome.Request.Body == oldBody && outcome.Request.Instant == oldTime && held.TrySetResult(outcome)
                ? released.Task : Task.CompletedTask;
        atlas.FramePublication = (outcome, accepted) => {
            if (accepted && outcome.Request.Body == "lunar")
                initial.TrySetResult(outcome);
            if (held.Task.IsCompletedSuccessfully && outcome.Request.Id == held.Task.Result.Request.Id)
                oldPublication.TrySetResult(accepted);
            if (accepted && outcome.Request.Body == newBody && outcome.Request.Instant == newTime)
                replacement.TrySetResult(outcome);
        };
        try {
            panel.ShowAtlasCommand.Execute(null);
            if (startMars) {
                AwaitFrame(initial.Task, atlas.Dispatcher);
                atlas.SwitchBody(true);
            }
            panel.AtlasInstant = oldTime;
            var old = AwaitFrame(held.Task, atlas.Dispatcher);

            atlas.SwitchBody(!startMars);
            panel.AtlasInstant = newTime;
            var current = AwaitFrame(replacement.Task, atlas.Dispatcher);
            var image = atlas.Detail.Source;
            var surface = atlas.Surface.Source;
            var console = (panel.AtlasConsoleRa, panel.AtlasConsolePhase);
            var camera = (panel.AtlasZoom, atlas.CapturePrintJob()?.Reference);
            released.TrySetResult();

            bool staleApplied = AwaitFrame(oldPublication.Task, atlas.Dispatcher);
            TestContext.Progress.WriteLine($"Held {old.Request.Id} {oldBody} {old.Request.CacheId}. "
                + $"Accepted {current.Request.Id} {newBody} {current.Request.CacheId}. Stale applied: {staleApplied}.");
            Assert.Multiple(() => {
                Assert.That(staleApplied, Is.False, "Held frame was published after the body switch");
                Assert.That(current.Request.Id, Is.Not.EqualTo(old.Request.Id));
                Assert.That(current.Request.CacheId, Is.Not.Empty);
                Assert.That(atlas.Detail.Source, Is.SameAs(image));
                Assert.That(atlas.Surface.Source, Is.SameAs(surface));
                Assert.That((panel.AtlasConsoleRa, panel.AtlasConsolePhase), Is.EqualTo(console));
                Assert.That((panel.AtlasZoom, atlas.CapturePrintJob()?.Reference), Is.EqualTo(camera));
                Assert.That(panel.AtlasTitle, Is.EqualTo(startMars ? "Lunar Atlas" : "Mars Atlas"));
            });
        } finally {
            atlas.BeforeFramePublication = null;
            atlas.FramePublication = null;
            released.TrySetResult();
        }
    }

    private static T AwaitFrame<T>(Task<T> signal, Dispatcher dispatcher) {
        var bounded = signal.WaitAsync(TimeSpan.FromSeconds(15));
        if (!bounded.IsCompleted) {
            var frame = new DispatcherFrame();
            _ = bounded.ContinueWith(_ => dispatcher.BeginInvoke(new Action(() => frame.Continue = false)),
                CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            Dispatcher.PushFrame(frame);
        }
        return bounded.GetAwaiter().GetResult();
    }
}
