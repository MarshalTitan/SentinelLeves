using System.Collections.Generic;
using Dalamud.Configuration;
using SentinelCore.UI;

namespace SentinelLeves;

public sealed class Settings : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public int Theme { get; set; } = 2;

    public ObsidianOptions Design { get; set; } = new ObsidianOptions();

    public float WindowOpacity { get; set; } = 1f;

    public List<ushort> Leves { get; set; } = new List<ushort>();

    public int Difficulty { get; set; }

    public int Repeat { get; set; } = 4;

    public int Reserve { get; set; }

    public bool Fly { get; set; }

    public bool FlyOverObstacles { get; set; } = true;

    public bool ManualCombat { get; set; }

    public bool UseBossMod { get; set; }

    public string BossPreset { get; set; } = "";

    public int OpenerAction { get; set; }
}
