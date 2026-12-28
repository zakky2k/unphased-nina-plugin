// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace Zakfo.Unphased.Features.atlas;

// Only explicit DXGI device-removed, hung, reset or internal driver errors
// disable a saved host option. A transient dispatch failure can be retried.
internal static class LunarGpuErrors {
    internal static bool IsDriverFailure(int hr) => (uint)hr is 0x887a0005 or 0x887a0006 or 0x887a0007 or 0x887a0020;
}
