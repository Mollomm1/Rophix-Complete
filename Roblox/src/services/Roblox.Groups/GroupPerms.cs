using System.Text.Json;

namespace Roblox.Groups;

/// <summary>
/// 2021 role permissions. Stored per role as {"PostToWall":true,...}, missing keys fall back to the rank default.
/// Rank 0 is the guest role (non members), 255 the owner role.
/// </summary>
public static class GroupPerms
{
	public static readonly string[] All =
	{
		"ViewWall", "PostToWall", "DeleteFromWall", "ViewStatus", "PostToStatus",
		"ChangeRank", "InviteMembers", "RemoveMembers",
		"ManageRelationships", "ManageClan", "ViewAuditLogs",
		"SpendGroupFunds", "AdvertiseGroup", "CreateItems", "ManageItems", "AddGroupPlaces", "ManageGroupGames", "ViewGroupPayouts"
	};

	private static bool Default(string perm, int rank) => rank switch
	{
		255 => true,
		0 => perm is "ViewWall" or "ViewStatus",
		_ => perm is "ViewWall" or "PostToWall" or "ViewStatus"
	};

	public static Dictionary<string, bool> Parse(string? json, int rank)
	{
		var map = All.ToDictionary(p => p, p => Default(p, rank));
		try
		{
			using var d = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
			if (d.RootElement.ValueKind == JsonValueKind.Object)
				foreach (var p in d.RootElement.EnumerateObject())
					if (map.ContainsKey(p.Name) && p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
						map[p.Name] = p.Value.GetBoolean();
		}
		catch { } // bad json keeps the defaults
		return map;
	}

	// owner can do everything whatever the role says
	public static Dictionary<string, bool> For(Database.Models.GroupRole? role, bool owner) =>
		owner ? All.ToDictionary(p => p, _ => true) : Parse(role?.PermissionsJson, role?.Rank ?? 0);

	public static string Serialize(Dictionary<string, bool> map) => JsonSerializer.Serialize(map);

	// GroupPermissionsModel shape
	public static object Model(Dictionary<string, bool> p) => new
	{
		groupPostsPermissions = new
		{
			viewWall = p["ViewWall"], postToWall = p["PostToWall"], deleteFromWall = p["DeleteFromWall"],
			viewStatus = p["ViewStatus"], postToStatus = p["PostToStatus"]
		},
		groupMembershipPermissions = new
		{
			changeRank = p["ChangeRank"], inviteMembers = p["InviteMembers"], removeMembers = p["RemoveMembers"]
		},
		groupManagementPermissions = new
		{
			manageRelationships = p["ManageRelationships"], manageClan = p["ManageClan"], viewAuditLogs = p["ViewAuditLogs"]
		},
		groupEconomyPermissions = new
		{
			spendGroupFunds = p["SpendGroupFunds"], advertiseGroup = p["AdvertiseGroup"], createItems = p["CreateItems"],
			manageItems = p["ManageItems"], addGroupPlaces = p["AddGroupPlaces"], manageGroupGames = p["ManageGroupGames"],
			viewGroupPayouts = p["ViewGroupPayouts"]
		}
	};
}
