using System.Collections;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;

// The original assemblies are test inputs only. Never load a plugin instance or touch the game.
internal static class Parity
{
    private sealed class Original(string root) : AssemblyLoadContext("Leves baseline")
    {
        protected override Assembly? Load(AssemblyName name) => name.Name switch
        {
            "SentinelLeves" or "SentinelLeves.World" or "SentinelCore" or "SentinelCore.UI" =>
                LoadFromAssemblyPath(Path.Combine(root, name.Name + ".dll")),
            _ => null // Share the runtime and the verifier's preloaded Dalamud references.
        };
    }

    public static void Check(string stage, string baseline)
    {
        stage = Path.GetFullPath(stage);
        baseline = Path.GetFullPath(baseline);
        foreach (var (dll, expected) in new[] {
            ("SentinelLeves", "edbb8d10136965d1ec6934e4cf6afacab02ac2112b03199a9a258e15595a4c7d"),
            ("SentinelLeves.World", "ede48591da0cb24ee220dd9a3c387e30a765358c70bb4499d1bca8c067f34481") })
        {
            var bytes = File.ReadAllBytes(Path.Combine(baseline, dll + ".dll"));
            if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Unexpected comparison input " + dll);
        }

        // Load the test adapter in the same context as each ILeveClient interface.
        // This prevents runtime-generated DispatchProxy types from crossing contexts.
        var old = new Original(baseline);
        var adapter = old.LoadFromAssemblyPath(typeof(Parity).Assembly.Location);
        string[] reference;
        using (old.EnterContextualReflection())
            reference = (string[])adapter.GetType(typeof(Parity).FullName!, true)!
                .GetMethod(nameof(Exercise))!.Invoke(null, [baseline])!;
        var candidate = Exercise(stage);
        var current = new DecisionTrace(Assembly.LoadFrom(Path.Combine(stage, "SentinelLeves.dll")),
            Assembly.LoadFrom(Path.Combine(stage, "SentinelLeves.World.dll")), new());
        current.DeliveryRecovery();
        current.MovementRecovery();
        var known = candidate.Where(x => x.StartsWith("API ")).ToHashSet();
        var contracts = reference.Where(x => x.StartsWith("API ")).ToArray();
        foreach (var api in contracts)
            if (!known.Contains(api)) throw new InvalidDataException("Missing original " + api);

        var before = reference.Where(x => !x.StartsWith("API ")).ToArray();
        var after = candidate.Where(x => !x.StartsWith("API ")).ToArray();
        for (int i = 0; i < Math.Max(before.Length, after.Length); i++)
            if (before.ElementAtOrDefault(i) != after.ElementAtOrDefault(i))
                throw new InvalidDataException($"Decision {i} differs from 0.2.0.0. Expected {before.ElementAtOrDefault(i)}, got {after.ElementAtOrDefault(i)}");
        Console.WriteLine($"Parity passed against 0.2.0.0: {contracts.Length} API contracts, {before.Length} decisions and observations, including {before.Count(x => x.StartsWith("workflow tick"))} simulated workflow ticks.");
    }

    public static string[] Exercise(string directory)
    {
        var context = AssemblyLoadContext.GetLoadContext(typeof(Parity).Assembly)!;
        Assembly Load(string name)
        {
            var path = Path.Combine(directory, name + ".dll");
            var assembly = context.Assemblies.SingleOrDefault(a => a.GetName().Name == name)
                           ?? context.LoadFromAssemblyPath(path);
            if (!string.Equals(assembly.Location, path, StringComparison.OrdinalIgnoreCase) ||
                AssemblyLoadContext.GetLoadContext(assembly) != context)
                throw new InvalidDataException("Test assembly is outside its expected context: " + name);
            return assembly;
        }

        var host = Load("SentinelLeves");
        var world = Load("SentinelLeves.World");
        var checks = new List<string>();
        foreach (var assembly in new[] { host, world })
        foreach (var type in assembly.GetExportedTypes())
        {
            string label = $"API {assembly.GetName().Name} {type.FullName}";
            checks.Add(label + " : " + type.BaseType);
            foreach (var iface in type.GetInterfaces()) checks.Add(label + " implements " + iface);
            const BindingFlags flags = BindingFlags.DeclaredOnly | BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public;
            foreach (var m in type.GetMethods(flags).Cast<MethodBase>().Concat(type.GetConstructors(flags)))
            {
                var defaults = string.Join(",", m.GetParameters().Select(p => p.HasDefaultValue ? "=" + p.DefaultValue : "-"));
                checks.Add($"{label} {m.IsStatic} {m} {defaults}");
            }
            foreach (var field in type.GetFields(flags))
                checks.Add($"{label} {field} {field.IsStatic} {field.IsInitOnly} {(field.IsLiteral ? field.GetRawConstantValue() : null)}");
        }
        var tests = new DecisionTrace(host, world, checks);
        tests.Configuration();
        tests.Planning();
        tests.Field();
        foreach (string scenario in new[] { "normal", "manual", "active", "suspended", "limited", "receipt", "blocked", "noOffers", "cancel", "invalid" })
            tests.Batch(scenario);
        return checks.ToArray();
    }

    private sealed class Clock : TimeProvider
    {
        public long Ms;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Ms;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddMilliseconds(Ms);
    }

    private delegate int SelectSlot(ReadOnlySpan<(bool Hq, int Available)> options, int count, bool require, bool prefer);

    private sealed class DecisionTrace(Assembly host, Assembly world, List<string> trace)
    {
        private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
        private Type T(string name) => host.GetType("SentinelLeves." + name) ?? world.GetType("SentinelLeves." + name, true)!;
        private object New(string name, params object?[] args) =>
            Activator.CreateInstance(T(name), BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, args, CultureInfo.InvariantCulture)!;
        private Array Many(string name, params object[] items)
        {
            var result = Array.CreateInstance(T(name), items.Length);
            for (int i = 0; i < items.Length; ++i) result.SetValue(items[i], i);
            return result;
        }
        private object? Call(object owner, string name, params object?[] args)
        {
            var type = owner is string key ? T(key) : owner.GetType();
            var method = type.GetMethod(name, Any) ?? throw new MissingMethodException(type.Name, name);
            return method.Invoke(owner is string ? null : owner, args);
        }
        private static object? Get(object owner, string name)
        {
            var type = owner.GetType();
            if (type.GetField(name, Any) is { } field) return field.GetValue(owner);
            return (type.GetProperty(name, Any) ?? throw new MissingMemberException(type.Name, name)).GetValue(owner);
        }
        private static void Set(object owner, string name, object value)
        {
            if (owner.GetType().GetField(name, Any) is { } field) field.SetValue(owner, value);
            else owner.GetType().GetProperty(name, Any)!.SetValue(owner, value);
        }
        private static string Format(object? v) => v switch {
            null => "<null>",
            string s => s,
            Vector3 p => FormattableString.Invariant($"{p.X:R}/{p.Y:R}/{p.Z:R}"),
            IEnumerable list => "[" + string.Join(",", list.Cast<object?>().Select(Format)) + "]",
            _ => Convert.ToString(v, CultureInfo.InvariantCulture)!
        };
        private void Log(string label, params object?[] values) =>
            trace.Add(label + " " + string.Join(" | ", values.Select(Format)));
        private void Snapshot(object owner, params string[] keys)
        {
            foreach (var key in keys) Log(owner.GetType().Name + "." + key, Get(owner, key));
        }
        private object Point(uint zone, uint npc) => New("RoutePoint", zone, npc, new Vector3(10, 2, 3));
        private object Route(ushort id) => New("LeveRoute", id, "Batch " + id, 1u, Point(147, 3), Point(147, 0),
                                              Point(147, 3), new uint[] { 1735, 1736, 1737 });

        private static void Track<T>(List<ushort> receipts, ushort id, T phase, bool blocked)
        {
            if (!blocked && phase?.ToString()=="ConfirmReward") receipts.Add(id);
        }

        public void Configuration()
        {
            foreach (string json in new[] { "{}", """{"Leves":[644,645],"Theme":1,"Difficulty":3,"Reserve":12,"Fly":true,"UseBossMod":true,"BossPreset":"Test","WindowOpacity":0.8}""" })
            {
                var settings = JsonSerializer.Deserialize(json, T("Settings"))!;
                Snapshot(settings, "Version", "Theme", "WindowOpacity", "Leves", "Difficulty", "Repeat", "Reserve",
                        "Fly", "ManualCombat", "UseBossMod", "BossPreset", "OpenerAction");
                Log("design present", Get(settings, "Design") != null);
            }
            foreach (string json in new[] { "null", "{}", """{"Active":true,"Queue":[644,645],"Index":1,"Done":1,"Spent":1,"Seen":true,"Selected":{"Spend":8,"Reserve":3,"Items":[644,645]},"Presets":{"saved":{"Loop":true}}}""",
                """{"Active":true,"Index":-1,"Selected":null,"Presets":null,"Queue":null}""",
                """{"Active":true,"Index":0,"Queue":[11],"Spent":-1}""",
                """{"Active":true,"Index":2,"Queue":[1,2],"Selected":{"Reserve":111,"Limit":-1,"Items":null}}""",
                """{"Active":true,"Queue":""" + JsonSerializer.Serialize(Enumerable.Repeat(1, 251)) + "}" })
            {
                var state = Call("State", "Decode", json)!;
                var dir = Directory.CreateTempSubdirectory("leves-test-");
                try
                {
                    var file = Path.Combine(dir.FullName, "world.json");
                    for (int pass = 0; pass < 2; pass++)
                    {
                        Snapshot(state, "Active", "Queue", "Index", "Current", "Done", "Spent", "Seen", "WaitingOrder");
                        Snapshot(Get(state, "Selected")!, "Spend", "Reserve", "Limit", "Items", "PreferHq");
                        Log("presets", ((IDictionary)Get(state, "Presets")!).Keys);
                        Call(state, "Save", file);
                        state = Call("State", "Decode", File.ReadAllText(file))!;
                    }
                }
                finally { dir.Delete(true); }
            }
        }

        public void DeliveryRecovery()
        {
            var point = Point(147, 7);
            var place = New("Place", point, "NPC", "Zone", "Region", "Expansion");
            var items = Many("Ingredient", New("Ingredient", 8u, "Item", 2, true), New("Ingredient", 8u, "Item", 1, true));
            const ushort id = 932;
            var options = new JsonSerializerOptions { IncludeFields = true, IgnoreReadOnlyProperties = true };
            foreach (int turns in new[] {1, 3, 6})
            {
                int cost = turns == 6 ? 10 : 1;
                var entry = New("Entry", id, "Delivery", "Intro", 40, 5u, "Job", "Type", "Site", place, place, point,
                    100u, 45u, cost, turns-1, "Reward", items, "Task", Many("Unlock"), 0, null, "", 0u, Array.Empty<uint>());
                var state = Call("State", "Decode", """{"Queue":[932,932],"Active":true,"Selected":{"AllDeliveries":true}}""")!;
                void Assert(bool yes, string what) { if (!yes) throw new InvalidDataException("Delivery recovery " + what); }
                void Equal(string key, int expected) => Assert((int)Get(state,key)! == expected, key);
                Call(state, "Accepted", cost);
                Call(state, "Accepted", cost);
                for (int i=1; i<=turns; ++i)
                {
                    Set(state, "PendingHandIn", Many("HandInProof", New("HandInProof",8u,20,5,2,1)));
                    Set(state, "PendingLeve", id);
                    state = Call("State", "Decode", JsonSerializer.Serialize(state, state.GetType(), options))!;
                    int Verify(int nq, int hq) => (int)Call(state, "VerifyDelivery", entry, new Func<uint,(int,int)>(_ => (nq,hq)))!;
                    Assert(Verify(20,5)==0 && Verify(18,5)==0 && Verify(17,5)<0, "reject pending or mismatched stock");
                    Assert(Verify(18,4)==1 && Verify(18,4)==0, "credit mixed slots once");
                    Equal("CurrentDeliveries",i);
                    Equal("CurrentHq",i);
                    Equal("Deliveries",i);
                    Equal("ItemsSubmitted",i*3);
                    Equal("AcceptedCount",1);
                    Equal("Spent",cost);
                    Equal("Done",0);
                    Assert((int)Call(state,"HandInsRemaining",entry)! == turns-i, "remaining count");
                }
                Call(state, "Finish");
                Equal("Done",1);
                Equal("CurrentDeliveries",0);
                Call(state, "Accepted", 0);
                Equal("AcceptedCount",1);
                Equal("Spent",cost);
            }
            ExpeditionChecks();
            Console.WriteLine("Single, triple and six-order checkpoint, hand-in and allowance tests passed.");
        }

        private void ExpeditionChecks()
        {
            int checks=0;
            void Assert(bool condition,string reason)
            {
                if(!condition)throw new InvalidDataException("Production regression · "+reason);
                checks++;
            }
            int N(object obj,string field)=>(int)Get(obj,field)!;
            object Make(uint cat,int cost,int turns)
            {
                var product=Many("Ingredient",New("Ingredient",27878u,"Coffee Biscuit",3,true));
                return New("Entry",(ushort)1477,"Delivery","",78,cat,"","","",null,null,null,100u,100u,cost,turns-1,
                    "",product,"",Many("Unlock"),0,null,"",0u,Array.Empty<uint>());
            }
            var plan=New("Plan");
            Set(plan,"AllDeliveries",true);
            var item=New("Ingredient",27878u,"Biscuit",3,true);
            Assert(!(bool)Get(plan,"UpgradeGear")! && !(bool)Get(plan,"AutoLevel")! && !(bool)Get(plan,"Buy")!,"opt-in only");
            foreach(int job in Enumerable.Range(8,11))
                Assert((int)Call("Expedition","JobOf",Make((uint)(job<16?job-3:job-14),1,1))! ==job,"assignment");
            foreach(var (turns,runs,stock,ready,cost) in new[]{(3,20,72,8,1),(3,50,450,50,1),(1,10,0,0,1),(6,1,17,0,10)})
            {
                var e=Make(12,cost,turns);
                var rows=Many("Entry",Enumerable.Repeat(e,runs).ToArray());
                object Batch(int remaining,Func<ushort,bool>? owned)=>
                    Call("Expedition","Calculate",rows,plan,new Func<object,int>(_=>stock),remaining,owned)!;
                var b=Batch(-1,null);
                var qty=N(((Array)Get(b,"Items")!).GetValue(0)!,"Quantity");
                Assert(qty==runs*turns*3 && N(b,"Allowances")==runs*cost,"allowances, quantity");
                Assert(N(b,"Ready")==ready && N(b,"HandIns")==runs*turns,"hand-ins, allocation");
                if(runs==20)Assert(qty-stock==108,"180 minus 72");
                b=Batch(turns-1,_=>true);
                Assert(N(b,"Allowances")==cost*(runs-1) && N(b,"HandIns")==runs*turns-1,"credit only once");
            }
            var sent=Many("Demand",New("Demand",10u,10,(ushort)1),New("Demand",11u,3,(ushort)2),New("Demand",11u,3,(ushort)3));
            bool Received(int a,int b)=>(bool)Call("Expedition","Received",sent,
                new Func<object,int>(d=>(uint)Get(d,"Item")! ==10u?a:b))!;
            Assert(Received(10,6) && !Received(10,3) && !Received(9,20) && !Received(10,-1),"all received, no borrowed stock");
            int Eligible()=>(int)Call("Expedition","Eligible",plan,item,2,3)!;
            Assert(Eligible()==5,"ordinary stock");Set(plan,"RequireHq",true);
            Assert(Eligible()==3,"HQ only");Set(plan,"PreserveHq",true);Call(plan,"Normalize");
            Assert(Eligible()==2 && !(bool)Get(plan,"RequireHq")!,"protect HQ");
            for(int requested=0;requested<=50;requested++)
                for(int yield=1;yield<=5;yield++)
                    Assert((int)Call("Expedition","YieldOperations",requested,3,yield)! ==
                        Math.Max(0,(int)Math.Ceiling((requested-3)/(double)yield)),"recipe yields");
            for(int mode=0;mode<8;mode++)
            {
                Set(plan,"Mode",mode);
                double Score(long xp,int time,int price,int needed,int held)=>
                    (double)Call("Expedition","Score",plan,xp,time,price,1,needed,held,0,100L,0)!;
                Assert(Score(500,60,10,0,3)>Score(100,120,20,3,0),"rank "+mode);
            }
            var combo=New("Plan");
            Set(combo,"Targets",new[]{30,40,50,60,70,80,90,99,0,0,0});
            Call(combo,"SetTargets",100);
            Assert(((int[])Get(combo,"Targets")!).SequenceEqual(new[]{100,100,100,100,100,100,100,100,0,0,0}),"all crafting excludes gatherers");
            var clone=Call(plan,"Copy")!;
            ((int[])Get(clone,"Targets")!)[0]=100;
            Assert(((int[])Get(plan,"Targets")!)[0]==0,"per-profile target isolation");
            var state=Call("State","Decode","""{"Selected":{"MaxGil":100,"MinGil":100,"Targets":[70],"Priority":[8,8],"Daily":1,"SessionMinutes":10},"Active":true,"Queue":[1477],"NeedsReview":true,"BatchId":"checkpoint","SpentGil":50,"SessionStart":1000}""")!;
            var restored=Get(state,"Selected")!;
            Assert(((int[])Get(restored,"Priority")!).Distinct().Count()==11 && ((int[])Get(restored,"Targets")!).Length==11,"bad targets");
            Assert((string)Get(state,"BatchId")! == "checkpoint" && (bool)Get(state,"NeedsReview")!,"saved pause");
            Assert((bool)Call(state,"CanSpend",50L,150L)! && !(bool)Call(state,"CanSpend",51L,500L)! &&
                   !(bool)Call(state,"CanSpend",1L,100L)!,"session and balance");
            Assert(Call(state,"LimitReason",1600L,150L)!=null && Call(state,"LimitReason",1599L,150L)==null,"time");
            Set(state,"CompletedDay",1);
            Assert(Call(state,"LimitReason",1599L,150L)!=null,"daily");
            foreach(var (skill,cp,gain) in new[]{(5,2,true),(5,1,false),(4,2,false),(3,4,false)})
                Assert((bool)Call("World","GearGain",new Dictionary<uint,int>{{70,4},{11,2}},new Dictionary<uint,int>{{70,skill},{11,cp}})! == gain,"gear safety");
            foreach(var (cat,key,first,last,unique) in new[]{(36,181,5,5,true),(36,191,4,4,true),(36,179,2,4,false),(51,141,13,13,false),(57,10,0,0,false)})
                Assert(((uint,uint,bool))Call("Atlas","GoalAssignments",(uint)cat,(uint)key)! == ((uint)first,(uint)last,unique),"achievement assignment");
            Console.WriteLine($"Delivery batch, leveling, profile, gear and achievement checks passed · {checks}.");
        }

        public void Planning()
        {
            foreach (int value in new[] { -1, 0, 1, 100, 10000, 100000 })
            {
                var p = New("Plan");
                foreach (var key in new[] { "Spend", "Reserve", "Level", "Fare", "Limit", "Goal" }) Set(p, key, value);
                Set(p, "Items", Enumerable.Range(1, 260).Select(i => (ushort)i).ToList());
                Call(p, "Normalize");
                Snapshot(p, "Spend", "Reserve", "Level", "Fare", "Limit", "Goal");
                var copy = Call(p, "Copy")!;
                ((List<ushort>)Get(copy, "Items")!).Clear();
                Log("copy isolation", ((List<ushort>)Get(p, "Items")!).Count);
                foreach (var cost in new[] { -1, 0, 1, 10 })
                foreach (var spent in new[] { 0, 1, 99, 9999 })
                foreach (var live in new[] { 0, 1, 2, 9, 10, 11, 100 })
                    Log("budget", Call(p, "CanPay", live, spent, cost), Call(p, "WithinBudget", spent, cost),
                        Call(p, "StopReason", live, spent, Math.Max(0, cost), live % 2 == 0));
            }
            var rows = (IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(ushort), T("Entry")))!;
            for (ushort i = 1; i <= 16; i++)
            {
                var point = Point(i % 2u + 1u, i % 4u + 1u);
                var place = New("Place", point, "Issuer", "Zone", "Region", "Expansion");
                var items = Many("Ingredient", New("Ingredient", 3u, "Ore", 2, false), New("Ingredient", 3u, "Ore", 1, false));
                var e = New("Entry", i, "Sample", "Intro", 40, (uint)i, "Job", "Type", "Site", i == 15 ? null : place, place, point,
                    123u, 45u, i == 12 ? 10 : 1, 2, "Reward", items, "Task", Many("Unlock"), 0, i == 1 ? Route(644) : null, "", 0u, new uint[] { 7 });
                rows.Add(i, e);
                Snapshot(e, "Trade", "Delivery", "Gather", "Fighter", "Prepared", "Materials");
                Log("delivery quantity", Call("Delivery", "Total", e));
                for (uint job = 0; job <= 43; job++)
                    Log("fit", Call(e, "Fits", job, 39), Call(e, "Fits", job, 40));
            }
            foreach (var loop in new[] { false, true })
            foreach (var optimize in new[] { false, true })
            {
                var state = New("State");
                var plan = Get(state, "Selected")!;
                Snapshot(plan, "PreferHq", "Fare", "Teleport", "AutoWorkshop", "AllDeliveries");
                Set(plan, "Loop", loop);
                Set(plan, "Optimize", optimize);
                Set(plan, "Items", new List<ushort> { 1, 4, 7, 2, 8, 15, 4, 99 });
                Call(state, "Start", rows, 1u);
                Snapshot(state, "Active", "Queue", "Current");
                for (int turn = 0; turn < 10 && (bool)Get(state, "Active")!; ++turn)
                {
                    Call(state, "Accepted", turn == 0 ? 10 : 1);
                    Call(state, "Accepted", 10);
                    Snapshot(state, "Current", "Spent", "Seen");
                    Call(state, "Finish");
                    Snapshot(state, "Done", "Active", "Seen", "Index");
                }
            }
            var select = T("Delivery").GetMethod("Choose", Any)!.CreateDelegate<SelectSlot>();
            foreach (bool required in new[] { false, true })
            foreach (bool prefer in new[] { false, true })
            for (int qty = 0; qty <= 5; qty++)
                Log("HQ selection", select([(false, 4), (true, 2), (true, 3)], qty, required, prefer),
                    Call("Delivery", "Continue", qty, 3, 2, 2, prefer));
        }

        public void Field()
        {
            foreach (var (actual, wanted) in new[] { ("  Batch\nOne。", "batch One."), ("X", ""),
                ("Return to town?", "Return to ?"), ("Return to town! ?", "Return to ?"),
                ("Go back?", "Go back?"), ("Other", "Return to camp?") })
                Log("titles", Call("LeveRules", "SameTitle", actual, wanted), Call("LeveRules", "ReturnPrompt", actual, wanted),
                    Call("LeveRules", "HomeWarning", (ushort)644, (ushort)644, true, actual, wanted));
            for (int offset = -1; offset <= 5; ++offset)
                Log("difficulty", Call("LeveRules", "Difficulty", 40, 43, offset), Call("LeveRules", "Spendable", offset, 2));
            var parchment = Route(644);
            var bait = New("FieldObjective", 2000610u, 2000872u, 1738u, 1739u, false);
            for (int mask = 0; mask < 32; ++mask)
            {
                bool Bit(int n) => (mask & (1 << n)) != 0;
                foreach (var id in new uint[] { 1008, 1735, 1738, 1739, 9999 })
                    Log("target", Call("LeveRules", "IsLeveEnemy", parchment, id, Bit(0) ? 71244u : 0u, Bit(1), Bit(2), Bit(3), Bit(4)),
                        Call("FieldDecisions", "Priority", bait, id, Bit(0), Bit(1), Bit(2), Bit(3) ? 1 : 0, Bit(4), false));
                foreach (var target in new ulong[] { 0, 42, 43, 3758096384 })
                    Log("self defense", Call("LeveRules", "SelfDefense", 42UL, 43u, target, Bit(0) ? 42UL : 0UL,
                        Bit(1), Bit(2), Bit(3), Bit(4)));
            }
            foreach (float x in new[] { 0, 2.5f, 4, 8, 15, 22, 25, 26, 50 })
            foreach (float y in new[] { 0, 25, 26 })
            foreach (long wait in new long[] { 0, 5999, 6000, 11999, 12000, 18000 })
            {
                var end = new Vector3(x, y, 0);
                Log("movement", Call("FieldDecisions", "CanAttack", 31u, Vector3.Zero, end, 0.5f, wait),
                    Call("FieldDecisions", "CanAttack", 22u, Vector3.Zero, end, 0.5f, wait),
                    Call("FieldDecisions", "LandingAim", Vector3.Zero, end));
            }
            var watch = New("ParchmentWatch");
            Call(watch, "Begin", 0L, Vector3.Zero, new ulong[] { 11 });
            foreach (long now in new long[] { -1, 0, 11999, 12000, 12001 })
            foreach (var mob in new ulong[] { 11, 12 })
            foreach (var distance in new[] { 11f, 12f, 12.1f })
                Log("spawn", Call(watch, "NewSpawn", now, mob, new Vector3(distance, 0, 0), false),
                    Call(watch, "NewSpawn", now, mob, new Vector3(distance, 0, 0), true));
            var manual = New("ManualActivity");
            foreach (long tick in new long[] { 0, 999, 1000, 1500, 4299, 4300, 4500, 7299, 7300 })
                Log("manual", Call(manual, "Sample", tick, tick == 0, tick == 1500, 0UL, 0UL, (ushort)(tick >= 4500 ? 2 : 1), true));
            foreach (bool success in new[] { true, false })
            {
                var prime = New("PrimeLocation", 4UL, Vector3.Zero);
                foreach (long t in new long[] { 0, 349, 350 })
                    Log("still", Call(prime, "Ready", t, Vector3.Zero, true));
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    long t = 400 + 7000 * attempt;
                    Call(prime, "Sent", t, 2);
                    Log("bait hold", Call(prime, "Observe", t + 3199, 2, true));
                    Log("bait outcome", Call(prime, "Observe", t + 5500, success ? 1 : 2, false));
                    if (success) break;
                }
            }
        }

        public void MovementRecovery()
        {
            int checks=0;
            void Expect(bool ok,string message)
            {
                if (!ok) throw new InvalidDataException(message);
                checks++;
            }
            foreach (bool completedDuringInput in new[]{false,true})
            {
                var time = new Clock();
                bool same=true, dead=false, hands=false, changed=false;
                uint territory=147;
                int fights=0, yields=0, releases=0, reads=0;
                var game=DispatchProxy.Create(T("ILeveClient"),typeof(LeveTestClient));
                ((LeveTestClient)game).Handler = (method,args) =>
                {
                    switch(method.Name)
                    {
                        case "get_Available": case "get_Overworld": return true;
                        case "get_SameCharacter": return same;
                        case "get_Dead": return dead;
                        case "get_InCombat": case "get_DialogueOpen": return false;
                        case "get_Territory": return territory;
                        case "get_Allowances": return 36;
                        case "get_JournalCount": return 2;
                        case "get_Detail": return "Live objective";
                        case "PlayerActive": return hands;
                        case "ReadJournal":
                            ++reads;
                            return Enum.Parse(T("Journal"),(ushort)args[0]! == 645 ?
                                (changed ? "Changed" : "Active") : "Accepted");
                        case "Fight": ++fights; return Enum.Parse(T("Step"),"Waiting");
                        case "YieldControl": yields++; return null;
                        case "ReleaseControls": releases++; return null;
                        default: throw new InvalidDataException("Unexpected request after handoff " + method.Name);
                    }
                };
                var run = New("Workflow",game,time);
                bool Yield() => (bool)Call(run,"YieldForMovement")!;
                void Tick(long ms) { time.Ms+=ms; Call(run,"Tick"); }
                Expect(!Yield(),"idle must not run");
                var opts=New("RunSettings",Many("LeveRoute",Route(645),Route(644)),3,2,4,true,"",0u,false);
                Expect((bool)Call(run,"Start",opts)! && (int)Get(run,"Pending")! == 2,"active batch");
                same=false; Expect(!Yield(),"wrong character"); same=true;
                territory=1; Expect(!Yield(),"wrong territory"); territory=147;
                dead=true; Expect(!Yield(),"defeated"); dead=false;
                Expect(Yield() && (bool)Get(run,"Waiting")! && yields==1 && releases==0,"immediate yield");
                int before=reads;
                Tick(5000); Tick(750);
                Call(run,"MovementBlocked");
                Tick(2000); Tick(999);
                Expect(reads==before && fights==0,"blocked provider does not count as quiet time");
                hands=true; Tick(100); Tick(2500);
                hands=false; Tick(500); Tick(999);
                Expect(reads==before && fights==0 && yields==1,"manual input resets quiet period");
                changed=completedDuringInput;
                Tick(1);
                Expect(reads>before && (int)Get(run,"Pending")! == 2 && (int)Get(run,"Completed")! == 0,
                    "same batch and reward count, fresh journal");
                Expect(fights==(changed ? 0 : 1),"only fight an active objective");
                if (!changed)
                {
                    Expect(Yield(),"second interruption");
                    Call(run,"PauseForReview","Operator pause");
                    Expect((string)Get(run,"Status")! == "Operator pause" && releases==1,"explicit pause releases control");
                }
                Call(run,"Stop","Test stop");
                Tick(5000);
                Expect(!Yield() && !(bool)Get(run,"Running")! && fights==(changed ? 0 : 1),"stop wins");
            }
            Console.WriteLine($"Local battle movement handoff passed {checks} checks.");
        }

        // These calls exercise the real Workflow class. Only its game adapter and clock are simulated.
        public void Batch(string scenario)
        {
            var journal = new Dictionary<ushort, string>();
            if (scenario == "active") journal[644] = "Active";
            var time = new Clock();
            var game = DispatchProxy.Create(T("ILeveClient"), typeof(LeveTestClient));
            var confirmedIds = new List<ushort>();
            int tick = 0, defenses = 0, receiptPolls = 0, claims = 0;
            var actions = new List<string>();
            ((LeveTestClient)game).Handler = (method, args) =>
            {
                object Step(string status) => Enum.Parse(T("Step"), status);
                ushort Id() => (ushort)Get(args[0]!, "Id")!;
                switch (method.Name)
                {
                    case "get_Available": case "get_Overworld": case "AtPickup": return true;
                    case "get_SameCharacter": return scenario != "suspended" || tick != 1;
                    case "get_Dead": return scenario == "suspended" && tick == 2;
                    case "get_InCombat": case "get_DialogueOpen": return false;
                    case "get_Territory": return 147u;
                    case "get_Detail": return "Test";
                    case "get_Allowances": return scenario == "limited" && tick < 3 ? 4 : 20;
                    case "get_JournalCount": return journal.Count;
                    case "PlayerActive": return scenario == "manual" && (tick == 1 || tick == 8);
                    case "ReadJournal": return Enum.Parse(T("Journal"), journal.GetValueOrDefault((ushort)args[0]!, "Missing"));
                    case "Defend": return Step(scenario == "blocked" && defenses++ == 0 ? "Blocked" : "Done");
                    case "Offered": return scenario == "noOffers" && tick < 7
                        ? new HashSet<string>() : new HashSet<string> { "Batch 644", "Batch 645" };
                    case "Accept": journal[Id()] = "Accepted"; break;
                    case "Initiate": journal[Id()] = "Active"; break;
                    case "Fight": journal[Id()] = "Changed"; break;
                    case "Claim": confirmedIds.Add(Id()); journal.Remove(Id()); claims++; break;
                    case "VisibleReward": return (ushort)645;
                    case "RewardObserved": return scenario != "receipt" || ++receiptPolls > 2;
                    case "SettleResult": actions.Add("return=" + args[1]); break;
                    case "Approach": actions.Add("fly=" + args[1]); break;
                    case "ClosePickup": case "CloseTurnIn": break;
                    case "ReleaseControls": case "YieldControl": actions.Add(method.Name); return null;
                    default: throw new InvalidOperationException("Unhandled client method " + method.Name);
                }
                actions.Add(method.Name + (args.Length > 0 && args[0]?.GetType().Name == "LeveRoute" ? " " + Id() : ""));
                return Step("Done");
            };
            var workflow = New("Workflow", game, time);
            var receipts = new List<ushort>();
            var observer = workflow.GetType().GetEvent("Observation", Any);
            if (observer != null)
            {
                var method = GetType().GetMethod(nameof(Track), Any)!.MakeGenericMethod(T("Phase"));
                observer.GetAddMethod(true)!.Invoke(workflow, [method.CreateDelegate(observer.EventHandlerType!, receipts)]);
            }
            var routes = Many("LeveRoute", Route(644), Route(645), Route(644));
            var options = New("RunSettings", routes, scenario == "invalid" ? 5 : 3, 2, 4, true, "", 0u, false);
            bool started = (bool)Call(workflow, "Start", options)!;
            if (started == (scenario == "invalid")) throw new InvalidDataException("Unexpected start result " + scenario);
            Log("workflow start", scenario, started, Get(workflow, "Status"));
            for (tick = 1; tick < 96 && (bool)Get(workflow, "Running")!; tick++)
            {
                time.Ms += 2000;
                if (scenario == "cancel" && tick == 3) Call(workflow, "Stop", "Operator stop");
                else Call(workflow, "Tick");
                Log("workflow tick", scenario, tick, Get(workflow, "Phase"), Get(workflow, "Current"),
                    Get(workflow, "Waiting"), Get(workflow, "Status"), Get(workflow, "Pending"),
                    Get(workflow, "AwaitingReward"), Get(workflow, "Completed"), actions);
                actions.Clear();
            }
            var expected = scenario is "cancel" or "invalid" ? 0 : 2;
            if (observer != null && (receipts.Count != expected || !receipts.SequenceEqual(confirmedIds) || receipts.Contains(0)))
                throw new InvalidDataException("Receipt observer mismatch for " + scenario);
            if ((int)Get(workflow, "Completed")! != expected || claims != expected || (bool)Get(workflow, "Running")!)
                throw new InvalidDataException($"Simulation failed for {scenario} after {tick} ticks: {Get(workflow, "Status")}");
        }
    }
}

// DispatchProxy requires a visible, non-sealed type with a public default constructor.
public class LeveTestClient : DispatchProxy
{
    internal Func<MethodInfo, object?[], object?> Handler = null!;
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Handler(targetMethod!, args ?? []);
}
