using System.Linq;
using Lumina.Excel.Sheets;

namespace SentinelLeves;

internal static class ExtraBattle
{
    public static LeveRoute? Route(Leve row, BattleLeve battle, RoutePoint issuer, RoutePoint start)
    {
        bool flag = row.LeveAssignmentType.RowId != 1 || row.AllowanceCost is not (1 or 10);
        if (!flag)
        {
            uint rowId = row.RowId;
            bool flag2 = ((rowId > 65535 || rowId == 0) ? true : false);
            flag = flag2;
        }
        if (flag || row.DataId.RowId != battle.RowId || issuer.Territory == 0 || issuer.NpcId == 0 || start.Territory == 0 || row.LevelStart.ValueNullable?.Territory.RowId != start.Territory || row.LevelLevemete.ValueNullable?.Object.RowId != issuer.NpcId || row.Name.IsEmpty)
        {
            return null;
        }
        uint rowId2 = battle.Rule.RowId;
        if (!RouteGuards.CrossZoneBattle(rowId2, row.AllowanceCost)) return null;
        BattleLeve.LeveDataStruct[] source = battle.LeveData.Where((BattleLeve.LeveDataStruct x) => x.BaseID.RowId != 0).ToArray();
        BattleLeve.LeveDataStruct[] source2 = source.Where((BattleLeve.LeveDataStruct x) => x.BNpcName.RowId != 0).ToArray();
        uint[] array = source2.Select((BattleLeve.LeveDataStruct x) => x.BNpcName.RowId).Distinct().ToArray();
        uint[] array2 = (from x in source
            where x.BNpcName.RowId == 0
            select x.BaseID.RowId).Distinct().ToArray();
        if (array.Length == 0 || array2.Length > 1)
        {
            return null;
        }
        FieldObjective objective = null;
        switch (rowId2)
        {
        case 1u:
        case 3u:
        case 8u:
            if (array2.Length == 0)
            {
                break;
            }
            goto default;
        case 2u:
            if (array2.Length == 0 && source2.Any((BattleLeve.LeveDataStruct x) => x.ItemsInvolved.RowId != 0))
            {
                break;
            }
            goto default;
        case 6u:
            if (array2 != null && array2.Length == 1)
            {
                uint rowId3 = array2[0];
                if (rowId3 >= 2000000 && rowId3 < 3000000)
                {
                    objective = new FieldObjective(array2[0]);
                    break;
                }
            }
            goto default;
        case 10u:
        {
            BattleLeve.LeveDataStruct[] array5 = source2.Where((BattleLeve.LeveDataStruct x) => x.ToDoParam.Count > 1 && x.ToDoParam[1] == 2).ToArray();
            if (array5.Length != 1)
            {
                return null;
            }
            if (array2 != null && array2.Length == 1)
            {
                uint rowId3 = array2[0];
                if (rowId3 >= 2000000 && rowId3 < 3000000)
                {
                    objective = new FieldObjective(array2[0], 0u, 0u, array5[0].BNpcName.RowId);
                    break;
                }
            }
            if (array2.Length != 0 || !source2.Any((BattleLeve.LeveDataStruct x) => x.ItemsInvolved.RowId != 0))
            {
                return null;
            }
            break;
        }
        case 11u:
            if (array2 != null && array2.Length == 1 && array2[0] == 2000610)
            {
                BattleLeve.LeveDataStruct[] array3 = source2.Where((BattleLeve.LeveDataStruct x) => x.ItemsInvolved.RowId != 0).ToArray();
                BattleLeve.LeveDataStruct[] array4 = source2.Where((BattleLeve.LeveDataStruct x) => x.ToDoNumberInvolved != 0).ToArray();
                flag = array3.Length != 1 || array4.Length != 1;
                if (!flag)
                {
                    uint rowId3 = array3[0].ItemsInvolved.RowId;
                    bool flag2 = ((rowId3 < 2000000 || rowId3 >= 3000000) ? true : false);
                    flag = flag2;
                }
                if (flag || array3[0].BNpcName.RowId == array4[0].BNpcName.RowId)
                {
                    return null;
                }
                objective = new FieldObjective(array2[0], array3[0].ItemsInvolved.RowId, array3[0].BNpcName.RowId, array4[0].BNpcName.RowId);
                break;
            }
            goto default;
        default:
            return null;
        }
        return new LeveRoute((ushort)row.RowId, row.Name.ExtractText(), rowId2, issuer, start, issuer, array)
        {
            Category = 1u,
            MaxDifficulty = row.MaxDifficulty,
            Objective = objective
        };
    }
}
