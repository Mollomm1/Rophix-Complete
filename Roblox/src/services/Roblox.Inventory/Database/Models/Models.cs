using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Roblox.Inventory.Database.Models;

public class UserAsset
{
	public long Id { get; set; }
	public long UserId { get; set; }
	public long AssetId { get; set; }
	public int AssetTypeId { get; set; }
	public string Name { get; set; } = "";
	public long SerialNumber { get; set; }
	public bool IsLimited { get; set; }
	public DateTime Created { get; set; }
	public DateTime Updated { get; set; }
}

public class UserCollection
{
	public long Id { get; set; }
	public long UserId { get; set; }
	public string ItemType { get; set; } = "";
	public long ItemTargetId { get; set; }
	public DateTime Created { get; set; }
}
