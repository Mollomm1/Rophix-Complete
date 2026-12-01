using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Security.Cryptography;
using System.Text;

namespace Roblox.Thumbnails.Services;

public class ThumbGen
{

	private static readonly string[] Palette = new[]
	{
		"#0D69AB", "#00A74C", "#CC0000", "#6B327C", "#DA8541",
		"#27462D", "#4668B0", "#A3A528", "#7C5C46", "#B4D2E3"
	};

	private static Color Bg(string key)
	{
		var h = MD5.HashData(Encoding.UTF8.GetBytes(key));
		return ColorTranslator.FromHtml(Palette[h[0] % Palette.Length]);
	}

	public static (int w, int h) ParseSize(string? size)
	{
		if (!string.IsNullOrEmpty(size))
		{
			var parts = size.ToLowerInvariant().Split('x');
			if (parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h))
				return (Math.Clamp(w, 48, 1024), Math.Clamp(h, 48, 1024));
		}
		return (150, 150); // default thumb
	}

	public static byte[] Downscale(byte[] src, int w, int h)
	{
		using var ms = new MemoryStream(src);
		using var img = Image.FromStream(ms);
		using var bmp = new Bitmap(w, h);
		using var g = Graphics.FromImage(bmp);
		g.CompositingMode = CompositingMode.SourceCopy;
		g.CompositingQuality = CompositingQuality.HighQuality;
		g.InterpolationMode = InterpolationMode.HighQualityBicubic;
		g.SmoothingMode = SmoothingMode.HighQuality;
		g.PixelOffsetMode = PixelOffsetMode.HighQuality;
		g.DrawImage(img, 0, 0, w, h); // high quality shrink
		using var out_ = new MemoryStream();
		bmp.Save(out_, ImageFormat.Png);
		return out_.ToArray();
	}

	// 2021 item thumbs left air around the item: render fills the frame, shrink it to `scale` and center
	public static byte[] Inset(byte[] src, double scale)
	{
		using var ms = new MemoryStream(src);
		using var img = Image.FromStream(ms);
		using var bmp = new Bitmap(img.Width, img.Height);
		using var g = Graphics.FromImage(bmp);
		g.Clear(Color.Transparent);
		g.CompositingQuality = CompositingQuality.HighQuality;
		g.InterpolationMode = InterpolationMode.HighQualityBicubic;
		g.SmoothingMode = SmoothingMode.HighQuality;
		g.PixelOffsetMode = PixelOffsetMode.HighQuality;
		int w = (int)Math.Round(img.Width * scale), h = (int)Math.Round(img.Height * scale);
		g.DrawImage(img, (img.Width - w) / 2, (img.Height - h) / 2, w, h);
		using var out_ = new MemoryStream();
		bmp.Save(out_, ImageFormat.Png);
		return out_.ToArray();
	}

	// 2021 t-shirt thumb: roblox's TeeShirtTemplate with the graphic on the chest
	public static byte[] TShirt(byte[]? graphic, int w, int h)
	{
		using var bmp = new Bitmap(w, h);
		using var g = Graphics.FromImage(bmp);
		g.Clear(Color.Transparent);
		g.SmoothingMode = SmoothingMode.AntiAlias;
		g.InterpolationMode = InterpolationMode.HighQualityBicubic;
		using (var tpl = Image.FromFile(Path.Combine(AppContext.BaseDirectory, "Data", "tshirt-template.png")))
			g.DrawImage(tpl, 0, 0, w, h);
		if (graphic != null)
		{
			try
			{
				using var ms = new MemoryStream(graphic);
				using var art = Image.FromStream(ms);
				var box = Math.Min(w, h) * .38f;
				var k = Math.Min(box / art.Width, box / art.Height); // keep aspect
				float dw = art.Width * k, dh = art.Height * k;
				g.DrawImage(art, (w - dw) / 2f, h * .30f + (box - dh) / 2f, dw, dh);
			}
			catch { } // bad image, plain shirt
		}
		using var out_ = new MemoryStream();
		bmp.Save(out_, ImageFormat.Png);
		return out_.ToArray();
	}

	// image assets (group emblems, decal textures): the picture fit into the box, aspect kept, transparent around it
	public static byte[]? Fit(byte[] src, int w, int h)
	{
		try
		{
			using var ms = new MemoryStream(src);
			using var art = Image.FromStream(ms);
			using var bmp = new Bitmap(w, h);
			using var g = Graphics.FromImage(bmp);
			g.Clear(Color.Transparent);
			g.InterpolationMode = InterpolationMode.HighQualityBicubic;
			g.SmoothingMode = SmoothingMode.AntiAlias;
			var k = Math.Min((float)w / art.Width, (float)h / art.Height);
			float dw = art.Width * k, dh = art.Height * k;
			g.DrawImage(art, (w - dw) / 2f, (h - dh) / 2f, dw, dh);
			using var out_ = new MemoryStream();
			bmp.Save(out_, ImageFormat.Png);
			return out_.ToArray();
		}
		catch { return null; } // not an image gdi can read
	}

	public static byte[] Circular(byte[] src)
	{
		using var ms = new MemoryStream(src);
		using var img = Image.FromStream(ms);
		using var bmp = new Bitmap(img.Width, img.Height);
		using var g = Graphics.FromImage(bmp);
		g.SmoothingMode = SmoothingMode.AntiAlias;
		using var path = new GraphicsPath();
		path.AddEllipse(0, 0, img.Width, img.Height);
		g.SetClip(path);
		g.DrawImage(img, 0, 0);
		using var out_ = new MemoryStream();
		bmp.Save(out_, ImageFormat.Png);
		return out_.ToArray();
	}

	public byte[] Png(string label, string key, int w, int h, bool circular)
	{
		using var bmp = new Bitmap(w, h);
		using var g = Graphics.FromImage(bmp);
		g.SmoothingMode = SmoothingMode.AntiAlias;
		g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
		g.Clear(Bg(key));

		var text = string.IsNullOrEmpty(label) ? "?" : label.Substring(0, Math.Min(2, label.Length)).ToUpperInvariant();
		using var font = new Font("Arial", Math.Min(w, h) * 0.38f, FontStyle.Bold, GraphicsUnit.Pixel);
		var sz = g.MeasureString(text, font);
		using var brush = new SolidBrush(Color.FromArgb(240, 255, 255, 255));
		g.DrawString(text, font, brush, (w - sz.Width) / 2, (h - sz.Height) / 2);

		Bitmap out_ = bmp;
		if (circular)
		{
			out_ = new Bitmap(w, h);
			using var g2 = Graphics.FromImage(out_);
			g2.SmoothingMode = SmoothingMode.AntiAlias;
			using var path = new GraphicsPath();
			path.AddEllipse(0, 0, w, h);
			g2.SetClip(path);
			g2.DrawImage(bmp, 0, 0);
		}
		try
		{
			using var ms = new MemoryStream();
			out_.Save(ms, ImageFormat.Png);
			return ms.ToArray();
		}
		finally
		{
			if (!ReferenceEquals(out_, bmp)) out_.Dispose();
		}
	}
}
