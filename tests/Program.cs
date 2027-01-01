using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.Json;

if (args.Length != 2) throw new ArgumentException("Expected package and Dalamud directories.");
var stage = Path.GetFullPath(args[0]);
var api = Path.GetFullPath(args[1]);
foreach (var name in new[] { "Dalamud", "FFXIVClientStructs", "InteropGenerator.Runtime",
    "Lumina", "Lumina.Excel", "Dalamud.Bindings.ImGui", "HexaGen.Runtime", "CommunityToolkit.HighPerformance" })
{
    var path = Path.Combine(api, name + ".dll");
    if (File.Exists(path)) Assembly.LoadFrom(path);
}
foreach (var name in new[] { "SentinelCore", "SentinelCore.UI" })
    Assembly.LoadFrom(Path.Combine(stage, name + ".dll"));
var version = System.Xml.Linq.XDocument.Load("src/Directory.Build.props").Descendants("Version").Single().Value;
var plugins = new[] { "SentinelLeves", "SentinelLeves.World" }
    .Select(name => Assembly.LoadFrom(Path.Combine(stage, name + ".dll"))).ToArray();
if (plugins[0].GetType("SentinelLeves.Plugin", true) is not { IsPublic: true } ||
    plugins[1].GetType("SentinelLeves.World", true) is not { IsPublic: true })
    throw new InvalidDataException("Missing plugin entry points");

var hooks = new HashSet<string>(StringComparer.Ordinal);
foreach (var assembly in plugins)
{
    if (assembly.GetName().Version?.ToString() != version ||
        assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version != version ||
        assembly.GetCustomAttribute<System.Diagnostics.DebuggableAttribute>()?.IsJITOptimizerDisabled == true ||
        assembly.GetReferencedAssemblies().Any(r=>r.Name!.StartsWith("System.") && r.Version?.Major>10))
        throw new InvalidDataException("Assembly version, release mode or framework mismatch");
    using var pe = new PEReader(File.OpenRead(assembly.Location));
    var metadata = pe.GetMetadataReader();
    var count = 0;
    foreach (var h in metadata.MemberReferences)
    {
        var member = metadata.GetMemberReference(h);
        if (member.Parent.Kind != HandleKind.TypeReference) continue;
        var owner = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        var ns = metadata.GetString(owner.Namespace);
        if (!ns.StartsWith("Sentinel",StringComparison.Ordinal)) continue;
        var target = assembly.ManifestModule.ResolveMember(MetadataTokens.GetToken(h));
        if (target == null || target.Module.Assembly.GetName().Name is not
            ("SentinelCore" or "SentinelCore.UI" or "SentinelLeves" or "SentinelLeves.World"))
            throw new InvalidDataException("Unresolved plugin or Core reference");
        if (target.DeclaringType?.FullName == "SentinelLeves.World") hooks.Add(target.Name);
        count++;
    }
    int compiled=0;
    foreach (var type in assembly.GetTypes())
    {
        if (type.ContainsGenericParameters) continue;
        const BindingFlags flags = BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly;
        foreach (var method in type.GetMethods(flags).Cast<MethodBase>().Concat(type.GetConstructors(flags)))
        {
            if (method.ContainsGenericParameters || method.IsAbstract || method.GetMethodBody()==null) continue;
            try { System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(method.MethodHandle); }
            catch (Exception ex) { throw new InvalidDataException($"JIT failed in {type.Name}.{method.Name}",ex); }
            compiled++;
        }
    }
    if (count==0 || compiled==0) throw new InvalidDataException("No integration methods");
    Console.WriteLine($"Verified {assembly.GetName().Name}, {count} cross-assembly references and {compiled} method bodies.");
}
foreach (var name in new[] { "Attach", "Detach", "Hold", "Cancel", "DenyStart", "Render", "Assignment", "RangeJob", "Busy" })
    if (!hooks.Contains(name)) throw new InvalidDataException("Missing Leves hook "+name);
var directory = Assembly.LoadFrom(Path.Combine(stage,"SentinelCore.dll")).GetType("SentinelCore.Ipc.HubDirectory",true)!;
if (directory.GetMethod("Find")!.Invoke(null,new object[]{"SentinelLeves"}) == null)
    throw new InvalidDataException("Missing Hub registration");
Parity.Check(stage, ".deps/baseline");

var settingsType = plugins[0].GetType("SentinelLeves.Settings", true)!;
var obstacleFlight = settingsType.GetProperty("FlyOverObstacles")!;
var longFlight = settingsType.GetProperty("Fly")!;
foreach (bool longTrips in new[] { false, true })
{
    var config = JsonSerializer.Deserialize(JsonSerializer.Serialize(new { Fly = longTrips }), settingsType)!;
    if (obstacleFlight.GetValue(config) is not true)
        throw new InvalidDataException("Missing obstacle flight default for an existing configuration.");
    foreach (bool enabled in new[] { false, true })
    {
        obstacleFlight.SetValue(config, enabled);
        config = JsonSerializer.Deserialize(JsonSerializer.Serialize(config, settingsType), settingsType)!;
        if ((bool)obstacleFlight.GetValue(config)! != enabled || (bool)longFlight.GetValue(config)! != longTrips)
            throw new InvalidDataException("Obstacle and long-trip flight settings must persist independently.");
    }
}
Console.WriteLine("Obstacle flight default and independent preference round trips passed.");

// Reject partial/wrong-height routes, including corrupt intermediate vertices.
var complete = plugins[0].GetType("SentinelLeves.Navigation", true)!
    .GetMethod("CompletePath", BindingFlags.NonPublic | BindingFlags.Static)!;
var goal = new System.Numerics.Vector3(4, 11, 6);
bool ValidPath(params System.Numerics.Vector3[] path) =>
    (bool)complete.Invoke(null, [path.ToList(), goal])!;
if (!ValidPath(goal) || !ValidPath(goal with { Y=9 }) ||
    ValidPath() || ValidPath(goal with { Y=8.99f }) ||
    ValidPath(goal with { X=float.NaN }, goal) || ValidPath(goal with { Z=float.PositiveInfinity }))
    throw new InvalidDataException("Leve path safety regression");
Console.WriteLine("MTR route endpoint, elevation, partial and invalid waypoint tests passed.");

var ui = Assembly.LoadFrom(Path.Combine(stage,"SentinelCore.UI.dll"));
var dependency = ui.GetType("SentinelCore.Navigation.MtrDependency", true)!;
var evaluate = dependency.GetMethod("Evaluate")!;
foreach (var (known, installed, loaded, major, label, hint) in new[]
{
    (true, false, false, 0, "Copy Puni.sh repository", "Install"),
    (true, true, false, 2, "Open Settings", "Enable"),
    (true, true, true, 1, "Open Settings", "Update"),
    (true, true, true, 2, "Open Settings", ""),
    (false, false, false, 0, (string?)null, ""),
})
{
    var state = evaluate.Invoke(null, [known, installed, loaded, installed ? new Version(major, 0) : null])!;
    var guidance = (string)dependency.GetProperty("Guidance")!.GetValue(state)!;
    if ((string?)dependency.GetProperty("ActionLabel")!.GetValue(state) != label ||
        (bool)dependency.GetProperty("ShowRepository")!.GetValue(state)! != (known && !installed) ||
        (hint.Length > 0 ? !guidance.Contains(hint) : guidance.Length > 0))
        throw new InvalidDataException($"Incorrect MTR dependency action for {known}/{installed}/{loaded}/{major}.");
}
Console.WriteLine("MTR missing, disabled, outdated, loaded and unavailable UI checks passed.");
LeveSurfaceTests.Run(plugins[1].GetType("SentinelLeves.World", true)!, ui);
