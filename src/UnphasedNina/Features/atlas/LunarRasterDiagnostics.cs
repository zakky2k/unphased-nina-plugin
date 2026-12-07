// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Runtime.CompilerServices;

namespace Zakfo.Unphased.Features.atlas;

internal static class LunarRasterDiagnostics {
    internal static Action<string> StandaloneReport { private get; set; }

    internal static void Error(string message, Exception error) {
        if (StandaloneReport is { } report) report($"{message} {error.Message}");
        else NinaError(message, error);
    }

    // Keep NINA.Core out of the standalone cache helper's method dependencies.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void NinaError(string message, Exception error) => NINA.Core.Utility.Logger.Error(message, error);
}
