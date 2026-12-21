using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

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
var file = Path.Combine(stage, "SentinelLeves.dll");
var assembly = Assembly.LoadFrom(file);
if (assembly.GetName().Version?.ToString() != "0.1.1.8" ||
    assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version != "0.1.1.8" ||
    assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion != "0.1.1.8")
    throw new InvalidDataException("Wrong release version");

using var pe = new PEReader(File.OpenRead(file));
var m = pe.GetMetadataReader();
var count = 0;
foreach (var h in m.MemberReferences)
{
    var member = m.GetMemberReference(h);
    if (member.Parent.Kind != HandleKind.TypeReference) continue;
    var owner = m.GetTypeReference((TypeReferenceHandle)member.Parent);
    if (!m.GetString(owner.Namespace).StartsWith("SentinelCore", StringComparison.Ordinal)) continue;
    var target = assembly.ManifestModule.ResolveMember(MetadataTokens.GetToken(h));
    if (target is null || target.Module.Assembly.GetName().Name is not ("SentinelCore" or "SentinelCore.UI"))
        throw new InvalidDataException("Incompatible shared UI");
    count++;
}
if (count != 60) throw new InvalidDataException("Unexpected API dependencies");
Console.WriteLine($"Verified {count} SentinelCore member references in the packaged plugin.");
