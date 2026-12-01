using NetCord;
using NetCord.Gateway;
using NetCord.Rest;

namespace Roblox.Discord;

/// <summary>
/// The Discord bot. It sends account DMs (username recovery) and stays only in servers the app owner owns:
/// on joining any other server (or finding itself in one at startup) it leaves straight away.
/// Run one copy only: it holds one gateway connection.
/// </summary>
public sealed class DiscordBot : BackgroundService
{
	private readonly IConfiguration _config;
	private readonly ILogger<DiscordBot> _logger;
	private GatewayClient? _client;
	private volatile bool _ready;
	private Task<HashSet<ulong>>? _owners;

	public DiscordBot(IConfiguration config, ILogger<DiscordBot> logger)
	{
		_config = config;
		_logger = logger;
	}

	public bool Configured => !string.IsNullOrWhiteSpace(_config["Discord:BotToken"]);
	public bool Ready => _ready;

	private static HashSet<ulong> Ids(string? list) =>
		(list ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
			.Select(x => ulong.TryParse(x, out var id) ? id : 0)
			.Where(x => x != 0)
			.ToHashSet();

	protected override async Task ExecuteAsync(CancellationToken stoppingToken)
	{
		if (!Configured)
		{
			_logger.LogWarning("Discord:BotToken is not set: the bot stays offline (rophix.py set-discord).");
			return;
		}

		_client = new GatewayClient(new BotToken(_config["Discord:BotToken"]!), new GatewayClientConfiguration
		{
			Intents = GatewayIntents.Guilds // server joins only: no privileged intents, no message content
		});

		_client.Ready += args =>
		{
			_ready = true;
			_logger.LogInformation("Discord bot ready as {User} in {Count} servers.", args.User.Username, args.GuildIds.Count);
			return ValueTask.CompletedTask;
		};

		// fires for every server at startup and whenever the bot is added to a new one
		_client.GuildCreate += async args =>
		{
			if (args.Guild == null) return; // outage placeholder, it comes back as a full GuildCreate later
			await EnforceAsync(args.GuildId, args.Guild.OwnerId, args.Guild.Name);
		};

		await _client.StartAsync(cancellationToken: stoppingToken);

		try { await Task.Delay(Timeout.Infinite, stoppingToken); }
		catch (OperationCanceledException) { }
	}

	public override async Task StopAsync(CancellationToken cancellationToken)
	{
		_ready = false;
		if (_client != null)
		{
			try { await _client.CloseAsync(cancellationToken: cancellationToken); } catch { }
			_client.Dispose();
		}
		await base.StopAsync(cancellationToken);
	}

	/// <summary>Who may own servers the bot stays in: the app owner (or its team), plus Discord:OwnerUserIds.</summary>
	private Task<HashSet<ulong>> OwnersAsync() => _owners ??= LoadOwnersAsync();

	private async Task<HashSet<ulong>> LoadOwnersAsync()
	{
		var owners = Ids(_config["Discord:OwnerUserIds"]);
		try
		{
			var app = await _client!.Rest.GetCurrentApplicationAsync();
			if (app.Team != null) owners.Add(app.Team.OwnerId);
			else if (app.Owner != null) owners.Add(app.Owner.Id);
		}
		catch (Exception e)
		{
			_owners = null; // try again on the next server event
			_logger.LogError(e, "Could not read the Discord application's owner.");
		}
		return owners;
	}

	private async Task EnforceAsync(ulong guildId, ulong ownerId, string? name)
	{
		if (Ids(_config["Discord:AllowedGuildIds"]).Contains(guildId)) return;

		var owners = await OwnersAsync();
		if (owners.Count == 0)
		{
			_logger.LogWarning("Unknown app owner: not judging server {Guild} ({GuildId}) yet.", name, guildId);
			return;
		}
		if (owners.Contains(ownerId)) return;

		_logger.LogWarning("Leaving server {Guild} ({GuildId}): its owner {OwnerId} isn't the app owner.", name, guildId, ownerId);
		try
		{
			await _client!.Rest.LeaveGuildAsync(guildId);
		}
		catch (Exception e)
		{
			_logger.LogError(e, "Could not leave server {GuildId}.", guildId);
		}
	}

	public enum DmResult { Sent, CannotDm, Unavailable }

	/// <summary>
	/// DMs a Discord user. Only works when they share a server with the bot and allow DMs from its members.
	/// Mentions are disabled, so names in the text can't ping anyone.
	/// </summary>
	public async Task<DmResult> SendDmAsync(ulong userId, string content)
	{
		if (_client == null || !_ready) return DmResult.Unavailable;
		try
		{
			var dm = await _client.Rest.GetDMChannelAsync(userId);
			await _client.Rest.SendMessageAsync(dm.Id, new MessageProperties
			{
				Content = content,
				AllowedMentions = AllowedMentionsProperties.None
			});
			return DmResult.Sent;
		}
		catch (RestException e) when (e.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.NotFound)
		{
			_logger.LogInformation("Can't DM Discord user {UserId}: {Status} {Reason}", userId, (int)e.StatusCode, e.ReasonPhrase);
			return DmResult.CannotDm;
		}
		catch (Exception e)
		{
			_logger.LogError(e, "Sending a DM to {UserId} failed.", userId);
			return DmResult.Unavailable;
		}
	}
}
