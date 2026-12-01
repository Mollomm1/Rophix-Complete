namespace Roblox.Notifications.Database.Models;

// one notification stream entry (NotificationStreamEntriesModel)
public class StreamNotification
{
	public long Id { get; set; }
	public string PublicId { get; set; } = "";
	public long UserId { get; set; }
	public string SourceType { get; set; } = ""; // FriendRequestReceived, FriendRequestAccepted, GroupJoinRequestAccepted
	public long RefId { get; set; } // the user or group the entry is about, for updates/revokes
	public string MetadataJson { get; set; } = "[]"; // metadataCollection, keys like 2021 (SenderUserId, AccepterGroupId...)
	public DateTime EventDate { get; set; }
	public bool IsInteracted { get; set; }
}

// when the stream was last opened, newer entries count as unread
public class StreamState
{
	public long UserId { get; set; }
	public DateTime LastCleared { get; set; }
}

// a developer's game update (develop /v1/gameUpdateNotifications), followers get a GameUpdate stream entry for it
public class GameUpdate
{
	public long Id { get; set; }
	public long UniverseId { get; set; }
	public long RootPlaceId { get; set; }
	public string UniverseName { get; set; } = "";
	public string Content { get; set; } = "";
	public DateTime CreatedOn { get; set; }
	public string CreatorType { get; set; } = "User";
	public long CreatorId { get; set; }
	public string CreatorName { get; set; } = "";
}

// one viewer's Seen / Played / Unfollowed on an update, counted once each (history views, play rate, unfollow rate)
public class GameUpdateInteraction
{
	public long Id { get; set; }
	public long GameUpdateId { get; set; }
	public long UserId { get; set; }
	public string Type { get; set; } = "";
}
