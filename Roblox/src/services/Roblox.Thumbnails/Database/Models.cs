namespace Roblox.Thumbnails.Database.Models;

public class RenderCache
{
	public long Id { get; set; }
	public string Kind { get; set; } = "";
	public long TargetId { get; set; }
	public string Size { get; set; } = "";
	public byte[] Png { get; set; } = System.Array.Empty<byte>();
	public DateTime Created { get; set; }
}

public class PendingRender
{
	public long Id { get; set; }
	public string Key { get; set; } = "";
	public DateTime Started { get; set; }
}

// 3d thumbnail pieces (obj, mtl, textures, manifest) by content hash, like 2021's t*.rbxcdn.com/{hash}
public class ThumbFile
{
	public string Hash { get; set; } = "";
	public string ContentType { get; set; } = "";
	public byte[] Bytes { get; set; } = System.Array.Empty<byte>();
	public DateTime Created { get; set; }
}

// finished user renders keyed by what the avatar looks like (roblox's avatar hash), so a look that was
// rendered before (switching back, or two users dressed the same) skips rcc
public class AppearanceRender
{
	public long Id { get; set; }
	public string Hash { get; set; } = "";
	public string Kind { get; set; } = "";
	public string Size { get; set; } = "";
	public byte[] Png { get; set; } = System.Array.Empty<byte>();
	public DateTime Created { get; set; }
}
