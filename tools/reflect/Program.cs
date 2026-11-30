// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Text.RegularExpressions;
using Mono.Cecil;
// Usage: dotnet run --project tools/reflect [assembly] [member regex]
// Without arguments it inspects the deployed plugin and reports its identity.
var dll = args.Length > 0 ? args[0] : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"NINA\Plugins\3.0.0\Unphased Nights\UnphasedNina.dll");
var asm = AssemblyDefinition.ReadAssembly(dll);
Console.WriteLine("ver=" + asm.Name.Version);
foreach (var ca in asm.MainModule.CustomAttributes) {
    var n = ca.AttributeType.Name;
    if (n == "TargetFrameworkAttribute" || (n == "AssemblyMetadataAttribute" && (string)ca.ConstructorArguments[0].Value == "MinimumApplicationVersion"))
        Console.WriteLine(n + ": " + ca.ConstructorArguments[0].Value + (ca.ConstructorArguments.Count>1 ? " = " + ca.ConstructorArguments[1].Value : ""));
}
if (args.Length > 1) {
    // Report the members matching the regex, to see what a host assembly asks a plugin for.
    foreach (var t in asm.MainModule.GetTypes()) {
        var lines = new List<string>();
        foreach (var m in t.Methods)
            if (Regex.IsMatch(m.Name, args[1])) lines.Add("  m " + m.ReturnType.Name + " " + m.Name + "(" + string.Join(",", m.Parameters.Select(p => p.ParameterType.Name)) + ")");
        foreach (var p in t.Properties)
            if (Regex.IsMatch(p.Name, args[1])) lines.Add("  p " + p.PropertyType.Name + " " + p.Name);
        foreach (var f in t.Fields)
            if (Regex.IsMatch(f.Name, args[1])) lines.Add("  f " + f.FieldType.Name + " " + f.Name);
        if (lines.Count > 0) { Console.WriteLine(t.FullName); foreach (var l in lines) Console.WriteLine(l); }
    }
}
