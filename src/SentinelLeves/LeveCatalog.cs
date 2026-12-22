using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Lumina;
using Lumina.Data;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace SentinelLeves;

public sealed class LeveCatalog(GameData data, Language language)
{
    public string HomePointWarning => Sheet<Addon>().GetRow(608u).Text.ExtractText();

    public IEnumerable<LeveRoute> Load()
    {
        ExcelSheet<BattleLeve> battle = Sheet<BattleLeve>();
        BattleLeve row = default(BattleLeve);
        foreach (Leve item in Sheet<Leve>())
        {
            uint rowId = item.LeveAssignmentType.RowId;
            bool flag = ((rowId == 1 || rowId - 13 <= 2) ? true : false);
            bool flag2 = !flag || item.RowId > 65535 || item.AllowanceCost != 1 || !battle.TryGetRow(item.DataId.RowId, out row);
            if (!flag2)
            {
                uint rowId2 = row.Rule.RowId;
                bool flag3 = ((rowId2 == 1 || rowId2 == 3 || rowId2 == 8) ? true : false);
                bool flag4 = !flag3;
                if (flag4)
                {
                    uint rowId3 = item.RowId;
                    bool flag5 = ((rowId3 - 644 <= 1 || rowId3 == 648) ? true : false);
                    flag4 = !flag5;
                }
                flag2 = flag4;
            }
            if (flag2)
            {
                continue;
            }
            Level? valueNullable = item.LevelLevemete.ValueNullable;
            if (!valueNullable.HasValue)
            {
                continue;
            }
            Level valueOrDefault = valueNullable.GetValueOrDefault();
            valueNullable = item.LevelStart.ValueNullable;
            if (!valueNullable.HasValue)
            {
                continue;
            }
            Level valueOrDefault2 = valueNullable.GetValueOrDefault();
            if (valueOrDefault.Object.RowId != 0 && valueOrDefault.Territory.RowId != 0 && valueOrDefault.Territory.RowId == valueOrDefault2.Territory.RowId)
            {
                uint[] array = (from leveDataStruct in row.LeveData
                    select leveDataStruct.BNpcName.RowId into id
                    where id > 1
                    select id).Distinct().ToArray();
                string text = item.Name.ExtractText();
                if (array.Length != 0 && !string.IsNullOrWhiteSpace(text))
                {
                    RoutePoint routePoint = Point(valueOrDefault, valueOrDefault.Object.RowId);
                    LeveRoute leveRoute = new LeveRoute((ushort)item.RowId, text, row.Rule.RowId, routePoint, Point(valueOrDefault2, 0u), routePoint, array)
                    {
                        Category = item.LeveAssignmentType.RowId,
                        MaxDifficulty = item.MaxDifficulty
                    };
                    leveRoute = leveRoute with { Objective = item.RowId switch
                    {
                        644u => new FieldObjective(2001098u, 0u, 0u, 1737u),
                        645u => new FieldObjective(2000610u, 2000872u, 1738u, 1739u),
                        646u => new FieldObjective(2001104u, 0u, 0u, 0u, StandOn: true),
                        _ => null,
                    }};
                    yield return leveRoute;
                }
            }
        }
    }

    public string NpcName(uint id)
    {
        return Sheet<ENpcResident>().GetRowOrDefault(id)?.Singular.ExtractText() ?? id.ToString();
    }

    public string AssignmentText(uint id)
    {
        return DialogueText("leve/GuildLeveAssignment", id);
    }

    public string ResultText(uint id)
    {
        return DialogueText("leve/LeveDirector", id);
    }

    private string DialogueText(string sheetName, uint row)
    {
        return Sheet<RawRow>(sheetName).GetRow(row).ReadString(4u).ExtractText();
    }

    private ExcelSheet<T> Sheet<T>(string? name = null) where T : struct, IExcelRow<T>
    {
        return data.GetExcelSheet<T>(language, name) ?? throw new InvalidOperationException("Missing game sheet " + (name ?? typeof(T).Name) + ".");
    }

    private static RoutePoint Point(Level level, uint npcId)
    {
        return new RoutePoint(level.Territory.RowId, npcId, new Vector3(level.X, level.Y, level.Z));
    }
}
