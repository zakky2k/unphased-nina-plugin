// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using NUnit.Framework;
using Zakfo.Unphased.Features.atlas;

namespace UnphasedNina.Tests.Features.atlas;

public class LunarGpuRetryTests {
    [Test]
    public void SameAdapterCanRecoverWithOrWithoutAnInterveningRequest() {
        var before = LunarGpuPhoto.Availability.At("Vulkan AMD", 0, 100);
        var waiting = LunarGpuPhoto.Availability.At("Vulkan AMD", 5100, 5099);
        var recovered = LunarGpuPhoto.Availability.At("Vulkan AMD", 5100, 5100);
        Assert.That(waiting.Adapter, Is.Null);
        Assert.That(waiting, Is.EqualTo(LunarGpuPhoto.Availability.At(null, 5100, 200)));
        Assert.That(recovered.Adapter, Is.EqualTo(before.Adapter));
        Assert.That(recovered, Is.Not.EqualTo(before));
        Assert.That(recovered, Is.Not.EqualTo(waiting));
        Assert.That(recovered, Is.EqualTo(LunarGpuPhoto.Availability.At("Vulkan AMD", 5100, 7200)));
    }

    [Test]
    public void SameViewWaitsForEnoughTileMemoryAndKeepsPolicyFallbacks() {
        Assert.That(LunarViewerRenderer.RetryPhotoBudget(null, 512), Is.False);
        Assert.That(LunarViewerRenderer.RetryPhotoBudget(new LunarGpuPhotoStatistics(), 0), Is.False);
        Assert.That(LunarViewerRenderer.RetryPhotoBudget(new LunarGpuPhotoStatistics(), 128), Is.True);
        var limited = new LunarGpuPhotoStatistics(60, 0, MemoryLimitMiB: 32);
        Assert.That(LunarViewerRenderer.RetryPhotoBudget(limited, 59), Is.False);
        Assert.That(LunarViewerRenderer.RetryPhotoBudget(limited, 60), Is.True);
        Assert.That(LunarViewerRenderer.RetryPhotoBudget(limited with { MemoryLimitMiB = 64 }, 512), Is.False);
    }
}
