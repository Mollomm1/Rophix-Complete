namespace Roblox.Games;

/// <summary>
/// Roblox's 2021 place templates (Studio's New tab, develop /v1/gametemplates, the create page), under roblox's own
/// universe/place/image ids. The place files are roblox's newest version by the end of 2020 (what studio 0.461, jan 2021,
/// offered; later versions point at assets past our local id range and load broken), imported at startup by
/// TemplateWarmup. Images come in through the importer on first use. A new game is a copy of its template's place and gets the template's icon and
/// thumbnails, like 2021, the starter place's where it has none (GameFactory). In studio's list a template without known
/// 2021 art shows the render of its place.
/// List and order: roblox's /v1/gametemplates as archived in april 2022, minus the ones made after jan 2021 (studio 0.461).
/// </summary>
public static class GameTemplates
{
	public record Template(long UniverseId, long PlaceId, string Name, string Type, long IconImageId, long[] ThumbnailImageIds, string Created, string Updated);

	// roblox's "Templates" account owned them all
	public const long CreatorId = 998796;
	public const string CreatorName = "Templates";

	// what every 2016-2021 account's own place was: the house on a terrain island with the chests
	public const long StarterPlaceId = 379736082;

	// template places as of studio 0.461 (jan 2021)
	public static readonly DateTimeOffset PlaceCutoff = new(2020, 12, 31, 23, 59, 59, TimeSpan.Zero);

	// icon 0 / no thumbnails: roblox's 2021 art for it is unknown or newer than jan 2021 (baseplate's is from april 2021),
	// the game then shows the render of its own place
	public static readonly Template[] All =
	{
		new(28220420, 95206881, "Baseplate", "Generic", 0, Array.Empty<long>(), "2013-11-01T08:47:14.070Z", "2019-07-08T00:00:00.000Z"),
		new(28223770, 95206192, "Flat Terrain", "Generic", 0, new long[] { 255210357, 95273860 }, "2013-11-01T08:47:18.013Z", "2019-07-08T00:00:00.000Z"),
		new(202770430, 520390648, "Village", "Theme", 998218579, new long[] { 520405055 }, "2016-10-10T00:00:00.000Z", "2019-11-19T00:00:00.000Z"),
		new(93411794, 203810088, "Castle", "Theme", 998217499, new long[] { 521848045 }, "2015-01-14T00:00:00.000Z", "2019-04-04T00:00:00.000Z"),
		new(138962641, 366130569, "Suburban", "Theme", 998218858, new long[] { 366132443 }, "2016-02-19T00:00:00.000Z", "2019-06-20T00:00:00.000Z"),
		new(95830130, 215383192, "Racing", "Gameplay", 998221250, new long[] { 397832477 }, "2015-02-12T00:00:00.000Z", "2019-04-04T00:00:00.000Z"),
		new(107387509, 264719325, "Pirate Island", "Theme", 998220015, new long[] { 264720490 }, "2015-07-01T00:00:00.000Z", "2019-04-05T00:00:00.000Z"),
		new(138958533, 366120910, "Western", "Theme", 998217888, new long[] { 366123702 }, "2016-02-19T00:00:00.000Z", "2019-04-05T00:00:00.000Z"),
		new(93404984, 203783329, "City", "Theme", 998220970, new long[] { 203783649 }, "2015-01-14T00:00:00.000Z", "2019-04-04T00:00:00.000Z"),
		new(93412282, 203812057, "Obby", "Gameplay", 998219121, new long[] { 203812388 }, "2015-01-14T00:00:00.000Z", "2019-04-05T00:00:00.000Z"),
		new(142606178, 379736082, "Starting Place", "Theme", 998218232, new long[] { 405178339 }, "2016-03-09T00:00:00.000Z", "2019-04-05T00:00:00.000Z"),
		new(115791780, 301530843, "Line Runner", "Gameplay", 998215536, new long[] { 301531447 }, "2015-09-28T00:00:00.000Z", "2019-04-04T00:00:00.000Z"),
		new(37613887, 92721754, "Capture The Flag", "Gameplay", 998219595, new long[] { 285740255 }, "2013-11-01T00:00:00.000Z", "2019-04-04T00:00:00.000Z"),
		new(115791512, 301529772, "Team/FFA Arena", "Gameplay", 998220492, new long[] { 301531279 }, "2015-09-28T00:00:00.000Z", "2019-11-19T00:00:00.000Z"),
		new(93431584, 203885589, "Combat", "Gameplay", 998216795, new long[] { 629800284 }, "2015-01-14T00:00:00.000Z", "2019-11-19T00:00:00.000Z"),
	};

	public static Template Starter => ByPlace(StarterPlaceId)!;

	public static Template? ByPlace(long placeId) => All.FirstOrDefault(t => t.PlaceId == placeId);
	public static Template? ByUniverse(long universeId) => All.FirstOrDefault(t => t.UniverseId == universeId);

	/// <summary>
	/// develop /v1/gametemplates row (Studio's TemplatePageModel reads gameTemplateType, hasTutorials and universe).
	/// </summary>
	public static object Row(Template t) => new
	{
		gameTemplateType = t.Type, hasTutorials = false,
		universe = new
		{
			id = t.UniverseId, name = t.Name, description = (string?)null, isArchived = false, rootPlaceId = t.PlaceId,
			isActive = true, privacyType = "Public", creatorType = "User", creatorTargetId = CreatorId, creatorName = CreatorName,
			created = t.Created, updated = t.Updated
		}
	};
}
