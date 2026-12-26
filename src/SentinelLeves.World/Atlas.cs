using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Lumina;
using Lumina.Data;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace SentinelLeves;

internal sealed class Atlas
{
    public int Errors;

    public Dictionary<ushort, Entry> Rows { get; } = new Dictionary<ushort, Entry>();

    public Dictionary<uint, string> Achievements { get; } = new Dictionary<uint, string>();

    public Dictionary<uint, string> GoalDescriptions { get; } = new();
    public HashSet<uint> UniqueGoals { get; } = new();
    public HashSet<uint> CountGoals { get; } = new();

    public Dictionary<uint, Vector3> Crystals { get; } = new Dictionary<uint, Vector3>();

    public Dictionary<uint, string> ZoneNames { get; } = new Dictionary<uint, string>();

    public static string BattleRule(uint rule)
    {
        return rule switch
        {
            1u => "Eliminate enemies",
            2u => "Collect drops",
            3u => "Pursue targets",
            5u => "Weaken and pacify",
            6u => "Search objects",
            7u => "Reveal targets",
            8u => "Defeat waves",
            9u => "Escort",
            10u => "Collect objects and defeat spawns",
            11u => "Hunt marked targets",
            _ => "Battle objective",
        };
    }

    // Achievement.Type 1 uses a cumulative counter. Match the counter key and
    // category together, independently of translated names or requirement text.
    // Legacy category 57 contains retired camp and faction rules and must never
    // be routed as ordinary regional or Grand Company levequests.
    internal static (uint First, uint Last, bool Unique) GoalAssignments(uint category, uint key) =>
        (category, key) switch
        {
            (20, 13) => (1, 15, false), // gil earned, not a completion count
            (36, 18) => (1, 1, false), // regional battlecraft
            (36, 19) => (5, 12, false), // local tradecraft
            (36, 179) => (2, 4, false), // fieldcraft including Fisher
            (36, 180) => (1, 1, true),
            (36, >= 181 and <= 188) => (key-176, key-176, true), // CRP through CUL
            (36, >= 189 and <= 191) => (key-187, key-187, true), // MIN, BTN, FSH
            (>= 51 and <= 53, _) when key == category+90 => (category-38, category-38, false),
            (>= 51 and <= 53, _) when key == category+187 => (category-38, category-38, true),
            _ => default
        };

    private Dictionary<uint, uint[]> IndexGoals(ExcelSheet<Achievement> sheet)
    {
        var assignments = new Dictionary<uint, List<uint>>();
        foreach (var goal in sheet)
        {
            if (goal.Type != 1 || goal.RowId == 0 || goal.Name.IsEmpty || goal.Data[0].RowId == 0) continue;
            uint category = goal.AchievementCategory.RowId;
            var (first, last, unique) = GoalAssignments(category, goal.Key.RowId);
            if (first == 0) continue;
            Achievements[goal.RowId] = goal.Name.ExtractText();
            GoalDescriptions[goal.RowId] = goal.Description.ExtractText();
            if (unique) UniqueGoals.Add(goal.RowId);
            else if (category != 20) CountGoals.Add(goal.RowId);
            for (uint id = first; id <= last; ++id)
            {
                if (!assignments.TryGetValue(id, out var ids)) assignments[id] = ids = new List<uint>();
                ids.Add(goal.RowId);
            }
        }
        return assignments.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
    }

    public Atlas(GameData game, Language lang, LeveRoute[] native)
    {
        ExcelSheet<Leve> excelSheet = game.GetExcelSheet<Leve>(lang);
        ExcelSheet<Level> excelSheet2 = game.GetExcelSheet<Level>(lang);
        Delivery.Initialize(game, lang);
        Fieldcraft.LoadPoints(excelSheet2);
        ExcelSheet<BattleLeve> excelSheet3 = game.GetExcelSheet<BattleLeve>(lang);
        ExcelSheet<CompanyLeve> excelSheet4 = game.GetExcelSheet<CompanyLeve>(lang);
        ExcelSheet<CraftLeve> excelSheet5 = game.GetExcelSheet<CraftLeve>(lang);
        ExcelSheet<GatheringLeve> excelSheet6 = game.GetExcelSheet<GatheringLeve>(lang);
        ExcelSheet<ENpcResident> names = game.GetExcelSheet<ENpcResident>(lang);
        ExcelSheet<ENpcBase> excelSheet7 = game.GetExcelSheet<ENpcBase>(lang);
        ExcelSheet<GuildleveAssignment> excelSheet8 = game.GetExcelSheet<GuildleveAssignment>(lang);
        Dictionary<ushort, LeveRoute> dictionary = native.ToDictionary((LeveRoute x) => x.Id);
        Dictionary<uint, Level> dictionary2 = new Dictionary<uint, Level>();
        foreach (Leve item in excelSheet)
        {
            uint rowId = item.LeveAssignmentType.RowId;
            if (rowId < 1 || rowId > 3)
            {
                continue;
            }
            Level? valueNullable = item.LevelLevemete.ValueNullable;
            if (valueNullable.HasValue)
            {
                Level valueOrDefault = valueNullable.GetValueOrDefault();
                if (valueOrDefault.Object.RowId != 0)
                {
                    dictionary2.TryAdd(item.PlaceNameIssued.RowId, valueOrDefault);
                }
            }
        }
        (uint, uint, uint)[] array = new(uint, uint, uint)[3]
        {
            (39u, 1140471u, 1000101u),
            (27u, 2367401u, 1000970u),
            (51u, 2539960u, 1001794u)
        };
        for (int num = 0; num < array.Length; num++)
        {
            var (key, rowId2, num2) = array[num];
            if (excelSheet2.TryGetRow(rowId2, out var row) && row.Object.RowId == num2)
            {
                dictionary2[key] = row;
            }
        }
        SubrowExcelSheet<MapMarker> subrowExcelSheet = game.GetSubrowExcelSheet<MapMarker>(lang);
        foreach (Aetheryte item2 in game.GetExcelSheet<Aetheryte>(lang))
        {
            if (!item2.IsAetheryte || item2.Territory.RowId == 0)
            {
                continue;
            }
            TerritoryType? valueNullable2 = item2.Territory.ValueNullable;
            if (!valueNullable2.HasValue)
            {
                continue;
            }
            Map? valueNullable3 = valueNullable2.GetValueOrDefault().Map.ValueNullable;
            if (!valueNullable3.HasValue)
            {
                continue;
            }
            Map valueOrDefault2 = valueNullable3.GetValueOrDefault();
            if (valueOrDefault2.SizeFactor == 0 || !subrowExcelSheet.TryGetRow(valueOrDefault2.MapMarkerRange, out var row2))
            {
                continue;
            }
            foreach (MapMarker item3 in row2)
            {
                if (item3.DataType == 3 && item3.DataKey.RowId == item2.RowId)
                {
                    Crystals[item2.RowId] = new Vector3((float)(item3.X - 1024) * 100f / (float)(int)valueOrDefault2.SizeFactor - (float)valueOrDefault2.OffsetX, 0f, (float)(item3.Y - 1024) * 100f / (float)(int)valueOrDefault2.SizeFactor - (float)valueOrDefault2.OffsetY);
                    break;
                }
            }
        }
        var goalsByAssignment = IndexGoals(game.GetExcelSheet<Achievement>(lang));
        foreach (Leve item5 in excelSheet)
        {
            uint rowId = item5.RowId;
            bool flag = ((rowId > 65535 || rowId == 0) ? true : false);
            if (flag || item5.Name.IsEmpty)
            {
                continue;
            }
            ushort num4 = (ushort)item5.RowId;
            string text2 = item5.Name.ExtractText();
            uint rowId3 = item5.LeveAssignmentType.RowId;
            try
            {
                Level? valueNullable4 = item5.LevelLevemete.ValueNullable;
                Level? valueNullable5 = item5.LevelStart.ValueNullable;
                flag = ((rowId3 >= 13 || rowId3 - 1 <= 2) ? true : false);
                Level value3;
                Level? value2 = (flag ? valueNullable4 : (dictionary2.TryGetValue(item5.PlaceNameIssued.RowId, out value3) ? new Level?(value3) : ((Level?)null)));
                Place place = Location(value2);
                Place place2 = Location(valueNullable4);
                RoutePoint? routePoint = valueNullable5 is { } start && start.Territory.RowId != 0
                    ? new RoutePoint(start.Territory.RowId, 0, new Vector3(start.X, start.Y, start.Z))
                    : null;
                List<Unlock> list2 = new List<Unlock>();
                int rank = 0;
                if (place != null && excelSheet7.TryGetRow(place.Point.NpcId, out var row4))
                {
                    foreach (RowRef eNpcDatum in row4.ENpcData)
                    {
                        if (!excelSheet8.TryGetRow(eNpcDatum.RowId, out var row5))
                        {
                            continue;
                        }
                        if (rowId3 >= 13)
                        {
                            rank = row5.Unknown1;
                        }
                        foreach (RowRef<Quest> req in row5.Quest)
                        {
                            if (req.RowId <= 65536 || list2.Any((Unlock u) => u.Id == req.RowId))
                            {
                                continue;
                            }
                            Quest? valueNullable6 = req.ValueNullable;
                            if (valueNullable6.HasValue)
                            {
                                Quest valueOrDefault4 = valueNullable6.GetValueOrDefault();
                                if (!valueOrDefault4.Name.IsEmpty)
                                {
                                    list2.Add(new Unlock(valueOrDefault4.RowId, valueOrDefault4.Name.ExtractText()));
                                }
                            }
                        }
                    }
                }
                int num5 = 0;
                Dictionary<uint, int>? eventTargets = null;
                List<Ingredient> list3 = new List<Ingredient>();
                string text3 = "";
                uint[] marked = Array.Empty<uint>();
                uint rule = 0;
                LeveRoute? fieldRoute = null;
                uint rowId4 = item5.DataId.RowId;
                dictionary.TryGetValue(num4, out var value4);
                if (rowId3 >= 4 && rowId3 <= 12 && excelSheet5.TryGetRow(rowId4, out var row6) && row6.Leve.RowId == item5.RowId)
                {
                    num5 = row6.Repeats;
                    for (int num6 = 0; num6 < row6.Item.Count; num6++)
                    {
                        if (row6.ItemCount[num6] <= 0)
                        {
                            continue;
                        }
                        Item? valueNullable7 = row6.Item[num6].ValueNullable;
                        if (valueNullable7.HasValue)
                        {
                            Item valueOrDefault5 = valueNullable7.GetValueOrDefault();
                            if (valueOrDefault5.RowId != 0)
                            {
                                list3.Add(new Ingredient(valueOrDefault5.RowId, valueOrDefault5.Name.ExtractText(), row6.ItemCount[num6], valueOrDefault5.CanBeHq));
                            }
                        }
                    }
                    text3 = "Deliver " + string.Join(", ", list3.Select((Ingredient i) => $"{i.Count} × {i.Name}")) + $" · up to {1 + num5} turn-in(s)";
                }
                flag = rowId3 - 2 <= 1;
                if (flag && excelSheet6.TryGetRow(rowId4, out var row7))
                {
                    rule = row7.Rule.RowId;
                    List<string> list4 = new List<string>();
                    for (int num7 = 0; num7 < row7.RequiredItem.Count; num7++)
                    {
                        if (row7.RequiredItem[num7].RowId != 0)
                        {
                            EventItem? valueNullable8 = row7.RequiredItem[num7].ValueNullable;
                            if (valueNullable8.HasValue)
                            {
                                EventItem valueOrDefault6 = valueNullable8.GetValueOrDefault();
                                int num8 = ((num7 < row7.RequiredItemQuantity.Count) ? row7.RequiredItemQuantity[num7] : 0);
                                if (num8 > 0) (eventTargets ??= new())[valueOrDefault6.RowId] = num8;
                                list4.Add(((num8 > 0) ? $"{num8} × " : "") + valueOrDefault6.Name.ExtractText());
                            }
                        }
                    }
                    text3 = row7.Rule.RowId switch
                    {
                        1u => "Survey",
                        2u => "Gather",
                        3u => "Search and gather",
                        4u => "Evaluate quality",
                        _ => "Gather",
                    } + (row7.UseSecondaryTool ? " · secondary tool" : " · primary tool") + " · " + ((list4.Count > 0) ? string.Join(", ", list4) : $"{row7.ItemNumber} gathering point(s) · follow the journal target");
                }
                if (rowId3 == 1 && excelSheet3.TryGetRow(rowId4, out var row8))
                {
                    rule = row8.Rule.RowId;
                    if (value4 == null && place != null && routePoint != null)
                    {
                        var battleRoute = ExtraBattle.Route(item5, row8, place.Point, routePoint);
                        if (routePoint.Territory == place.Point.Territory && item5.AllowanceCost == 1)
                            value4 = battleRoute;
                        else fieldRoute = battleRoute;
                    }
                    if (value4 == null && row8.RowId == rowId4 &&
                        PartialCombat.Supported(rowId3, row8.Rule.RowId, item5.AllowanceCost))
                        marked = row8.LeveData.Where(x => x.BaseID.RowId != 0 && x.BNpcName.RowId > 1)
                            .Select(x => x.BNpcName.RowId).Distinct().ToArray();
                    HashSet<string> hashSet = new HashSet<string>();
                    foreach (BattleLeve.LeveDataStruct leveDatum in row8.LeveData)
                    {
                        if (leveDatum.BNpcName.RowId != 0)
                        {
                            BNpcName? valueNullable9 = leveDatum.BNpcName.ValueNullable;
                            if (valueNullable9.HasValue)
                            {
                                hashSet.Add(valueNullable9.GetValueOrDefault().Singular.ExtractText());
                            }
                        }
                    }
                    text3 = BattleRule(row8.Rule.RowId) + " · " + string.Join(", ", hashSet);
                }
                if (rowId3 >= 13 && excelSheet4.TryGetRow(rowId4, out var row9))
                {
                    rule = row9.Rule.RowId;
                    Dictionary<uint, string> dictionary4 = new Dictionary<uint, string>();
                    foreach (CompanyLeve.CompanyLeveStructStruct item6 in row9.CompanyLeveStruct)
                    {
                        if (item6.BNpcName.RowId != 0)
                        {
                            BNpcName? valueNullable9 = item6.BNpcName.ValueNullable;
                            if (valueNullable9.HasValue)
                            {
                                BNpcName valueOrDefault7 = valueNullable9.GetValueOrDefault();
                                dictionary4.TryAdd(item6.BNpcName.RowId, valueOrDefault7.Singular.ExtractText());
                            }
                        }
                    }
                    if (value4 == null && row9.RowId == rowId4 &&
                        PartialCombat.Supported(rowId3, row9.Rule.RowId, item5.AllowanceCost))
                        marked = dictionary4.Keys.Where(id => id > 1).ToArray();
                    text3 = row9.Rule.RowId switch
                    {
                        1u => "Defend allies",
                        2u => "Intercept enemies",
                        3u => "Reveal disguised enemies",
                        4u => "Support allies",
                        5u => "Lure enemies",
                        _ => "Company operation",
                    } + " · " + string.Join(", ", dictionary4.Values);
                    if ((row9.Rule.RowId is 1 or 2) && place != null && routePoint != null && routePoint.Territory == place.Point.Territory && item5.AllowanceCost == 1 && dictionary4.Count > 0)
                    {
                        value4 = new LeveRoute(num4, text2, 1u, place.Point, routePoint, place.Point, dictionary4.Keys.ToArray())
                        {
                            Category = rowId3,
                            MaxDifficulty = item5.MaxDifficulty
                        };
                    }
                }
                HashSet<string> hashSet2 = new HashSet<string>();
                if (item5.LeveRewardItem.RowId != 0)
                {
                    LeveRewardItem? valueNullable10 = item5.LeveRewardItem.ValueNullable;
                    if (valueNullable10.HasValue)
                    {
                        foreach (RowRef<LeveRewardItemGroup> item7 in valueNullable10.GetValueOrDefault().LeveRewardItemGroup)
                        {
                            if (item7.RowId == 0)
                            {
                                continue;
                            }
                            LeveRewardItemGroup? valueNullable11 = item7.ValueNullable;
                            if (!valueNullable11.HasValue)
                            {
                                continue;
                            }
                            LeveRewardItemGroup valueOrDefault8 = valueNullable11.GetValueOrDefault();
                            for (int num9 = 0; num9 < valueOrDefault8.Item.Count; num9++)
                            {
                                if (valueOrDefault8.Item[num9].RowId != 0)
                                {
                                    Item? valueNullable7 = valueOrDefault8.Item[num9].ValueNullable;
                                    if (valueNullable7.HasValue)
                                    {
                                        Item valueOrDefault9 = valueNullable7.GetValueOrDefault();
                                        hashSet2.Add($"{valueOrDefault8.Count[num9]} × {valueOrDefault9.Name.ExtractText()}" + (valueOrDefault8.IsHQ[num9] ? " HQ" : ""));
                                    }
                                }
                            }
                        }
                    }
                }
                string text4 = item5.LeveAssignmentType.Value.Name.ExtractText();
                string text5 = ((rowId3 >= 13) ? "Grand Company" : ((rowId3 > 4) ? "Tradecraft" : ((rowId3 != 1) ? "Fieldcraft" : "Battlecraft")));
                string text6 = text5;
                string text7 = item5.PlaceNameIssued.Value.Name.ExtractText();
                string search = $"{num4} {text2} {text4} {text6} {text7} {place} {place2} {text3} {item5.PlaceNameStartZone.Value.Name.ExtractText()}";
                Rows.Add(num4, new Entry(num4, text2, item5.Description.ExtractText(), item5.ClassJobLevel, rowId3, text4, text6, text7, place, place2, routePoint, item5.ExpReward, item5.GilReward, item5.AllowanceCost, num5, string.Join(", ", hashSet2), list3.ToArray(), text3, list2.ToArray(), rank, value4, search, (uint)Math.Max(0, item5.LeveAssignmentType.Value.Icon), goalsByAssignment.GetValueOrDefault(rowId3) ?? Array.Empty<uint>())
                {
                    MarkedEnemies = marked,
                    FieldRoute = fieldRoute,
                    EventTargets = eventTargets,
                    ObjectiveRule = rule
                });
            }
            catch (Exception ex)
            {
                Errors++;
                Rows[num4] = new Entry(num4, text2, "Unavailable · " + ex.GetType().Name, item5.ClassJobLevel, rowId3, "", "Unknown", "", null, null, null, item5.ExpReward, item5.GilReward, item5.AllowanceCost, 0, "", Array.Empty<Ingredient>(), "", Array.Empty<Unlock>(), 0, null, text2, 0u, Array.Empty<uint>());
            }
        }
        Place? Location(Level? level)
        {
            if (level.HasValue)
            {
                Level valueOrDefault10 = level.GetValueOrDefault();
                TerritoryType? valueNullable12 = valueOrDefault10.Territory.ValueNullable;
                if (valueNullable12.HasValue)
                {
                    TerritoryType valueOrDefault11 = valueNullable12.GetValueOrDefault();
                    if (valueOrDefault10.Object.RowId != 0 && names.TryGetRow(valueOrDefault10.Object.RowId, out var row10))
                    {
                        string text8 = valueOrDefault11.PlaceName.Value.Name.ExtractText();
                        ZoneNames[valueOrDefault11.RowId] = text8;
                        return new Place(new RoutePoint(valueOrDefault11.RowId, valueOrDefault10.Object.RowId, new Vector3(valueOrDefault10.X, valueOrDefault10.Y, valueOrDefault10.Z)), row10.Singular.ExtractText(), text8, valueOrDefault11.PlaceNameRegion.Value.Name.ExtractText(), valueOrDefault11.ExVersion.Value.Name.ExtractText());
                    }
                }
            }
            return null;
        }
    }
}
