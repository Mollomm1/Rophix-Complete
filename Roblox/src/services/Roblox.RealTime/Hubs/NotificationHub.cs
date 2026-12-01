using Microsoft.AspNetCore.SignalR;
using Roblox.Authentication.Client;

namespace Roblox.RealTime.Hubs;

// 2021 realtime.roblox.com usernotificationhub: server only pushes "notification"(namespace, detail json)
public class NotificationHub : Hub
{

	private readonly AuthClient _auth;
	private readonly ILogger<NotificationHub> _log;

	public NotificationHub(AuthClient auth, ILogger<NotificationHub> log)
	{
		_auth = auth;
		_log = log;
	}

	public static string UserGroup(long userId) => "user:" + userId;

	public override async Task OnConnectedAsync()
	{
		var http = Context.GetHttpContext();
		var session = await _auth.ValidateSessionAsync(http?.Request.Cookies[".ROBLOSECURITY"]); // moderated sessions get nothing
		if (session == null)
		{
			Context.Abort();
			return;
		}
		Context.Items["userId"] = session.UserId;
		await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(session.UserId));
		await base.OnConnectedAsync();
	}

}
