namespace SentinelLeves;

public sealed record RunSettings(LeveRoute[] Routes, int Difficulty, int Repeat, int Reserve, bool Fly, string BossPreset, uint OpenerAction, bool Manual = false)
{
    public bool UseRotation
    {
        get
        {
            if (!Manual)
            {
                return !string.IsNullOrWhiteSpace(BossPreset);
            }
            return false;
        }
    }
}
