// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;

internal static class Program {
    private sealed record Work(string Name, string Staging, string[] Originals);

    [STAThread]
    private static int Main() {
        Console.InputEncoding = Console.OutputEncoding = new UTF8Encoding(false);
        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, args) => {
            args.Cancel = true;
            cancel.Cancel();
        };
        try {
            var work = JsonSerializer.Deserialize<Work>(Console.In.ReadLine() ?? "")
                ?? throw new InvalidDataException("Missing Atlas cache build request.");
            // Load the plug-in's converter code without loading the NINA application or its UI.
            string directory = AppContext.BaseDirectory;
            AssemblyLoadContext.Default.Resolving += (_, name) => {
                if (name.Name is not ("UnphasedCore" or "astronomy")) return null;
                return AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(directory, name.Name + ".dll"));
            };
            var atlas = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(directory, "UnphasedNina.dll"));
            var type = atlas.GetType("Zakfo.Unphased.Features.atlas.LunarArchiveCacheBuilder", throwOnError: true)!;
            var build = type.GetMethod("Build", BindingFlags.Static | BindingFlags.NonPublic)!
                .CreateDelegate<Action<string, string, string[], Action<string>, CancellationToken>>();
            build(work.Name, work.Staging, work.Originals, Console.WriteLine, cancel.Token);
            return 0;
        } catch (Exception error) {
            Console.Error.WriteLine(error.GetBaseException().Message);
            return 1;
        }
    }
}
