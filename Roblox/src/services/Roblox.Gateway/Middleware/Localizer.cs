using Roblox.Gateway.Localization;

namespace Roblox.Gateway.Middleware;

/// <summary>
/// Non english visitors (RBXLocale cookie from the site's language picker): json responses get their
/// english messages / scoped content swapped for the visitor's language. Everything else streams through untouched.
/// </summary>
public class Localizer
{
	private readonly RequestDelegate _next;
	private readonly Translator _t;

	public Localizer(RequestDelegate next, Translator t)
	{
		_next = next;
		_t = t;
	}

	public async Task InvokeAsync(HttpContext context)
	{
		var locale = context.Request.Cookies["RBXLocale"];
		if (string.IsNullOrEmpty(locale) || locale == "en_us" || !_t.Has(locale) || context.WebSockets.IsWebSocketRequest)
		{
			await _next(context);
			return;
		}

		var real = context.Response.Body;
		var tap = new Tap(context, real);
		context.Response.Body = tap;
		try { await _next(context); }
		finally { context.Response.Body = real; }

		if (tap.Buffer == null) return;
		var body = tap.Buffer.ToArray();
		var outBody = _t.Translate(locale, context.Request.Path.Value ?? "/", body) ?? body;
		if (!context.Response.HasStarted) context.Response.ContentLength = outBody.Length;
		await real.WriteAsync(outBody, context.RequestAborted);
	}

	// decides on the first write: plain json gets buffered, anything else goes straight to the client
	private sealed class Tap : Stream
	{
		private readonly HttpContext _ctx;
		private readonly Stream _inner;
		private bool _decided;
		public MemoryStream? Buffer;

		public Tap(HttpContext ctx, Stream inner)
		{
			_ctx = ctx;
			_inner = inner;
		}

		private Stream Target()
		{
			if (!_decided)
			{
				_decided = true;
				var r = _ctx.Response;
				var json = (r.ContentType ?? "").Contains("json", StringComparison.OrdinalIgnoreCase);
				var encoded = !string.IsNullOrEmpty(r.Headers.ContentEncoding.ToString());
				var big = r.ContentLength > 4 * 1024 * 1024;
				if (json && !encoded && !big && !r.HasStarted)
				{
					Buffer = new MemoryStream();
					r.Headers.ContentLength = null; // set again once the body is final
				}
			}
			return (Stream?)Buffer ?? _inner;
		}

		public override void Write(byte[] buffer, int offset, int count) => Target().Write(buffer, offset, count);
		public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct) => Target().WriteAsync(buffer, offset, count, ct);
		public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) => Target().WriteAsync(buffer, ct);
		public override void Flush() { if (Buffer == null && _decided) _inner.Flush(); }
		public override Task FlushAsync(CancellationToken ct) => Buffer == null && _decided ? _inner.FlushAsync(ct) : Task.CompletedTask;

		public override bool CanRead => false;
		public override bool CanSeek => false;
		public override bool CanWrite => true;
		public override long Length => throw new NotSupportedException();
		public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
		public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
		public override void SetLength(long value) => throw new NotSupportedException();
	}
}
