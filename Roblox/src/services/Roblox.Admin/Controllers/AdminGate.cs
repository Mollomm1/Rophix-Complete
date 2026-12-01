using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Roblox.Admin.Services;
using Roblox.Authentication.Client;
using Roblox.Users.Client;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Roblox.Admin.Controllers;

/// <summary>
/// Permission an action needs (any of the listed keys). Actions without one only need to be an admin.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public class PermAttribute : Attribute
{
	public string[] Keys { get; }
	public PermAttribute(params string[] keys) => Keys = keys;
}

/// <summary>
/// Audit a GET too (reads of sensitive data: logs, database rows, raw content).
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public class AuditReadAttribute : Attribute { }

// reachable with only the website session (the 2FA screens themselves)
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public class StepUpExemptAttribute : Attribute { }

/// <summary>
/// Admin api base: session, admin + permission check, origin check on writes, audit log of every write and every denial.
/// </summary>
[ApiController]
[Route("/api")]
[TypeFilter(typeof(AdminGate))]
public abstract class AdminBase : ControllerBase
{
	protected long AdminId => (long)HttpContext.Items["adminId"]!;
	protected string AdminName => (string)HttpContext.Items["adminName"]!;
	protected string[] AdminPerms => (string[])HttpContext.Items["adminPerms"]!;
	protected bool Can(string perm) => Permissions.Has(AdminPerms, perm);

	// extra detail for this request's audit row (before/after values etc.)
	protected void Audit(object detail) => HttpContext.Items["auditDetail"] = detail;
	protected void AuditTarget(string type, object id) { HttpContext.Items["auditTargetType"] = type; HttpContext.Items["auditTargetId"] = id.ToString(); }

	protected static IActionResult Bad(string msg, int code = 0) => new BadRequestObjectResult(new { errors = new[] { new { code, message = msg } } });
	protected static IActionResult Missing(string msg) => new NotFoundObjectResult(new { errors = new[] { new { code = 0, message = msg } } });
	protected static IActionResult Forbidden(string msg) => new ObjectResult(new { errors = new[] { new { code = 0, message = msg } } }) { StatusCode = 403 };

	protected IActionResult Pass(Internal.Result r) =>
		r.Status == 0 ? StatusCode(502, new { errors = new[] { new { code = 0, message = "Service unavailable." } } })
		: r.Body == null ? StatusCode(r.Status) : StatusCode(r.Status, r.Body);
}

public class AdminGate : IAsyncActionFilter
{
	private static readonly HashSet<string> Secret = new(StringComparer.OrdinalIgnoreCase) { "password", "robloSecurity", "value_secret", "cookie" };

	private readonly AuthClient _auth;
	private readonly UsersClient _users;
	private readonly AdminStore _store;
	private readonly IConfiguration _config;

	private readonly AdminMfa _mfa;

	public AdminGate(AuthClient auth, UsersClient users, AdminStore store, IConfiguration config, AdminMfa mfa)
	{
		_auth = auth;
		_users = users;
		_store = store;
		_config = config;
		_mfa = mfa;
	}

	private static ObjectResult Err(int status, string msg) => new(new { errors = new[] { new { code = 0, message = msg } } }) { StatusCode = status };

	private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, string> Names = new();

	// the gateway puts the real visitor in X-Forwarded-For; the panel only listens on loopback behind it
	public static string ClientIp(HttpContext http) =>
		http.Request.Headers["X-Forwarded-For"].ToString() is { Length: > 0 } f ? f.Split(',')[^1].Trim() : http.Connection.RemoteIpAddress?.ToString() ?? "";

	// Admin:AllowedNetworks = ["100.64.0.0/10", "127.0.0.1/32"], empty = anywhere
	private bool NetworkAllowed(string ip)
	{
		var nets = _config.GetSection("Admin:AllowedNetworks").Get<string[]>() ?? Array.Empty<string>();
		if (nets.Length == 0) return true;
		if (!System.Net.IPAddress.TryParse(ip, out var addr)) return false;
		if (addr.IsIPv4MappedToIPv6) addr = addr.MapToIPv4();
		foreach (var n in nets)
			if (System.Net.IPNetwork.TryParse(n.Trim(), out var net) && net.Contains(addr)) return true;
		return false;
	}

	public async Task OnActionExecutionAsync(ActionExecutingContext ctx, ActionExecutionDelegate next)
	{
		var http = ctx.HttpContext;
		if (!NetworkAllowed(ClientIp(http))) { ctx.Result = Err(403, "The panel is not available from this network."); return; }
		var siteCookie = http.Request.Cookies[".ROBLOSECURITY"];
		var session = await _auth.ValidateSessionAsync(siteCookie);
		if (session == null) { ctx.Result = Err(401, "Not logged in."); return; }
		var found = await _store.FindAsync(session.UserId);
		if (found == null) { ctx.Result = Err(403, "Not an admin."); return; }
		var (admin, role) = found.Value;
		var perms = role.PermList;

		// step-up: a panel session from a fresh 2FA code, bound to this website session
		var exempt = ctx.ActionDescriptor is ControllerActionDescriptor d0 &&
			(d0.MethodInfo.IsDefined(typeof(StepUpExemptAttribute), true) || d0.ControllerTypeInfo.IsDefined(typeof(StepUpExemptAttribute), true));
		http.Items["siteCookie"] = siteCookie;
		if (!exempt && _config.GetValue("Admin:RequireMfa", true)
			&& !await _mfa.ValidSessionAsync(http.Request.Cookies[AdminMfa.Cookie], admin.UserId, siteCookie!))
		{
			var state = await _mfa.StateAsync(admin.UserId);
			ctx.Result = new ObjectResult(new
			{
				errors = new[] { new { code = 0, message = "Two-step verification is required." } },
				mfa = state.Enrolled ? "verify" : "enroll"
			}) { StatusCode = 401 };
			return;
		}

		if (!Names.TryGetValue(admin.UserId, out var name))
		{
			try { name = (await _users.GetByIdAsync(admin.UserId))?.Name ?? ""; } catch { name = ""; }
			if (name != "") Names[admin.UserId] = name;
		}
		http.Items["adminId"] = admin.UserId;
		http.Items["adminName"] = name;
		http.Items["adminPerms"] = perms;
		_ = _store.TouchAsync(admin.UserId);

		var method = http.Request.Method;
		var write = !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method);
		// the cookie is shared across *.rophix.lol, writes must come from the panel itself
		if (write)
		{
			var origin = http.Request.Headers.Origin.ToString();
			var allowed = _config["Admin:Origin"] ?? "https://admin.rophix.lol";
			if (!string.Equals(origin, allowed, StringComparison.OrdinalIgnoreCase)) { ctx.Result = Err(403, "Bad origin."); return; }
		}

		var action = ctx.ActionDescriptor as ControllerActionDescriptor;
		var need = action?.MethodInfo.GetCustomAttributes(typeof(PermAttribute), true).Cast<PermAttribute>().FirstOrDefault()
			?? action?.ControllerTypeInfo.GetCustomAttributes(typeof(PermAttribute), true).Cast<PermAttribute>().FirstOrDefault();
		// "users.robux": controller + action, what the audit log filters on
		var actionName = action == null ? "unknown" : action.ControllerName.ToLowerInvariant() + "." + Char.ToLowerInvariant(action.ActionName[0]) + action.ActionName[1..];
		var auditRead = action?.MethodInfo.GetCustomAttributes(typeof(AuditReadAttribute), true).Any() == true;

		if (need != null && !need.Keys.Any(k => Permissions.Has(perms, k)))
		{
			ctx.Result = Err(403, "You don't have permission to do that.");
			await WriteAsync(ctx, admin.UserId, name, actionName, 403, "denied: needs " + string.Join(" or ", need.Keys));
			return;
		}

		// staff accounts: only someone holding strictly more can touch them (password, rename, robux, punish...), owners only themselves
		if (write && action?.ControllerName == "Users" && ctx.RouteData.Values.TryGetValue("userId", out var tv)
			&& long.TryParse(tv?.ToString(), out var targetId) && targetId != admin.UserId
			&& await _store.FindAsync(targetId) is { } target && !Outranks(perms, target.role.PermList))
		{
			ctx.Result = Err(403, "You can't change a staff member with the same or higher access than you.");
			await WriteAsync(ctx, admin.UserId, name, actionName, 403, "denied: target is staff (" + target.role.Name + ")");
			return;
		}

		var done = await next();
		if (!write && !auditRead) return;
		var status = done.Exception != null && !done.ExceptionHandled ? 500
			: done.Result switch
			{
				ObjectResult o => o.StatusCode ?? 200,
				StatusCodeResult s => s.StatusCode,
				_ => 200
			};
		await WriteAsync(ctx, admin.UserId, name, actionName, status, null);
	}

	// mine is a strict superset of theirs ("*" beats everything but another "*")
	public static bool Outranks(string[] mine, string[] theirs)
	{
		if (theirs.Contains("*")) return false;
		if (mine.Contains("*")) return true;
		var m = mine.ToHashSet(StringComparer.Ordinal);
		var t = theirs.ToHashSet(StringComparer.Ordinal);
		return m.IsSupersetOf(t) && m.Count > t.Count;
	}

	private async Task WriteAsync(ActionExecutingContext ctx, long adminId, string adminName, string action, int status, string? note)
	{
		var http = ctx.HttpContext;
		var details = new JsonObject();
		foreach (var (k, v) in ctx.ActionArguments)
		{
			if (v == null) continue;
			details[k] = Redact(Node(v));
		}
		if (http.Items.TryGetValue("auditDetail", out var extra) && extra != null) details["result"] = Redact(Node(extra));
		if (note != null) details["note"] = note;
		var (tt, tid) = Target(ctx);
		if (http.Items.TryGetValue("auditTargetType", out var t1) && t1 is string s1) tt = s1;
		if (http.Items.TryGetValue("auditTargetId", out var t2) && t2 is string s2) tid = s2;
		var text = details.Count == 0 ? null : details.ToJsonString();
		if (text != null && text.Length > 16000) text = text[..16000];
		await _store.AuditAsync(new AdminStore.AuditEntry(adminId, adminName, action, http.Request.Method,
			http.Request.Path + http.Request.QueryString, tt, tid, text, status,
			ClientIp(http),
			http.Request.Headers.UserAgent.ToString()));
	}

	// first route value that names a thing: /users/{userId}/robux -> ("user", "12")
	private static (string?, string?) Target(ActionExecutingContext ctx)
	{
		foreach (var (k, v) in ctx.RouteData.Values)
		{
			if (k is "action" or "controller" || v == null) continue;
			var type = k switch
			{
				"userId" => "user", "assetId" => "asset", "universeId" => "universe", "placeId" => "place", "groupId" => "group",
				"jobId" => "server", "bundleId" => "bundle", "roleId" => "role", "file" => "file", "db" => "database", "name" => "name",
				"product" => "product", "id" => "id", _ => k
			};
			return (type, v.ToString());
		}
		return (null, null);
	}

	private static readonly JsonSerializerOptions Opts = new(JsonSerializerDefaults.Web);

	private static JsonNode? Node(object v)
	{
		if (v is IFormFile f) return new JsonObject { ["fileName"] = f.FileName, ["size"] = f.Length };
		if (v is JsonElement e) return JsonNode.Parse(e.GetRawText());
		try { return JsonSerializer.SerializeToNode(v, v.GetType(), Opts); }
		catch { return v.ToString(); }
	}

	private static JsonNode? Redact(JsonNode? n)
	{
		if (n is JsonObject o)
		{
			// settings writes: {key: "Importer:RobloSecurity", value: "..."}
			if (o["key"] is JsonValue kv && kv.TryGetValue<string>(out var key) && AdminSettings.IsSecret(key) && o["value"] != null) o["value"] = "[redacted]";
			foreach (var k in o.Select(p => p.Key).ToList())
				o[k] = Secret.Contains(k) && o[k] != null ? "[redacted]" : Redact(o[k]?.DeepClone());
		}
		else if (n is JsonArray a)
			for (var i = 0; i < a.Count; i++) a[i] = Redact(a[i]?.DeepClone());
		return n;
	}
}
