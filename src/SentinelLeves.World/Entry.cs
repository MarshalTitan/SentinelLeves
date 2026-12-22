using System.Linq;

namespace SentinelLeves;

internal sealed record Entry(ushort Id, string Title, string Intro, int Level, uint Category, string Job, string Type, string Site, Place? Issuer, Place? Destination, RoutePoint? ObjectivePoint, uint Xp, uint Gil, int Cost, int Repeats, string Rewards, Ingredient[] Required, string Task, Unlock[] Unlocks, int Rank, LeveRoute? Route, string Search, uint Icon, uint[] Goals)
{
	public Ingredient[] Materials { get; } = (from i in Required
		group i by i.Id into g
		select g.First()with
		{
			Count = g.Sum((Ingredient x) => x.Count)
		}).ToArray();

	public bool Trade
	{
		get
		{
			uint category = Category;
			if (category >= 5)
			{
				return category <= 12;
			}
			return false;
		}
	}

	public bool Delivery
	{
		get
		{
			if (!Trade)
			{
				return Category == 4;
			}
			return true;
		}
	}

	public bool Fighter
	{
		get
		{
			if (Category != 1)
			{
				return Category >= 13;
			}
			return true;
		}
	}

	public bool Gather
	{
		get
		{
			uint category = Category;
			if (category - 2 <= 1)
			{
				return true;
			}
			return false;
		}
	}

	public bool Prepared
	{
		get
		{
			if (Cost == 1 && Issuer != null && Destination != null)
			{
				if (!(Route != null) && (!Delivery || Required.Length == 0))
				{
					if (Gather)
					{
						return ObjectivePoint != null;
					}
					return false;
				}
				return true;
			}
			return false;
		}
	}

	public string Coverage
	{
		get
		{
			if (!Prepared)
			{
				if (!(Issuer != null))
				{
					return "Unsupported";
				}
				return "Partial";
			}
			return "Implemented · needs testing";
		}
	}

	public string Method
	{
		get
		{
			if (Cost <= 1)
			{
				return Details;
			}
			return "Large-scale menu may need manual selection. " + Details;
		}
	}

	private string Details
	{
		get
		{
			if (!(Route != null))
			{
				if (!(Issuer == null))
				{
					if (!Delivery)
					{
						if (!Gather)
						{
							return "Travel, pickup, initiation and reward assistance. Complete the field objective manually.";
						}
						return "Pickup, gathering points, matched slots and return. Handle tool or item mismatches in game.";
					}
					return "Pickup, inventory, recipient travel and delivery. Check repeat prompts and any unrecognized hand-in.";
				}
				return "Issuer not mapped. Reference only.";
			}
			return "Pickup, combat, return and verified reward. Test under supervision.";
		}
	}

	public bool Fits(uint job, int level)
	{
		bool flag = Level <= level;
		if (flag)
		{
			bool flag3;
			switch (Category)
			{
			case 2u:
				flag3 = job == 16;
				break;
			case 3u:
				flag3 = job == 17;
				break;
			case 4u:
				flag3 = job == 18;
				break;
			case 5u:
			case 6u:
			case 7u:
			case 8u:
			case 9u:
			case 10u:
			case 11u:
			case 12u:
				flag3 = job == Category + 3;
				break;
			default:
			{
				bool flag2;
				switch (job)
				{
				case 1u:
				case 2u:
				case 3u:
				case 4u:
				case 5u:
				case 6u:
				case 7u:
				case 19u:
				case 20u:
				case 21u:
				case 22u:
				case 23u:
				case 24u:
				case 25u:
				case 26u:
				case 27u:
				case 28u:
				case 29u:
				case 30u:
				case 31u:
				case 32u:
				case 33u:
				case 34u:
				case 35u:
				case 36u:
				case 37u:
				case 38u:
				case 39u:
				case 40u:
				case 41u:
				case 42u:
					flag2 = true;
					break;
				default:
					flag2 = false;
					break;
				}
				flag3 = flag2;
				break;
			}
			}
			flag = flag3;
		}
		return flag;
	}
}
