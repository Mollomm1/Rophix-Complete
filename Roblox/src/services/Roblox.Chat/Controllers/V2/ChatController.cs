using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Roblox.Authentication.Client;
using Roblox.Chat.Database;
using Roblox.Chat.Database.Models;
using Roblox.Chat.Services;

namespace Roblox.Chat.Controllers.V2;

// chat.roblox.com v2 from the 2021E swagger. realtime (signalr) is replaced by client polling
[ApiController]
[Route("/v2")]
[ApiExplorerSettings(GroupName = "v2")]
public class ChatController : ControllerBase
{

	private const string OneToOne = "OneToOneConversation";
	private const string MultiUser = "MultiUserConversation";
	private const string CloudEditType = "CloudEditConversation"; // studio team create, not listed on the site

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly People _people;
	private readonly IDistributedCache _cache;
	private readonly Realtime _rt;
	private readonly int _maxMessage;
	private readonly int _maxGroup;
	private const int MaxTitle = 150;

	private readonly Roblox.AccountSettings.Client.PrivacyClient _privacy;
	private readonly Roblox.TextFilter.Client.TextFilterClient _filter;

	public ChatController(AppDbContext db, AuthClient auth, People people, IDistributedCache cache, Realtime rt, IConfiguration config,
		Roblox.AccountSettings.Client.PrivacyClient privacy, Roblox.TextFilter.Client.TextFilterClient filter)
	{
		_privacy = privacy;
		_filter = filter;
		_rt = rt;
		_db = db;
		_auth = auth;
		_people = people;
		_cache = cache;
		_maxMessage = config.GetValue("Chat:MaxMessageLength", 160);
		_maxGroup = config.GetValue("Chat:MaxGroupSize", 6);
	}

	private static IActionResult Fail(int status, int code, string message) =>
		new ObjectResult(new { errors = new[] { new { code, message } } }) { StatusCode = status };

	private static IActionResult Denied() => Fail(401, 0, "Authorization has been denied for this request.");

	private string? Cookie => Request.Cookies[".ROBLOSECURITY"];

	private async Task<SessionCheck?> SessionAsync() => await _auth.ValidateSessionAsync(Cookie);

	// posts need the csrf token, frontend retries with the header we hand back
	private async Task<(long? me, IActionResult? fail)> WriterAsync()
	{
		var s = await SessionAsync();
		if (s == null) return (null, Denied());
		if (!string.IsNullOrEmpty(s.CsrfToken) && Request.Headers["X-CSRF-TOKEN"].ToString() != s.CsrfToken)
		{
			Response.Headers["x-csrf-token"] = s.CsrfToken;
			return (null, Fail(403, 0, "Token Validation Failed"));
		}
		return (s.UserId, null);
	}

	private static string Iso(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss.fffZ");

	private IQueryable<Participant> Active => _db.Participants.Where(p => p.LeftAt == null);

	private Task<List<long>> MemberIdsAsync(long conversationId) =>
		Active.Where(p => p.ConversationId == conversationId).Select(p => p.UserId).ToListAsync();

	// others get the event, the sender's other tabs get the BySelf flavour like 2021
	private async Task NotifyMembersAsync(long conversationId, long actor, string type, string? selfType = null, object? extra = null)
	{
		var ids = await MemberIdsAsync(conversationId);
		var ns = await _db.Conversations.AnyAsync(c => c.Id == conversationId && c.Type == CloudEditType) ? "CloudEditChatNotifications" : "ChatNotifications";
		await _rt.ChatAsync(ids.Where(x => x != actor), Detail(type, conversationId, actor, extra), ns);
		if (selfType != null) await _rt.ChatAsync(new[] { actor }, Detail(selfType, conversationId, actor, extra), ns);
	}

	private static Dictionary<string, object?> Detail(string type, long conversationId, long actor, object? extra)
	{
		var d = new Dictionary<string, object?> { ["Type"] = type, ["ConversationId"] = conversationId, ["ActorUserId"] = actor };
		if (extra != null) foreach (var p in extra.GetType().GetProperties()) d[p.Name] = p.GetValue(extra);
		return d;
	}

	private Task<Participant?> MembershipAsync(long me, long conversationId) =>
		Active.FirstOrDefaultAsync(p => p.ConversationId == conversationId && p.UserId == me);

	private async Task<object> ParticipantAsync(long userId)
	{
		var (name, display) = await _people.NamesAsync(userId);
		return new { type = "User", targetId = userId, name, displayName = display };
	}

	private async Task<object> ShapeConversationAsync(Conversation c, long me)
	{
		var members = await Active.Where(p => p.ConversationId == c.Id).OrderBy(p => p.JoinedAt).ToListAsync();
		var mine = members.FirstOrDefault(p => p.UserId == me);
		var parts = new List<object>();
		var others = new List<string>();
		foreach (var m in members)
		{
			parts.Add(await ParticipantAsync(m.UserId));
			if (m.UserId != me) others.Add((await _people.NamesAsync(m.UserId)).display);
		}
		// default titles are built for whoever is looking
		var title = c.Title ?? (others.Count == 0 ? "Chat" : string.Join(", ", others));
		var lastRead = mine?.LastReadAt ?? DateTime.MinValue;
		var unread = await _db.Messages.AnyAsync(x => x.ConversationId == c.Id && x.SenderId != me && x.Sent > lastRead);
		return new
		{
			id = c.Id,
			title,
			initiator = await ParticipantAsync(c.InitiatorId),
			hasUnreadMessages = unread,
			participants = parts,
			conversationType = c.Type,
			conversationTitle = new { titleForViewer = title, isDefaultTitle = c.Title == null },
			lastUpdated = Iso(c.Updated),
			conversationUniverse = c.UniverseId == null ? null : new { universeId = c.UniverseId, rootPlaceId = c.RootPlaceId ?? 0 }
		};
	}

	private static object ShapeMessage(Message m, long me, DateTime myLastRead) => new
	{
		id = m.Id,
		senderType = "User",
		sent = Iso(m.Sent),
		read = m.SenderId == me || m.Sent <= myLastRead,
		messageType = m.MessageType,
		decorators = Array.Empty<string>(),
		senderTargetId = m.SenderId,
		content = m.Content,
		link = m.MessageType == "Link" ? new { type = "Game", game = new { universeId = m.LinkUniverseId ?? 0 } } : null,
		eventBased = m.MessageType == "EventBased"
			? new { type = m.EventType ?? "SetConversationUniverse", setConversationUniverse = new { actorUserId = m.SenderId, universeId = m.LinkUniverseId ?? 0 } }
			: null
	};

	private static List<long> Ids(string? raw) =>
		(raw ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => long.TryParse(x.Trim(), out var v) ? v : 0).Where(x => x > 0).Distinct().ToList();

	// ?conversationIds=1&conversationIds=2 or ?conversationIds=1,2
	private List<long> ConversationIdsFromQuery() =>
		Ids(string.Join(",", Request.Query["conversationIds"].Select(v => v ?? "")));

	private async Task<Message> AddMessageAsync(long conversationId, long sender, string type, string content, long? universe = null, string? eventType = null)
	{
		var now = DateTime.UtcNow;
		var m = new Message { Id = Guid.NewGuid().ToString(), ConversationId = conversationId, SenderId = sender, MessageType = type, Content = content, LinkUniverseId = universe, EventType = eventType, Sent = now };
		_db.Messages.Add(m);
		var conv = await _db.Conversations.FindAsync(conversationId);
		if (conv != null) conv.Updated = now;
		var mine = await MembershipAsync(sender, conversationId);
		if (mine != null) mine.LastReadAt = now; // your own message is read
		await _db.SaveChangesAsync();
		await _cache.RemoveAsync(TypingKey(conversationId, sender));
		return m;
	}

	/// <summary>
	/// For every authenticated user, the clients hit this endpoint to get the chat related settings
	/// </summary>
	[HttpGet("chat-settings")]
	public async Task<IActionResult> ChatSettings()
	{
		if (await SessionAsync() == null) return Denied();
		return Ok(new { chatEnabled = true, isActiveChatUser = true });
	}

	/// <summary>
	/// Get Chat metadata.
	/// </summary>
	[HttpGet("metadata")]
	public IActionResult Metadata() => Ok(new
	{
		isChatEnabledByPrivacySetting = "Enabled",
		languageForPrivacySettingUnavailable = "Chat is currently unavailable",
		maxConversationTitleLength = MaxTitle,
		numberOfMembersForPartyChrome = _maxGroup,
		partyChromeDisplayTimeStampInterval = 300000,
		signalRDisconnectionResponseInMilliseconds = 3000,
		typingInChatFromSenderThrottleMs = 5000,
		typingInChatForReceiverExpirationMs = 8000,
		relativeValueToRecordUiPerformance = 0.0,
		isChatDataFromLocalStorageEnabled = false,
		chatDataFromLocalStorageExpirationSeconds = 30,
		isUsingCacheToLoadFriendsInfoEnabled = false,
		cachedDataFromLocalStorageExpirationMS = 30000,
		senderTypesForUnknownMessageTypeError = new[] { "User" },
		isInvalidMessageTypeFallbackEnabled = false,
		isRespectingMessageTypeEnabled = true,
		validMessageTypesWhiteList = new[] { "PlainText", "Link", "EventBased" },
		shouldRespectConversationHasUnreadMessageToMarkAsRead = true,
		isVoiceChatForClientSideEnabled = false,
		isAliasChatForClientSideEnabled = false,
		isPlayTogetherForGameCardsEnabled = true,
		isRoactChatEnabled = false
	});

	/// <summary>
	/// Gets the rollout settings for requested feature
	/// </summary>
	[HttpGet("get-rollout-settings")]
	public IActionResult RolloutSettings([FromQuery] string[]? featureNames) =>
		Ok(new { rolloutFeatures = (featureNames ?? Array.Empty<string>()).Select(f => new { featureName = f, isRolloutEnabled = false }) });

	/// <summary>
	/// Gets all conversations associated with the logged-in User
	/// </summary>
	[HttpGet("get-user-conversations")]
	public async Task<IActionResult> UserConversations([FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 10)
	{
		var s = await SessionAsync();
		if (s == null) return Denied();
		pageSize = Math.Clamp(pageSize, 1, 100);
		var ids = Active.Where(p => p.UserId == s.UserId).Select(p => p.ConversationId);
		var convs = await _db.Conversations.Where(c => ids.Contains(c.Id) && c.Type != CloudEditType).OrderByDescending(c => c.Updated)
			.Skip((Math.Max(1, pageNumber) - 1) * pageSize).Take(pageSize).ToListAsync();
		var list = new List<object>();
		foreach (var c in convs) list.Add(await ShapeConversationAsync(c, s.UserId));
		return Ok(list);
	}

	/// <summary>
	/// Gets conversations for the conversationIds specified in the parameters
	/// </summary>
	[HttpGet("get-conversations")]
	public async Task<IActionResult> Conversations()
	{
		var s = await SessionAsync();
		if (s == null) return Denied();
		var want = ConversationIdsFromQuery();
		var mine = await Active.Where(p => p.UserId == s.UserId && want.Contains(p.ConversationId)).Select(p => p.ConversationId).ToListAsync();
		var convs = await _db.Conversations.Where(c => mine.Contains(c.Id)).ToListAsync();
		var list = new List<object>();
		foreach (var c in convs) list.Add(await ShapeConversationAsync(c, s.UserId));
		return Ok(list);
	}

	/// <summary>
	/// Gets messages corresponding to the given conversationId
	/// </summary>
	[HttpGet("get-messages")]
	public async Task<IActionResult> Messages([FromQuery] long conversationId, [FromQuery] int pageSize = 30, [FromQuery] string? exclusiveStartMessageId = null)
	{
		var s = await SessionAsync();
		if (s == null) return Denied();
		var mine = await MembershipAsync(s.UserId, conversationId);
		if (mine == null) return Fail(403, 1, "The user is not a participant in the conversation.");
		pageSize = Math.Clamp(pageSize, 1, 100);
		var q = _db.Messages.Where(m => m.ConversationId == conversationId && m.Sent >= mine.JoinedAt);
		if (!string.IsNullOrEmpty(exclusiveStartMessageId))
		{
			var start = await _db.Messages.FindAsync(exclusiveStartMessageId);
			if (start != null) q = q.Where(m => m.Sent < start.Sent);
		}
		var rows = await q.OrderByDescending(m => m.Sent).Take(pageSize).ToListAsync(); // newest first like 2021
		return Ok(rows.Select(m => ShapeMessage(m, s.UserId, mine.LastReadAt)));
	}

	/// <summary>
	/// Gets latest messages corresponding to the given list of conversation Ids
	/// </summary>
	[HttpGet("multi-get-latest-messages")]
	public Task<IActionResult> LatestMessages([FromQuery] int pageSize = 1) => LatestAsync(pageSize, false);

	/// <summary>
	/// Gets the unread messages for the conversationIds specified in the parameters
	/// </summary>
	[HttpGet("get-unread-messages")]
	public Task<IActionResult> UnreadMessages([FromQuery] int pageSize = 30) => LatestAsync(pageSize, true);

	private async Task<IActionResult> LatestAsync(int pageSize, bool unreadOnly)
	{
		var s = await SessionAsync();
		if (s == null) return Denied();
		pageSize = Math.Clamp(pageSize, 1, 100);
		var want = ConversationIdsFromQuery();
		var members = await Active.Where(p => p.UserId == s.UserId && want.Contains(p.ConversationId)).ToListAsync();
		var list = new List<object>();
		foreach (var m in members)
		{
			var q = _db.Messages.Where(x => x.ConversationId == m.ConversationId && x.Sent >= m.JoinedAt);
			if (unreadOnly) q = q.Where(x => x.SenderId != s.UserId && x.Sent > m.LastReadAt);
			var rows = await q.OrderByDescending(x => x.Sent).Take(pageSize).ToListAsync();
			list.Add(new { conversationId = m.ConversationId, chatMessages = rows.Select(x => ShapeMessage(x, s.UserId, m.LastReadAt)) });
		}
		return Ok(list);
	}

	/// <summary>
	/// Gets the count of unread conversations
	/// </summary>
	[HttpGet("get-unread-conversation-count")]
	public async Task<IActionResult> UnreadCount()
	{
		var s = await SessionAsync();
		if (s == null) return Denied();
		var cloud = _db.Conversations.Where(c => c.Type == CloudEditType).Select(c => c.Id);
		var mine = await Active.Where(p => p.UserId == s.UserId && !cloud.Contains(p.ConversationId)).ToListAsync();
		var count = 0;
		foreach (var m in mine)
			if (await _db.Messages.AnyAsync(x => x.ConversationId == m.ConversationId && x.SenderId != s.UserId && x.Sent > m.LastReadAt)) count++;
		return Ok(new { count });
	}

	/// <summary>
	/// Gets a list of unread conversations
	/// </summary>
	[HttpGet("get-unread-conversations")]
	public async Task<IActionResult> UnreadConversations([FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 10)
	{
		var s = await SessionAsync();
		if (s == null) return Denied();
		var cloud = _db.Conversations.Where(c => c.Type == CloudEditType).Select(c => c.Id);
		var mine = await Active.Where(p => p.UserId == s.UserId && !cloud.Contains(p.ConversationId)).ToListAsync();
		var unread = new List<long>();
		foreach (var m in mine)
			if (await _db.Messages.AnyAsync(x => x.ConversationId == m.ConversationId && x.SenderId != s.UserId && x.Sent > m.LastReadAt)) unread.Add(m.ConversationId);
		pageSize = Math.Clamp(pageSize, 1, 100);
		var convs = await _db.Conversations.Where(c => unread.Contains(c.Id)).OrderByDescending(c => c.Updated)
			.Skip((Math.Max(1, pageNumber) - 1) * pageSize).Take(pageSize).ToListAsync();
		var list = new List<object>();
		foreach (var c in convs) list.Add(await ShapeConversationAsync(c, s.UserId));
		return Ok(list);
	}

	public class MarkAsReadRequest { public long conversationId { get; set; } public string? endMessageId { get; set; } }

	/// <summary>
	/// Mark the specified conversation messages as read
	/// </summary>
	[HttpPost("mark-as-read")]
	public async Task<IActionResult> MarkAsRead([FromBody] MarkAsReadRequest r)
	{
		var (me, fail) = await WriterAsync();
		if (fail != null) return fail;
		var mine = await MembershipAsync(me!.Value, r.conversationId);
		if (mine == null) return Fail(403, 1, "The user is not a participant in the conversation.");
		var upto = DateTime.UtcNow;
		if (!string.IsNullOrEmpty(r.endMessageId))
		{
			var end = await _db.Messages.FindAsync(r.endMessageId);
			if (end != null && end.ConversationId == r.conversationId) upto = end.Sent;
		}
		if (upto > mine.LastReadAt) { mine.LastReadAt = upto; await _db.SaveChangesAsync(); }
		await _rt.ChatAsync(new[] { me.Value }, Detail("MessageMarkedAsRead", r.conversationId, me.Value, null)); // other tabs clear their bold
		return Ok(new { resultType = "Success" });
	}

	public class MarkAsSeenRequest { public long[]? conversationsToMarkSeen { get; set; } }

	/// <summary>
	/// Mark the specified conversation messages as seen
	/// </summary>
	[HttpPost("mark-as-seen")]
	public async Task<IActionResult> MarkAsSeen([FromBody] MarkAsSeenRequest r)
	{
		var (_, fail) = await WriterAsync();
		if (fail != null) return fail;
		return Ok(new { resultType = "Success" }); // seen only drove the old notification badge
	}

	public class SendMessageRequest { public string? message { get; set; } public long conversationId { get; set; } public string[]? decorators { get; set; } }

	/// <summary>
	/// Sends a chat message
	/// </summary>
	[HttpPost("send-message")]
	public async Task<IActionResult> SendMessage([FromBody] SendMessageRequest r)
	{
		var (me, fail) = await WriterAsync();
		if (fail != null) return fail;
		if (await MembershipAsync(me!.Value, r.conversationId) == null) return Fail(403, 1, "The user is not a participant in the conversation.");
		if (await BlockedInOneToOneAsync(me.Value, r.conversationId)) return Fail(403, 7, "You can not send messages to this user.");
		var text = (r.message ?? "").Trim();
		if (text.Length == 0) return Fail(400, 2, "The message is empty.");
		if (text.Length > _maxMessage) text = text[.._maxMessage];
		// same filter as game chat, with the sender's last few lines ("nig" / "ga" split over messages). Stored filtered,
		// the strict version: one copy is read by every member, any of whom may be under 13
		var filtered = await _filter.FilterAsync(text, me.Value, chat: true);
		if (filtered == null) return Fail(503, 0, Roblox.TextFilter.Client.TextFilterClient.Unavailable);
		var wasFiltered = filtered.Under13 != text;
		text = filtered.Under13;
		var m = await AddMessageAsync(r.conversationId, me.Value, "PlainText", text);
		await NotifyMembersAsync(r.conversationId, me.Value, "NewMessage", "NewMessageBySelf", new { MessageId = m.Id });
		return Ok(new { content = m.Content, filteredForReceivers = wasFiltered, messageId = m.Id, sent = Iso(m.Sent), messageType = m.MessageType, resultType = "Success", statusMessage = "" });
	}

	public class SendGameLinkRequest { public long universeId { get; set; } public long conversationId { get; set; } public string[]? decorators { get; set; } }

	[HttpPost("send-game-link-message")]
	public async Task<IActionResult> SendGameLink([FromBody] SendGameLinkRequest r)
	{
		var (me, fail) = await WriterAsync();
		if (fail != null) return fail;
		if (await MembershipAsync(me!.Value, r.conversationId) == null) return Fail(403, 1, "The user is not a participant in the conversation.");
		if (r.universeId <= 0) return Fail(400, 3, "Invalid universe.");
		var m = await AddMessageAsync(r.conversationId, me.Value, "Link", "", r.universeId);
		await NotifyMembersAsync(r.conversationId, me.Value, "NewMessage", "NewMessageBySelf", new { MessageId = m.Id });
		return Ok(new { chatMessageLinkType = "Game", messageId = m.Id, sent = Iso(m.Sent), messageType = "Link", resultType = "Success", statusMessage = "" });
	}

	public class OneToOneRequest { public long participantUserId { get; set; } }

	/// <summary>
	/// Creates a new one-on-one conversation
	/// </summary>
	[HttpPost("start-one-to-one-conversation")]
	public async Task<IActionResult> StartOneToOne([FromBody] OneToOneRequest r)
	{
		var (me, fail) = await WriterAsync();
		if (fail != null) return fail;
		var other = r.participantUserId;
		if (other <= 0 || other == me) return Fail(400, 4, "Invalid participant.");
		// one thread per pair, reopened if it exists
		var existing = await _db.Conversations.Where(c => c.Type == OneToOne
				&& Active.Any(p => p.ConversationId == c.Id && p.UserId == me)
				&& _db.Participants.Any(p => p.ConversationId == c.Id && p.UserId == other))
			.FirstOrDefaultAsync();
		if (existing != null) return Ok(new { conversation = await ShapeConversationAsync(existing, me!.Value), rejectedParticipants = Array.Empty<object>(), resultType = "Success", statusMessage = "" });

		var friends = await _people.FriendsAmongAsync(Cookie, me!.Value, new[] { other });
		if (!friends.Contains(other))
			return Ok(new { conversation = (object?)null, rejectedParticipants = new[] { await RejectedAsync(other, "NotFriends") }, resultType = "Success", statusMessage = "" });
		var (chatOk, why) = await _privacy.CheckAsync("appChat", me.Value, other);
		if (!chatOk)
			return Ok(new { conversation = (object?)null, rejectedParticipants = new[] { await RejectedAsync(other, why == "Blocked" ? "Blocked" : "PrivacySettings") }, resultType = "Success", statusMessage = "" });

		var c = await CreateAsync(OneToOne, me.Value, new[] { other }, null);
		await NotifyMembersAsync(c.Id, me.Value, "AddedToConversation");
		return Ok(new { conversation = await ShapeConversationAsync(c, me.Value), rejectedParticipants = Array.Empty<object>(), resultType = "Success", statusMessage = "" });
	}

	public class GroupRequest { public long[]? participantUserIds { get; set; } public string? title { get; set; } }

	/// <summary>
	/// Creates a new group conversation
	/// </summary>
	[HttpPost("start-group-conversation")]
	public async Task<IActionResult> StartGroup([FromBody] GroupRequest r)
	{
		var (me, fail) = await WriterAsync();
		if (fail != null) return fail;
		var want = (r.participantUserIds ?? Array.Empty<long>()).Where(x => x > 0 && x != me).Distinct().ToList();
		var friends = await _people.FriendsAmongAsync(Cookie, me!.Value, want);
		var closed = await ChatClosedAsync(me.Value, want.Where(friends.Contains));
		var ok = want.Where(x => friends.Contains(x) && !closed.Contains(x)).Take(_maxGroup - 1).ToList();
		var rejected = new List<object>();
		foreach (var id in want.Where(x => !ok.Contains(x))) rejected.Add(await RejectedAsync(id, !friends.Contains(id) ? "NotFriends" : closed.Contains(id) ? "PrivacySettings" : "MaxLimitExceeded"));
		if (ok.Count < 2) return Ok(new { conversation = (object?)null, rejectedParticipants = rejected, resultType = "Success", statusMessage = "A group needs at least two friends." });
		var title = string.IsNullOrWhiteSpace(r.title) ? null : r.title.Trim()[..Math.Min(MaxTitle, r.title.Trim().Length)];
		if (title != null)
		{
			title = await _filter.PublicAsync(title, me.Value);
			if (title == null) return Fail(503, 0, Roblox.TextFilter.Client.TextFilterClient.Unavailable);
		}
		var c = await CreateAsync(MultiUser, me.Value, ok, title);
		await NotifyMembersAsync(c.Id, me.Value, "AddedToConversation");
		return Ok(new { conversation = await ShapeConversationAsync(c, me.Value), rejectedParticipants = rejected, resultType = "Success", statusMessage = "" });
	}

	// friends whose "who can chat with me" keeps us out
	private async Task<HashSet<long>> ChatClosedAsync(long me, IEnumerable<long> ids)
	{
		var closed = new HashSet<long>();
		foreach (var id in ids) if (!(await _privacy.CheckAsync("appChat", me, id)).allowed) closed.Add(id);
		return closed;
	}

	private async Task<bool> BlockedInOneToOneAsync(long me, long conversationId)
	{
		var c = await _db.Conversations.FindAsync(conversationId);
		if (c == null || c.Type != OneToOne) return false;
		var other = await _db.Participants.Where(p => p.ConversationId == conversationId && p.UserId != me).Select(p => p.UserId).FirstOrDefaultAsync();
		return other != 0 && await _privacy.BlockedAsync(me, other);
	}

	private async Task<object> RejectedAsync(long userId, string reason)
	{
		var (name, display) = await _people.NamesAsync(userId);
		return new { rejectedReason = reason, type = "User", targetId = userId, name, displayName = display };
	}

	private async Task<Conversation> CreateAsync(string type, long me, IEnumerable<long> others, string? title)
	{
		var now = DateTime.UtcNow;
		var c = new Conversation { Type = type, InitiatorId = me, Title = title, Created = now, Updated = now };
		_db.Conversations.Add(c);
		await _db.SaveChangesAsync();
		foreach (var id in others.Prepend(me))
			_db.Participants.Add(new Participant { ConversationId = c.Id, UserId = id, JoinedAt = now, LastReadAt = now });
		await _db.SaveChangesAsync();
		return c;
	}

	public class AddUsersRequest { public long[]? participantUserIds { get; set; } public long conversationId { get; set; } }

	/// <summary>
	/// Adds users to an existing conversation
	/// </summary>
	[HttpPost("add-to-conversation")]
	public async Task<IActionResult> AddUsers([FromBody] AddUsersRequest r)
	{
		var (me, fail) = await WriterAsync();
		if (fail != null) return fail;
		var c = await _db.Conversations.FindAsync(r.conversationId);
		if (c != null && c.Type == CloudEditType) return await AddToCloudEditAsync(c, me!.Value, r.participantUserIds);
		if (c == null || await MembershipAsync(me!.Value, c.Id) == null) return Fail(403, 1, "The user is not a participant in the conversation.");
		if (c.Type != MultiUser) return Fail(400, 5, "Only group conversations take new members.");
		var current = await Active.Where(p => p.ConversationId == c.Id).Select(p => p.UserId).ToListAsync();
		var want = (r.participantUserIds ?? Array.Empty<long>()).Where(x => x > 0 && !current.Contains(x)).Distinct().ToList();
		var friends = await _people.FriendsAmongAsync(Cookie, me.Value, want);
		var closed = await ChatClosedAsync(me.Value, want.Where(friends.Contains));
		var room = Math.Max(0, _maxGroup - current.Count);
		var ok = want.Where(x => friends.Contains(x) && !closed.Contains(x)).Take(room).ToList();
		var rejected = new List<object>();
		foreach (var id in want.Where(x => !ok.Contains(x))) rejected.Add(await RejectedAsync(id, !friends.Contains(id) ? "NotFriends" : closed.Contains(id) ? "PrivacySettings" : "MaxLimitExceeded"));
		var now = DateTime.UtcNow;
		foreach (var id in ok)
		{
			var old = await _db.Participants.FirstOrDefaultAsync(p => p.ConversationId == c.Id && p.UserId == id);
			if (old != null) { old.LeftAt = null; old.JoinedAt = now; old.LastReadAt = now; }
			else _db.Participants.Add(new Participant { ConversationId = c.Id, UserId = id, JoinedAt = now, LastReadAt = now });
		}
		c.Updated = now;
		await _db.SaveChangesAsync();
		if (ok.Count > 0)
		{
			await _rt.ChatAsync(ok, Detail("AddedToConversation", c.Id, me.Value, null));
			await _rt.ChatAsync(current, Detail("ParticipantAdded", c.Id, me.Value, new { UserIds = ok }));
		}
		return Ok(new { conversationId = c.Id, rejectedParticipants = rejected, resultType = "Success", statusMessage = "" });
	}

	public class RemoveUserRequest { public long participantUserId { get; set; } public long conversationId { get; set; } }

	/// <summary>
	/// Removes a user from an existing conversation
	/// </summary>
	[HttpPost("remove-from-conversation")]
	public async Task<IActionResult> RemoveUser([FromBody] RemoveUserRequest r)
	{
		var (me, fail) = await WriterAsync();
		if (fail != null) return fail;
		var c = await _db.Conversations.FindAsync(r.conversationId);
		if (c == null || await MembershipAsync(me!.Value, c.Id) == null) return Fail(403, 1, "The user is not a participant in the conversation.");
		if (c.Type != MultiUser) return Fail(400, 5, "Only group conversations can lose members.");
		// anyone can leave, only the creator removes others
		if (r.participantUserId != me && c.InitiatorId != me) return Fail(403, 6, "Only the group creator can remove members.");
		var target = await MembershipAsync(r.participantUserId, c.Id);
		if (target != null)
		{
			target.LeftAt = DateTime.UtcNow;
			c.Updated = DateTime.UtcNow;
			await _db.SaveChangesAsync();
			await _rt.ChatAsync(new[] { r.participantUserId }, Detail("RemovedFromConversation", c.Id, me.Value, null));
			await _rt.ChatAsync(await MemberIdsAsync(c.Id), Detail("ParticipantLeft", c.Id, me.Value, new { UserId = r.participantUserId }));
		}
		return Ok(new { conversationId = c.Id, resultType = "Success", statusMessage = "" });
	}

	public class RenameRequest { public long conversationId { get; set; } public string? newTitle { get; set; } }

	/// <summary>
	/// Renames the title of an existing conversation
	/// </summary>
	[HttpPost("rename-group-conversation")]
	public async Task<IActionResult> Rename([FromBody] RenameRequest r)
	{
		var (me, fail) = await WriterAsync();
		if (fail != null) return fail;
		var c = await _db.Conversations.FindAsync(r.conversationId);
		if (c == null || await MembershipAsync(me!.Value, c.Id) == null) return Fail(403, 1, "The user is not a participant in the conversation.");
		if (c.Type != MultiUser) return Fail(400, 5, "Only group conversations can be renamed.");
		var t = (r.newTitle ?? "").Trim();
		if (t.Length > 0)
		{
			var ft = await _filter.PublicAsync(t[..Math.Min(MaxTitle, t.Length)], me.Value);
			if (ft == null) return Fail(503, 0, Roblox.TextFilter.Client.TextFilterClient.Unavailable);
			t = ft;
		}
		c.Title = t.Length == 0 ? null : t[..Math.Min(MaxTitle, t.Length)];
		c.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		await NotifyMembersAsync(c.Id, me.Value, "RenamedGroupConversation", "RenamedGroupConversation");
		var shaped = await ShapeConversationAsync(c, me.Value);
		var title = (string)shaped.GetType().GetProperty("title")!.GetValue(shaped)!;
		return Ok(new { conversationTitle = title, resultType = "Success", title = new { titleForViewer = title, isDefaultTitle = c.Title == null }, statusMessage = "" });
	}

	public class UniverseRequest { public long conversationId { get; set; } public long universeId { get; set; } }

	/// <summary>
	/// Adds or updates universe associated with a conversation
	/// </summary>
	[HttpPost("set-conversation-universe")]
	public async Task<IActionResult> SetUniverse([FromBody] UniverseRequest r)
	{
		var (me, fail) = await WriterAsync();
		if (fail != null) return fail;
		var c = await _db.Conversations.FindAsync(r.conversationId);
		if (c == null || await MembershipAsync(me!.Value, c.Id) == null) return Fail(403, 1, "The user is not a participant in the conversation.");
		c.UniverseId = r.universeId;
		await _db.SaveChangesAsync();
		await AddMessageAsync(c.Id, me.Value, "EventBased", "", r.universeId, "SetConversationUniverse");
		await NotifyMembersAsync(c.Id, me.Value, "ConversationUniverseChanged", "ConversationUniverseChanged");
		return Ok(new { statusMessage = "Success" });
	}

	public class ResetUniverseRequest { public long conversationId { get; set; } }

	/// <summary>
	/// Removes universe associated with a conversation
	/// </summary>
	[HttpPost("reset-conversation-universe")]
	public async Task<IActionResult> ResetUniverse([FromBody] ResetUniverseRequest r)
	{
		var (me, fail) = await WriterAsync();
		if (fail != null) return fail;
		var c = await _db.Conversations.FindAsync(r.conversationId);
		if (c == null || await MembershipAsync(me!.Value, c.Id) == null) return Fail(403, 1, "The user is not a participant in the conversation.");
		c.UniverseId = null;
		c.RootPlaceId = null;
		await _db.SaveChangesAsync();
		return Ok(new { statusMessage = "Success" });
	}

	/// <summary>
	/// Creates a new cloud edit conversation
	/// </summary>
	[HttpPost("start-cloud-edit-conversation")]
	public async Task<IActionResult> CloudEdit([FromBody] CloudEditRequest r)
	{
		var (me, fail) = await WriterAsync();
		if (fail != null) return fail;
		var (canEdit, universeId) = await _people.CanEditPlaceAsync(r.placeId, me!.Value);
		if (!canEdit) return Fail(403, 1, "You can't edit this place.");
		// one team create chat per place, editors join it when they open the session
		var c = await _db.Conversations.FirstOrDefaultAsync(x => x.Type == CloudEditType && x.RootPlaceId == r.placeId);
		var now = DateTime.UtcNow;
		if (c == null)
		{
			c = new Conversation { Type = CloudEditType, InitiatorId = me.Value, Title = "Team Create", UniverseId = universeId, RootPlaceId = r.placeId, Created = now, Updated = now };
			_db.Conversations.Add(c);
			await _db.SaveChangesAsync();
		}
		var part = await _db.Participants.FirstOrDefaultAsync(p => p.ConversationId == c.Id && p.UserId == me.Value);
		if (part == null || part.LeftAt != null)
		{
			if (part == null) _db.Participants.Add(new Participant { ConversationId = c.Id, UserId = me.Value, JoinedAt = now, LastReadAt = now });
			else { part.LeftAt = null; part.JoinedAt = now; }
			await _db.SaveChangesAsync();
			await NotifyMembersAsync(c.Id, me.Value, "ParticipantAdded");
		}
		return Ok(new { conversation = await ShapeConversationAsync(c, me.Value), rejectedParticipants = Array.Empty<object>(), resultType = "Success", statusMessage = "" });
	}

	public class CloudEditRequest { public long placeId { get; set; } }

	// studio adds itself (and whoever joins the session) right after start-cloud-edit-conversation; the place's
	// editors belong in its chat, friends and group size don't matter here
	private async Task<IActionResult> AddToCloudEditAsync(Conversation c, long me, long[]? ids)
	{
		var placeId = c.RootPlaceId ?? 0;
		if (!(await _people.CanEditPlaceAsync(placeId, me)).canEdit) return Fail(403, 1, "The user is not a participant in the conversation.");
		var now = DateTime.UtcNow;
		var added = new List<long>();
		var rejected = new List<object>();
		foreach (var id in (ids ?? Array.Empty<long>()).Where(x => x > 0).Distinct())
		{
			if (!(await _people.CanEditPlaceAsync(placeId, id)).canEdit) { rejected.Add(await RejectedAsync(id, "NotAllowed")); continue; }
			var old = await _db.Participants.FirstOrDefaultAsync(p => p.ConversationId == c.Id && p.UserId == id);
			if (old != null && old.LeftAt == null) continue; // already in
			if (old != null) { old.LeftAt = null; old.JoinedAt = now; old.LastReadAt = now; }
			else _db.Participants.Add(new Participant { ConversationId = c.Id, UserId = id, JoinedAt = now, LastReadAt = now });
			added.Add(id);
		}
		c.Updated = now;
		await _db.SaveChangesAsync();
		if (added.Count > 0)
		{
			var current = await Active.Where(p => p.ConversationId == c.Id && !added.Contains(p.UserId)).Select(p => p.UserId).ToListAsync();
			await _rt.ChatAsync(added, Detail("AddedToConversation", c.Id, me, null), "CloudEditChatNotifications");
			await _rt.ChatAsync(current, Detail("ParticipantAdded", c.Id, me, new { UserIds = added }), "CloudEditChatNotifications");
		}
		return Ok(new { conversationId = c.Id, rejectedParticipants = rejected, resultType = "Success", statusMessage = "" });
	}

	public class TypingRequest { public long conversationId { get; set; } public bool isTyping { get; set; } }

	private static string TypingKey(long conversationId, long userId) => "chat:typing:" + conversationId + ":" + userId;

	/// <summary>
	/// Updates the status for whether a user is typing currently
	/// </summary>
	[HttpPost("update-user-typing-status")]
	public async Task<IActionResult> Typing([FromBody] TypingRequest r)
	{
		var (me, fail) = await WriterAsync();
		if (fail != null) return fail;
		if (await MembershipAsync(me!.Value, r.conversationId) == null) return Fail(403, 1, "The user is not a participant in the conversation.");
		if (r.isTyping)
			await _cache.SetStringAsync(TypingKey(r.conversationId, me.Value), "1", new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(8) });
		else
			await _cache.RemoveAsync(TypingKey(r.conversationId, me.Value));
		await NotifyMembersAsync(r.conversationId, me.Value, "ParticipantTyping", null, new { UserId = me.Value, IsTyping = r.isTyping });
		return Ok(new { statusMessage = "Success" });
	}

	/// <summary>
	/// Who is typing, stands in for the 2021 realtime typing event (not in the public api)
	/// </summary>
	[HttpGet("typing-status")]
	public async Task<IActionResult> TypingStatus()
	{
		var s = await SessionAsync();
		if (s == null) return Denied();
		var want = ConversationIdsFromQuery();
		var members = await Active.Where(p => want.Contains(p.ConversationId)).ToListAsync();
		var mine = members.Where(p => p.UserId == s.UserId).Select(p => p.ConversationId).ToHashSet();
		var list = new List<object>();
		foreach (var g in members.Where(p => mine.Contains(p.ConversationId)).GroupBy(p => p.ConversationId))
		{
			var typing = new List<long>();
			foreach (var p in g.Where(p => p.UserId != s.UserId))
				if (await _cache.GetStringAsync(TypingKey(g.Key, p.UserId)) != null) typing.Add(p.UserId);
			list.Add(new { conversationId = g.Key, userIds = typing });
		}
		return Ok(list);
	}

}
