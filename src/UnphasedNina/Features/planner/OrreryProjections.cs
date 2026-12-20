// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System.IO;
using System.Reflection;
using System.Runtime.Loader;

namespace Zakfo.Unphased.Features.planner;

// N.I.N.A. can load WebView2 WPF before loading plugins. Its context cannot
// see the Windows projections in our plugin context, even after we load them.
internal sealed class OrreryProjections : IDisposable {
    private readonly AssemblyLoadContext consumer;
    private readonly Dictionary<string, Assembly> bindings = new(StringComparer.OrdinalIgnoreCase);

    private OrreryProjections(AssemblyLoadContext consumer) => this.consumer = consumer;

    internal static OrreryProjections Connect(Assembly wpf, Assembly plugin) {
        var consumer = AssemblyLoadContext.GetLoadContext(wpf);
        var local = AssemblyLoadContext.GetLoadContext(plugin);
        var scope = new OrreryProjections(consumer);
        var references = wpf.GetReferencedAssemblies();
        foreach (var name in new[] { "WinRT.Runtime", "Microsoft.Windows.SDK.NET" }) {
            var request = references.FirstOrDefault(r => r.Name == name);
            if (request == null) continue;
            var existing = consumer.Assemblies.FirstOrDefault(a => a.GetName().Name == name);
            // An earlier failed bind may remain cached even after a compatible
            // assembly is loaded by path. Offer that same instance on retry.
            if (existing != null && Compatible(request, existing.GetName())) {
                scope.bindings.Add(request.FullName, existing);
                continue;
            }
            var projection = local.Assemblies.FirstOrDefault(a => a.GetName().Name == name);
            if (projection == null) {
                var path = Path.Combine(Path.GetDirectoryName(plugin.Location), name + ".dll");
                RequireCompatible(request, AssemblyName.GetAssemblyName(path));
                projection = local.LoadFromAssemblyPath(path);
            }
            RequireCompatible(request, projection.GetName());
            scope.bindings.Add(request.FullName, projection);
        }

        // Only bridge the exact WebView2 references. Exercise resolution here
        // while OpenAsync can still report errors, before WPF layout callbacks.
        if (scope.bindings.Count != 0) consumer.Resolving += scope.ResolveOrreryProjection;
        try {
            foreach (var request in references.Where(r => scope.bindings.ContainsKey(r.FullName)))
                RequireCompatible(request, consumer.LoadFromAssemblyName(request).GetName());
            return scope;
        } catch {
            scope.Dispose();
            throw;
        }
    }

    private static bool Compatible(AssemblyName request, AssemblyName actual) =>
        string.Equals(request.Name, actual.Name, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(request.CultureName, actual.CultureName, StringComparison.OrdinalIgnoreCase) &&
        (request.GetPublicKeyToken() ?? []).SequenceEqual(actual.GetPublicKeyToken() ?? []) &&
        actual.Version >= request.Version;

    private static void RequireCompatible(AssemblyName request, AssemblyName actual) {
        if (!Compatible(request, actual))
            throw new FileLoadException($"Expected {request.FullName} or newer. Found {actual.FullName}.");
    }

    private Assembly ResolveOrreryProjection(AssemblyLoadContext context, AssemblyName request) =>
        bindings.GetValueOrDefault(request.FullName);

    public void Dispose() => consumer.Resolving -= ResolveOrreryProjection;
}
