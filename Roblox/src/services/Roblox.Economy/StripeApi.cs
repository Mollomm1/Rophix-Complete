using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Roblox.Economy;

// the few stripe calls the card checkout needs, over plain https: form posts in, json out.
// keys come from the environment (Stripe__SecretKey, Stripe__WebhookSecret). live keys are refused unless Stripe:AllowLive is true
// and Stripe:TermsUrl is set (the checkout can't collect the eu withdrawal waiver without terms to point at)
public class StripeApi
{
	private readonly IHttpClientFactory _http;
	private readonly string _secret;
	private readonly string _webhookSecret;
	private readonly bool _allowLive;
	public string TermsUrl { get; }

	public StripeApi(IHttpClientFactory http, IConfiguration config)
	{
		_http = http;
		_secret = config["Stripe:SecretKey"] ?? "";
		_webhookSecret = config["Stripe:WebhookSecret"] ?? "";
		_allowLive = config.GetValue("Stripe:AllowLive", false);
		TermsUrl = (config["Stripe:TermsUrl"] ?? "").Trim();
	}

	public bool Configured =>
		(_secret.StartsWith("sk_test_") || _secret.StartsWith("rk_test_") || (_allowLive && TermsUrl.Length > 0 && (_secret.StartsWith("sk_live_") || _secret.StartsWith("rk_live_"))))
		&& _webhookSecret.StartsWith("whsec_");

	public bool LiveAllowed => _allowLive;

	public Task<(int status, JsonDocument? doc)> GetAsync(string path) => SendAsync(HttpMethod.Get, path, null);

	public Task<(int status, JsonDocument? doc)> PostAsync(string path, Dictionary<string, string> form) => SendAsync(HttpMethod.Post, path, form);

	public Task<(int status, JsonDocument? doc)> DeleteAsync(string path) => SendAsync(HttpMethod.Delete, path, null);

	// first item of a list call ({"data": [...]}), or default
	public static JsonElement First(JsonDocument? doc) =>
		doc != null && doc.RootElement.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Array && d.GetArrayLength() > 0 ? d[0] : default;

	private async Task<(int status, JsonDocument? doc)> SendAsync(HttpMethod method, string path, Dictionary<string, string>? form)
	{
		if (!Configured) return (0, null);
		using var client = _http.CreateClient();
		client.Timeout = TimeSpan.FromSeconds(20);
		using var req = new HttpRequestMessage(method, "https://api.stripe.com" + path);
		req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _secret);
		if (form != null) req.Content = new FormUrlEncodedContent(form);
		try
		{
			using var res = await client.SendAsync(req);
			var text = await res.Content.ReadAsStringAsync();
			JsonDocument? doc = null;
			try { if (text.Length > 0) doc = JsonDocument.Parse(text); } catch { }
			return ((int)res.StatusCode, doc);
		}
		catch { return (0, null); }
	}

	// Stripe-Signature: t=<unix>,v1=<hex hmac-sha256 of "t." + raw body>, more v1s while a secret is being rolled
	public bool SignatureOk(byte[] body, string? header, TimeSpan? tolerance = null)
	{
		if (string.IsNullOrEmpty(_webhookSecret) || string.IsNullOrEmpty(header)) return false;
		long t = 0;
		var sigs = new List<string>();
		foreach (var part in header.Split(','))
		{
			var kv = part.Split('=', 2);
			if (kv.Length != 2) continue;
			if (kv[0].Trim() == "t") long.TryParse(kv[1], out t);
			else if (kv[0].Trim() == "v1") sigs.Add(kv[1].Trim());
		}
		if (t == 0 || sigs.Count == 0) return false;
		if (Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - t) > (tolerance ?? TimeSpan.FromMinutes(5)).TotalSeconds) return false;
		var prefix = Encoding.UTF8.GetBytes(t + ".");
		var signed = new byte[prefix.Length + body.Length];
		prefix.CopyTo(signed, 0);
		body.CopyTo(signed, prefix.Length);
		var expected = Encoding.ASCII.GetBytes(Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(_webhookSecret), signed)).ToLowerInvariant());
		return sigs.Any(s => CryptographicOperations.FixedTimeEquals(expected, Encoding.ASCII.GetBytes(s.ToLowerInvariant())));
	}

	// json helpers: stripe fields are strings, numbers, or (expanded) objects with an id
	public static string? Str(JsonElement e, string name) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

	public static string? IdOf(JsonElement e, string name)
	{
		if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return null;
		return v.ValueKind == JsonValueKind.String ? v.GetString() : v.ValueKind == JsonValueKind.Object ? Str(v, "id") : null;
	}

	public static long? Num(JsonElement e, string name) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;

	public static JsonElement Obj(JsonElement e, string name) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : default;
}
