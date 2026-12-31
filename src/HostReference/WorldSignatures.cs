// This project emits metadata only. The final host binds directly to the
// implementation in SentinelLeves.World, whose members are checked by Verify.
global using World = SentinelLeves.Link.WorldSignatures;
using Dalamud.Plugin.Services;

namespace SentinelLeves.Link;

internal static class WorldSignatures
{
    public static bool Render() => throw new System.NotSupportedException();
    public static void Attach(Plugin p, IDataManager data, IPlayerState ps, IObjectTable list, ITextureProvider texture) => throw new System.NotSupportedException();
    public static void Detach() => throw new System.NotSupportedException();
    public static bool Busy(bool original) => throw new System.NotSupportedException();
    public static uint Assignment(LeveRoute route) => throw new System.NotSupportedException();
    public static uint RangeJob(uint job) => throw new System.NotSupportedException();
    public static void Cancel() => throw new System.NotSupportedException();
    public static bool DenyStart() => throw new System.NotSupportedException();
    public static string PauseReason => throw new System.NotSupportedException();
    public static bool IsPaused => throw new System.NotSupportedException();
    public static void TogglePause() => throw new System.NotSupportedException();
    public static bool Hold() => throw new System.NotSupportedException();
}
