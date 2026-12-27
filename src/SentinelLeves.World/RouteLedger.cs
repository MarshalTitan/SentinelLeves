using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace SentinelLeves;

// A separate character-local record. No client identity, chat or provider text
// goes into the file. Unknown timing stays distinct from a very short run.
internal enum RouteOutcome
{
    LocalReward, FieldReward, AssistedReward,
    Retry, MissingReceipt, Interrupted, Skipped, ReportedFailure
}

internal enum RoutePart { None, Pickup, Journey, Activation, Objective, Delivery, Reward }

internal sealed record RouteSample(ushort Id, long At, RouteOutcome Result, RoutePart Part, int Seconds)
{
    internal bool Confirmed => Result is RouteOutcome.LocalReward or RouteOutcome.FieldReward or RouteOutcome.AssistedReward;
}

internal sealed record RouteStats(int Receipts, int RetryEvents, int Interruptions, int ReportedFailures,
    int Timed, double MedianSeconds, int BestSeconds)
{
    internal static RouteStats From(IEnumerable<RouteSample> source)
    {
        var rows = source.ToArray();
        var durations = rows.Where(x => x.Confirmed && x.Seconds > 0).Select(x => x.Seconds).Order().ToArray();
        int n = durations.Length;
        double median = n == 0 ? 0 : (durations[(n - 1) / 2] + durations[n / 2]) / 2d;
        return new(rows.Count(x => x.Confirmed), rows.Count(x => x.Result == RouteOutcome.Retry),
            rows.Count(x => x.Result is RouteOutcome.Interrupted or RouteOutcome.MissingReceipt),
            rows.Count(x => x.Result == RouteOutcome.ReportedFailure), n, median, durations.FirstOrDefault());
    }
}

internal sealed record GilOffer(uint Currency, int Cost, int Yield);

internal sealed class RouteLedger
{
    internal const int Capacity = 1000;

    // Keep the optimization of the leve route distinct from the acquisition
    // strategy of each linked Workshop order. A no-spending choice wins.
    internal static int MaterialMode(int objective,int selected) =>
        objective==4 || selected==6 ? 6 :
        selected is >=1 and <=7 ? selected :
        objective switch { 1=>5, 3=>4, _=>0 };
    internal static bool MayBuy(bool approved,int budget,int objective,int selected) =>
        approved && budget>0 && MaterialMode(objective,selected)!=6;

    internal static decimal? VendorEstimate(int needed,int held,int reserve,IEnumerable<GilOffer> offers)
    {
        if(needed<0 || held<0 || reserve<0)return null;
        return Price(Math.Max(0,needed-Math.Max(0,held-reserve)),-1,-1,offers);
    }
    public int Schema { get; set; } = 1;
    public List<RouteSample> History { get; set; } = new();
    public Dictionary<uint, int> Prices { get; set; } = new();
    public Dictionary<ushort, int> Minutes { get; set; } = new();

    private readonly Dictionary<ushort, long> started = new();
    private readonly HashSet<(ushort, RouteOutcome, RoutePart)> seen = new();
    private readonly Dictionary<ushort, RouteStats> cached = new();

    internal RouteStats Stats(ushort id)
    {
        if (!cached.TryGetValue(id, out var sample))
            cached[id] = sample = RouteStats.From(History.Where(s => s.Id == id));
        return sample;
    }

    internal void ResetTimers()
    {
        seen.Clear();
        started.Clear();
    }

    internal void Begin(ushort id, long tick)
    {
        if (id != 0) started.TryAdd(id, tick);
    }

    internal bool Note(ushort id, long timestamp, long tick, RouteOutcome outcome, RoutePart part = RoutePart.None)
    {
        if (id == 0 || timestamp <= 0) return false;
        if ((outcome is RouteOutcome.Retry or RouteOutcome.Interrupted or RouteOutcome.MissingReceipt)
            && !seen.Add((id, outcome, part))) return false;
        int seconds = 0;
        if (outcome is RouteOutcome.LocalReward or RouteOutcome.FieldReward or RouteOutcome.AssistedReward)
        {
            if (started.Remove(id, out var start) && tick - start is >= 1000 and <= 86400000)
                seconds = (int)((tick - start) / 1000);
            seen.RemoveWhere(x => x.Item1 == id);
        }
        if (History.Count >= Capacity)
        {
            cached.Remove(History[0].Id);
            History.RemoveAt(0);
        }
        History.Add(new(id, timestamp, outcome, part, seconds));
        cached.Remove(id);
        return true;
    }

    internal double Duration(ushort id) =>
        Minutes.TryGetValue(id, out var minutes) ? minutes * 60d : Stats(id).MedianSeconds;

    internal static double? Rate(uint baseReward, double divisor) =>
        baseReward == 0 || divisor <= 0 ? null : baseReward / divisor;

    // Recommendations use current plan limits. Existing journal entries already
    // cost their allowance and should never be charged again in a forecast.
    internal static long? CapAt(int held, long next, long now)
    {
        if (held is < 0 or > 100 || now < 0) return null;
        if (held == 100) return now;
        if (next <= now || next - now > 43200) return null;
        return next + ((99 - held) / 3) * 43200L;
    }

    internal static decimal? Price(int units, int manual, int estimate, IEnumerable<GilOffer> offers)
    {
        if (units < 0) return null;
        if (units == 0) return 0m;
        if (manual >= 0) return (decimal)units * manual;
        if (estimate > 0) return (decimal)units * estimate;
        decimal? lowest = null;
        foreach (var offer in offers)
        {
            if (offer is not { Currency: 1, Cost: > 0, Yield: > 0 }) continue;
            var total = ((units - 1) / offer.Yield + 1) * (decimal)offer.Cost;
            if (lowest == null || total < lowest.Value) lowest = total;
        }
        return lowest;
    }

    internal static RouteLedger Read(string file)
    {
        if (!File.Exists(file)) return new();
        if (new FileInfo(file).Length > 1024 * 1024) throw new InvalidDataException();
        var saved = JsonSerializer.Deserialize<RouteLedger>(File.ReadAllText(file)) ?? throw new InvalidDataException();
        if (saved.Schema != 1 || saved.History is null || saved.History.Count > Capacity ||
            saved.History.Any(x => x == null || x.Id == 0 || x.At is < 1 or > 253402214399L ||
                x.Seconds is < 0 or > 86400 || !Enum.IsDefined(x.Result) || !Enum.IsDefined(x.Part)) ||
            saved.Prices is null || saved.Prices.Any(x => x.Key == 0 || x.Value is < 0 or > 999999999) ||
            saved.Minutes is null || saved.Minutes.Any(x => x.Key == 0 || x.Value is < 1 or > 1440))
            throw new InvalidDataException();
        return saved;
    }

    internal void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        string temp = file + "." + Environment.ProcessId + ".new";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(this));
            File.Move(temp, file, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
