"""Check static route coverage against a locally exported, English game-sheet snapshot.

Run from the project root with python checks/check_coverage.py --sheets path/to/csv/en
Add --write to regenerate coverage.csv. A route flag represents a handler, never a live clear.
The game client separately checks its own installed sheets, quest, NPC and menu at run time.
"""
import argparse
from collections import Counter
import csv
from pathlib import Path
import math

def load(folder, name):
    with (folder / (name + ".csv")).open(encoding="utf-8-sig", newline="") as fp:
        return {int(x["#"]): x for x in csv.DictReader(fp)}

def vals(x, key):
    return [int(v) for k, v in x.items() if k.startswith(key + "[") and int(v) != 0]

def battle(row):
    names, objects = [], []
    for i in range(8):
        s = "LeveData[" + str(i) + "]."
        if int(row[s + "BaseID"]) == 0:
            continue
        if int(row[s + "BNpcName"]):
            names.append((int(row[s+"BNpcName"]), int(row[s+"ItemsInvolved"]),
                          int(row[s+"ToDoParam[1]"]), int(row[s+"ToDoNumberInvolved"])))
        else:
            objects.append(int(row[s + "BaseID"]))
    rule = int(row["Rule"])
    item = [v for v in names if v[1]]
    if not names:
        return False
    if rule in (1, 3, 8):
        return not objects
    if rule == 2:
        return not objects and bool(item)
    if rule in (6, 10):
        located = len(set(objects)) == 1 and 2000000 <= objects[0] < 3000000
        if rule == 6:
            return located
        return sum(v[2] == 2 for v in names) == 1 and (located or (not objects and bool(item)))
    if rule == 11:
        final = [v for v in names if v[3]]
        return (set(objects) == {2000610} and len(item) == len(final) == 1 and
                item[0][0] != final[0][0] and 2000000 <= item[0][1] < 3000000)
    return False

def check(args):
    src = ("Leve", "LeveAssignmentType", "Level", "ENpcResident", "CraftLeve", "BattleLeve",
           "CompanyLeve", "GatheringLeve", "GatheringLeveRoute", "GatheringPoint",
           "GatheringPointBase", "GatheringItem")
    leves, jobs, levels, npcs, craft, fight, company, field, routes, nodes, bases, items = (
        load(args.sheets, n) for n in src)
    with args.input.open(encoding="utf-8-sig", newline="") as fp:
        lines = list(csv.reader(fp))
    header, rows = lines[0], lines[1:]
    named = {i: x for i, x in leves.items() if x["Name"]}
    if len(rows) != len(named) or {int(x[0]) for x in rows} != set(named):
        raise ValueError("Missing, duplicate, renamed or newly added leve. Rebuild the name and site index first.")
    issuers = {}
    for x in leves.values():
        loc = levels.get(int(x["LevelLevemete"]))
        if 1 <= int(x["LeveAssignmentType"]) <= 3 and loc and int(loc["Object"]):
            issuers.setdefault(int(x["PlaceNameIssued"]), loc)
    for region, point, expected in [(39,1140471,1000101),(27,2367401,1000970),(51,2539960,1001794)]:
        if int(levels[point]["Object"]) != expected:
            raise ValueError("Unexpected city issuer")
        issuers[region] = levels[point]
    totals, mechanics, summary, weights = Counter(), Counter(), Counter(), Counter()
    for line in rows:
        id_ = int(line[0])
        x = named[id_]
        cat, cost, key = (int(x[k]) for k in ("LeveAssignmentType","AllowanceCost","DataId"))
        dst = levels[int(x["LevelLevemete"])]
        src = issuers[int(x["PlaceNameIssued"])] if 4 <= cat <= 12 else dst
        issuer, recipient = int(src["Object"]), int(dst["Object"])
        locations = [src, dst]
        repeat = 0
        if 4 <= cat <= 12:
            recipe = craft[key]
            repeat = int(recipe["Repeats"])
            unit = sum(vals(recipe, "ItemCount"))
            item = int(recipe["Item[0]"])
            if (int(recipe["Leve"]) != id_ or not item or set(vals(recipe, "Item")) != {item}
                or not unit or any((int(recipe[f"Item[{j}]"]) > 0) != (int(recipe[f"ItemCount[{j}]"]) > 0) for j in range(4))):
                raise ValueError(f"Ambiguous order for leve {id_}")
            if cost == 1:
                for k, v in dict(id=id_, item=item, quantity=unit, issuer=issuer,
                                 recipient=recipient, triple=int(repeat == 2)).items():
                    weights[k] += v * id_ ** 2
            summary[(cost, repeat + 1)] += 1
            description = "Pickup, inventory, recipient travel and delivery. Check repeat prompts and any unrecognized hand-in."
            handler = True
        else:
            start = levels[int(x["LevelStart"])]
            locations.append(start)
            if cat in (2, 3):
                data = field[key]
                required = set(vals(data,"RequiredItem"))
                possible = set()
                for r in vals(data, "Route"):
                    for n in vals(routes[r], "GatheringPoint"):
                        base = bases[int(nodes[n]["GatheringPointBase"])]
                        for j in vals(base, "Item"):
                            event = int(items.get(j,{}).get("Item","0"))
                            if 2_000_000 <= event < 3_000_000:
                                possible.add(event)
                if not possible or required - possible or not 1 <= int(data["Rule"]) <= 4:
                    raise ValueError(f"No matching node slot for leve {id_}")
                description = "Pickup, gathering points, matched slots and return. Handle tool or item mismatches in game."
                handler = True
            else:
                if cat == 1:
                    data = fight[key]
                    handler = battle(data)
                else:
                    data = company[key]
                    handler = (data["Rule"] in ("1","2") and src["Territory"] == start["Territory"] and
                               any(int(v)>1 for k,v in data.items() if k.endswith(".BNpcName")))
                description = "Travel, pickup, initiation and reward assistance. Complete the field objective manually."
                if handler:
                    description = "Pickup, combat, return and verified reward. Test under supervision."
                    if cat >= 13 and data["Rule"] == "1":
                        description = "Company defense, wave targeting, return and verified reward. Test under supervision."
                    elif src["Territory"] != start["Territory"]:
                        description = "Cross-zone pickup, objective travel, combat, return and verified reward. Test under supervision."
                else:
                    mechanics[(line[3], int(data["Rule"]), cost)] += 1
        if not all(int(loc["Territory"]) > 0 and all(math.isfinite(float(loc[c])) for c in "XYZ") for loc in locations):
            raise ValueError(f"Bad route point for leve {id_}")
        expected = [x["Name"], x["ClassJobLevel"], jobs[cat]["Name"], npcs[issuer]["Singular"],
                    npcs[recipient]["Singular"], str(cost), str(repeat)]
        if [line[j] for j in (1,2,4,6,7,8,9)] != expected:
            raise ValueError(f"Source fields changed for leve {id_}")
        status = "Implemented · needs testing" if handler and cost == 1 else "Partial"
        if cost == 10:
            description = ("10 allowances. Opt in and supervise the priced category, handoff and reward. " if handler
                           else "10 allowances. Automatic pickup blocked. ") + description
        totals[(line[3],status)] += 1
        if line[10:] != [status,description] and not args.write:
            raise ValueError(f"Coverage mismatch at {id_}. Review and use --write.")
        line[10:] = [status,description]
    if args.write:
        with Path("coverage.csv").open("w",encoding="utf-8",newline="") as fp:
            writer = csv.writer(fp, lineterminator="\n", quoting=csv.QUOTE_NONNUMERIC)
            fp.write(",".join(header)+"\n")
            for line in rows:
                writer.writerow([int(v) if j in (0,2,8,9) else v for j,v in enumerate(line)])
    print("Verified",len(rows),"named leves",dict(totals))
    print("Hand-ins by (allowances, deliveries)",dict(summary))
    print("Missing field handlers by (category, rule, cost)",dict(mechanics))
    print("Weighted sums for ordinary deliveries",dict(weights))

if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--sheets",type=Path,required=True)
    parser.add_argument("--input",type=Path,default=Path("coverage.csv"))
    parser.add_argument("--write",action="store_true")
    check(parser.parse_args())
