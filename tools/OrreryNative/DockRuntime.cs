// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Windows;

namespace Zakfo.Unphased.Features.planner;

// Share framework and WPF types only. Do not register a process-wide DLL resolver.
internal sealed class DockRuntime : AssemblyLoadContext {
    private delegate (FrameworkElement View, Action<string> Send, IDisposable Lifetime) Factory(
        string folder, string destinations, Action<string> receive, Action<Exception> fail);

    private readonly string root = Path.Combine(Path.GetDirectoryName(typeof(DockRuntime).Assembly.Location), "renderer");
    private readonly Factory open;
    public static readonly DockRuntime Instance = new();
    private DockRuntime() : base("Unphased.Orrery") {
        var entry = LoadFromAssemblyPath(Path.Combine(root,"Unphased.Orrery.dll")).GetType("Entry",true);
        open = entry.GetMethod("Open").CreateDelegate<Factory>();
    }
    protected override Assembly Load(AssemblyName name) {
        string path = Path.Combine(root, Path.GetFileName(name.Name) + ".dll");
        return File.Exists(path) ? LoadFromAssemblyPath(path) : null;
    }
    protected override IntPtr LoadUnmanagedDll(string name) {
        string file = Path.GetFileName(name);
        string path = Path.Combine(root, file.EndsWith(".dll",StringComparison.OrdinalIgnoreCase) ? file : file+".dll");
        return File.Exists(path) ? LoadUnmanagedDllFromPath(path) : IntPtr.Zero;
    }
    public (FrameworkElement View, Action<string> Send, IDisposable Lifetime) Open(
        string folder,string destinations, Action<string> receive, Action<Exception> fail)
        => open(folder,destinations,receive,fail);
}
