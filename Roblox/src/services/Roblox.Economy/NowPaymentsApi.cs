using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Roblox.Economy;

// the few NOWPayments calls the crypto checkout needs. Priced in NowPayments:PriceCurrency (EUR, like the card); buyers pick any
// coin on NOWPayments' page unless NowPayments:PayCurrency pins one (e.g. usdttrc20). What you get paid out in (and whether it's
// auto-converted) is set in the NOWPayments dashboard, not here. NowPayments__ApiKey and NowPayments__IpnSecret come from
// the environment (projected from the secret store); NowPayments:Sandbox talks to api-sandbox.nowpayments.io instead.
public class NowPaymentsApi
{
	private readonly IHttpClientFactory _http;
	private readonly string _apiKey;
	private readonly string _ipnSecret;
	private readonly string _base;
	public string PriceCurrency { get; }
	public string PayCurrency { get; }
	public bool FeePaidByUser { get; }
	// a fixed rate locks the quote for 20 minutes but raises every coin's minimum, so it's off unless asked for
	public bool FixedRate { get; }
	// packages cheaper than this aren't offered for crypto (coins have minimums: NOWPayments says "amountTo is too small")
	public long MinPriceCents { get; }

	public NowPaymentsApi(IHttpClientFactory http, IConfiguration config)
	{
		_http = http;
		_apiKey = (config["NowPayments:ApiKey"] ?? "").Trim();
		_ipnSecret = (config["NowPayments:IpnSecret"] ?? "").Trim();
		_base = config.GetValue("NowPayments:Sandbox", false) ? "https://api-sandbox.nowpayments.io" : "https://api.nowpayments.io";
		PriceCurrency = (config["NowPayments:PriceCurrency"] ?? "EUR").Trim().ToUpperInvariant();
		PayCurrency = (config["NowPayments:PayCurrency"] ?? "").Trim().ToLowerInvariant();
		FeePaidByUser = config.GetValue("NowPayments:FeePaidByUser", false);
		FixedRate = config.GetValue("NowPayments:FixedRate", false);
		MinPriceCents = config.GetValue("NowPayments:MinPriceCents", 0L);
	}

	public bool Configured => _apiKey.Length > 0 && _ipnSecret.Length > 0 && PriceCurrency.Length == 3;

	public async Task<(int status, JsonDocument? doc)> CreateInvoiceAsync(object body)
	{
		if (!Configured) return (0, null);
		using var client = _http.CreateClient();
		client.Timeout = TimeSpan.FromSeconds(20);
		using var req = new HttpRequestMessage(HttpMethod.Post, _base + "/v1/invoice");
		req.Headers.Add("x-api-key", _apiKey);
		req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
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

	// ---- our order ids: everything the grant needs, tagged so nobody can make one up
	//   rphx.<userId>.<productId>.<starCode or ->.<nonce>.<tag>

	public string NewOrderId(long userId, string productId, string? starCode)
	{
		var body = "rphx." + userId + "." + productId + "." + (string.IsNullOrEmpty(starCode) ? "-" : starCode) + "." + Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
		return body + "." + Tag(body);
	}

	public record OrderRef(long UserId, string ProductId, string? StarCode, string Nonce);

	public OrderRef? ReadOrderId(string? orderId)
	{
		var parts = (orderId ?? "").Split('.');
		if (parts.Length != 6 || parts[0] != "rphx" || !long.TryParse(parts[1], out var userId) || parts[4].Length != 24) return null;
		var body = string.Join('.', parts, 0, 5);
		if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Tag(body)), Encoding.ASCII.GetBytes(parts[5]))) return null;
		return new OrderRef(userId, parts[2], parts[3] == "-" ? null : parts[3], parts[4]);
	}

	private string Tag(string body) =>
		Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes("rphx-order:" + _ipnSecret), Encoding.UTF8.GetBytes(body)))[..20].ToLowerInvariant();

	// ---- ipn: x-nowpayments-sig = hex hmac-sha512 of the body as JSON.stringify writes it with every object's keys sorted

	public bool SignatureOk(JsonElement body, string? header)
	{
		if (string.IsNullOrEmpty(_ipnSecret) || string.IsNullOrEmpty(header)) return false;
		var given = Encoding.ASCII.GetBytes(header.Trim().ToLowerInvariant());
		foreach (var normalizeNumbers in new[] { false, true })
		{
			var sb = new StringBuilder();
			Canonical(body, sb, normalizeNumbers);
			var expected = Encoding.ASCII.GetBytes(Convert.ToHexString(HMACSHA512.HashData(Encoding.UTF8.GetBytes(_ipnSecret), Encoding.UTF8.GetBytes(sb.ToString()))).ToLowerInvariant());
			if (CryptographicOperations.FixedTimeEquals(expected, given)) return true;
		}
		return false;
	}

	// numbers as sent, or (normalizeNumbers) as javascript would print them back, e.g. 12.50 -> 12.5
	private static void Canonical(JsonElement e, StringBuilder sb, bool normalizeNumbers)
	{
		switch (e.ValueKind)
		{
			case JsonValueKind.Object:
				sb.Append('{');
				var first = true;
				foreach (var p in e.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
				{
					if (!first) sb.Append(',');
					first = false;
					JsString(p.Name, sb);
					sb.Append(':');
					Canonical(p.Value, sb, normalizeNumbers);
				}
				sb.Append('}');
				break;
			case JsonValueKind.Array:
				sb.Append('[');
				var i = 0;
				foreach (var item in e.EnumerateArray())
				{
					if (i++ > 0) sb.Append(',');
					Canonical(item, sb, normalizeNumbers);
				}
				sb.Append(']');
				break;
			case JsonValueKind.String: JsString(e.GetString()!, sb); break;
			case JsonValueKind.Number:
				sb.Append(normalizeNumbers && e.TryGetDouble(out var d) ? d.ToString("R", CultureInfo.InvariantCulture).Replace("E+", "e+").Replace("E-", "e-") : e.GetRawText());
				break;
			case JsonValueKind.True: sb.Append("true"); break;
			case JsonValueKind.False: sb.Append("false"); break;
			default: sb.Append("null"); break;
		}
	}

	private static void JsString(string s, StringBuilder sb)
	{
		sb.Append('"');
		foreach (var c in s)
		{
			switch (c)
			{
				case '"': sb.Append("\\\""); break;
				case '\\': sb.Append("\\\\"); break;
				case '\b': sb.Append("\\b"); break;
				case '\f': sb.Append("\\f"); break;
				case '\n': sb.Append("\\n"); break;
				case '\r': sb.Append("\\r"); break;
				case '\t': sb.Append("\\t"); break;
				default:
					if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
					else sb.Append(c);
					break;
			}
		}
		sb.Append('"');
	}

	// "12.34" or 12.34 -> 1234
	public static long? Cents(JsonElement e, string name)
	{
		if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return null;
		var s = v.ValueKind == JsonValueKind.String ? v.GetString() : v.ValueKind == JsonValueKind.Number ? v.GetRawText() : null;
		return decimal.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? (long)Math.Round(d * 100m) : null;
	}

	public static string? Text(JsonElement e, string name)
	{
		if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return null;
		return v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.GetRawText(), _ => null };
	}
}
