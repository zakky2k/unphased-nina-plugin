// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace Zakfo.Unphased.Features.atlas {
    // Test harness only. Worker totals overlap because each row band builds several tiles in parallel.
    internal sealed class LunarWacBuildProfile {
        internal long VerifyInputsTicks, ReadRowsTicks, TileBandTicks, WriteArchiveTicks, ConvertTicks, ValidateAndCommitTicks;
        internal long PixelWorkerTicks, EncodeWorkerTicks;
    }
}
