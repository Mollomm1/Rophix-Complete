namespace Roblox.Friends.Database.Models;

public class Friendship
{
	public long Id { get; set; }
	public long UserId { get; set; }
	public long FriendId { get; set; }
	public DateTime Created { get; set; }
}

public class FriendRequest
{
	public long Id { get; set; }
	public long RequesterId { get; set; }
	public long TargetId { get; set; }
	public DateTime Created { get; set; }
	public string? OriginSource { get; set; }
}

public class Follow
{
	public long Id { get; set; }
	public long FollowerId { get; set; }
	public long FolloweeId { get; set; }
	public DateTime Created { get; set; }
}
