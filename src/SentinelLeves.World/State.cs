using System.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace SentinelLeves;

internal sealed partial class State
{
    public int Index;

    public int Done;

    public int Spent;

    public bool Active;

    public bool Seen;

    public bool WaitingOrder;

    public static readonly JsonSerializerOptions Json = new JsonSerializerOptions
    {
        IncludeFields = true,
        IgnoreReadOnlyProperties = true
    };

    public Plan Selected { get; set; } = new Plan();

    public Dictionary<string, Plan> Presets { get; set; } = new Dictionary<string, Plan>();

    public List<ushort> Queue { get; set; } = new List<ushort>();

    public ushort Current
    {
        get
        {
            if (!Active || Index < 0 || Index >= Queue.Count)
            {
                return 0;
            }
            return Queue[Index];
        }
    }

    public void Start(IReadOnlyDictionary<ushort, Entry> rows, uint here)
    {
        ResetRouteCounters();
        ResetSession();
        Queue = Selected.Order(rows, here);
        Index = (Done = (Spent = 0));
        Active = Queue.Count > 0;
        Seen = (WaitingOrder = false);
    }

    public void Accepted(int cost)
    {
        if (!Seen)
        {
            Seen = true;
            if (cost > 0) AcceptedCount++;
            AwaitingAcceptance = 0;
            Spent += Math.Max(0, cost);
        }
    }

    public void Finish()
    {
        NextRoute();
        Index++;
        Done++;
        Seen = (WaitingOrder = false);
        if (Index >= Queue.Count)
        {
            if (Selected.Loop)
            {
                Index = 0;
            }
            else
            {
                Active = false;
            }
        }
    }

    public static State Decode(string json)
    {
        State state = JsonSerializer.Deserialize<State>(json, Json) ?? new State();
        State state2 = state;
        if (state2.Selected == null)
        {
            Plan plan = (state2.Selected = new Plan());
        }
        state.Selected.Normalize();
        state.Stars??=new();
        state.Observed??=new();
        state.Requested??=new();
        state.Support??=new();
        state.StartXp??=new();
        state.BatchId??="";
        state.Excluded??=new();
        if(state.Leveling && (state.Job is <8 or >18 || state.Target is <1 or >255))
            state.Active=false;
        state2 = state;
        if (state2.Queue == null)
        {
            List<ushort> list = (state2.Queue = new List<ushort>());
        }
        state2 = state;
        if (state2.Presets == null)
        {
            Dictionary<string, Plan> dictionary = (state2.Presets = new Dictionary<string, Plan>());
        }
        foreach(var pair in state.Presets.ToArray())
            if(pair.Value==null)state.Presets.Remove(pair.Key); else pair.Value.Normalize();
        if(!state.Selected.Recurring)state.Armed=false;
        if (state.Current == 0 || state.Queue.Count > 250 || state.Done < 0 || state.Spent < 0)
        {
            state.Active = false;
        }
        return state;
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        string text = file + ".new";
        File.WriteAllText(text, JsonSerializer.Serialize(this, Json));
        File.Move(text, file, overwrite: true);
    }
}
