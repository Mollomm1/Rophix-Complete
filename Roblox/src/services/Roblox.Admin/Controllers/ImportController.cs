using Microsoft.AspNetCore.Mvc;
using Roblox.Admin.Services;
using Roblox.Users.Client;

namespace Roblox.Admin.Controllers;

/// <summary>
/// Roblox importer jobs (assets, bundles, users).
/// </summary>
public class ImportController : AdminBase
{
	private readonly ImportJobs _jobs;
	private readonly UsersClient _users;

	public ImportController(ImportJobs jobs, UsersClient users)
	{
		_jobs = jobs;
		_users = users;
	}

	public class GameBody
	{
		public string? query { get; set; }
		public long? ownerUserId { get; set; }
		public long? groupId { get; set; }
	}

	/// <summary>
	/// Starts a roblox game import (place link or id, or u + universe id). Owned by a user here (default: you) or a group.
	/// </summary>
	[HttpPost("import/game")]
	[Perm("games.import")]
	public async Task<IActionResult> ImportGame([FromBody] GameBody b)
	{
		var q = (b.query ?? "").Trim();
		if (q.Length == 0) return Bad("Enter a game link or id.");
		var owner = b.ownerUserId is > 0 ? b.ownerUserId.Value : AdminId;
		if (b.groupId is not > 0)
		{
			var u = await _users.GetByIdAsync(owner);
			if (u == null) return Bad("No user with that id.");
		}
		var job = _jobs.StartGame(q, b.groupId is > 0 ? b.groupId.Value : owner, b.groupId is > 0 ? "Group" : "User", AdminId);
		AuditTarget("import", job.Id);
		return Ok(Job(job, false));
	}

	public class ImportBody
	{
		public string? ids { get; set; }
		public bool list { get; set; } = true;
		public bool forSale { get; set; } = true;
		public int? price { get; set; }
		public bool featured { get; set; }
		public bool overwrite { get; set; }
		public bool recursive { get; set; } = true;
		public bool liveOnly { get; set; }
	}

	/// <summary>
	/// Starts an import of roblox asset ids (comma, space or newline separated, catalog urls work too).
	/// </summary>
	[HttpPost("import")]
	[Perm("assets.import")]
	public IActionResult Import([FromBody] ImportBody b)
	{
		if (b.list && !Can("catalog.edit")) return Forbidden("You don't have permission to do that.");
		// ids and links (catalog/<id>, bundles/<id>, ?id=, "bundle 75", b75 ...): RobloxLinks
		var parsed = RobloxLinks.Parse(b.ids);
		if (parsed.Unreadable.Count > 0) return Bad("Can't read this link: " + parsed.Unreadable[0]);
		var bundleIds = parsed.Bundles.Take(50).ToList();
		var ids = parsed.Assets.Take(200).ToList();
		if (ids.Count == 0 && bundleIds.Count == 0) return Bad("No asset or bundle ids found.");
		var job = _jobs.Start(ids, new RobloxImporter.Options
		{
			List = b.list, ForSale = b.forSale, Price = b.price, Featured = b.featured,
			Overwrite = b.overwrite, Recursive = b.recursive, LiveOnly = b.liveOnly, Prerender = true
		}, AdminId, bundleIds);
		AuditTarget("import", job.Id);
		return Ok(Job(job, false));
	}

	public class ModelBody
	{
		public string? ids { get; set; }
		public bool overwrite { get; set; }
		public bool liveOnly { get; set; }
	}

	/// <summary>
	/// Starts an import of roblox models (ids or library/create links) with the meshes, textures and the modules
	/// their scripts require by id, so require(id) loads them in game. Nothing is listed in the avatar shop.
	/// </summary>
	[HttpPost("import/model")]
	[Perm("assets.import")]
	public IActionResult ImportModel([FromBody] ModelBody b)
	{
		var parsed = RobloxLinks.Parse(b.ids);
		if (parsed.Unreadable.Count > 0) return Bad("Can't read this link: " + parsed.Unreadable[0]);
		if (parsed.Bundles.Count > 0) return Bad("Bundles go in the Assets and bundles box.");
		var ids = parsed.Assets.Take(200).ToList();
		if (ids.Count == 0) return Bad("No model ids found.");
		var job = _jobs.Start(ids, new RobloxImporter.Options
		{
			List = false, ForSale = false, Recursive = true, Overwrite = b.overwrite, LiveOnly = b.liveOnly, RootTypeHint = 10, Prerender = true
		}, AdminId);
		AuditTarget("import", job.Id);
		return Ok(Job(job, false));
	}

	internal static object Job(ImportJobs.Job j, bool withLog)
	{
		List<string>? log = null;
		if (withLog) lock (j.Log) log = j.Log.ToList();
		return new { id = j.Id, assetIds = j.AssetIds, bundleIds = j.BundleIds, userQuery = j.UserQuery, gameQuery = j.GameQuery, state = j.State, done = j.Done, failed = j.Failed, created = j.Created, finished = j.Finished, startedBy = j.StartedBy, log };
	}

	[HttpGet("import/jobs")]
	[Perm("assets.import", "users.import", "games.import")]
	public IActionResult Jobs() => Ok(new { data = _jobs.All.Where(j => !j.Redate).Select(j => Job(j, false)) }); // re-date runs from deploy/redate.py only

	[HttpGet("import/jobs/{id}")]
	[Perm("assets.import", "users.import", "games.import")]
	public IActionResult JobById(string id)
	{
		var j = _jobs.Get(id);
		return j == null || j.Redate ? NotFound() : Ok(Job(j, true));
	}

	[HttpPost("import/jobs/{id}/cancel")]
	[Perm("assets.import", "users.import", "games.import")]
	public IActionResult CancelJob(string id) => _jobs.Get(id) is { Redate: false } && _jobs.Cancel(id) ? Ok(new { }) : Bad("Job is not running.");
}
