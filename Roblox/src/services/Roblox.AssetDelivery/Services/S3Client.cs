using System.Security.Cryptography;
using System.Text;

namespace Roblox.AssetDelivery.Services;

public class S3Client : IStorage
{

	private readonly IHttpClientFactory _http;
	private readonly string _endpoint;
	private readonly string _bucket;
	private readonly string _region;
	private readonly string _accessKey;
	private readonly string _secretKey;

	public S3Client(IHttpClientFactory http, IConfiguration config)
	{
		_http = http;
		_endpoint = (config["Storage:Endpoint"] ?? "http://127.0.0.1:8333").TrimEnd('/');
		_bucket = config["Storage:Bucket"] ?? "assets";
		_region = config["Storage:Region"] ?? "us-east-1";
		_accessKey = config["Storage:AccessKey"] ?? "";
		_secretKey = config["Storage:SecretKey"] ?? "";
	}

	private static string Hash(byte[] data)
	{
		var bytes = SHA256.HashData(data);
		var sb = new StringBuilder(bytes.Length * 2);
		foreach (var b in bytes) sb.Append(b.ToString("x2"));
		return sb.ToString();
	}

	private static byte[] Hmac(byte[] key, string data)
	{
		using var hmac = new HMACSHA256(key);
		return hmac.ComputeHash(Encoding.UTF8.GetBytes(data));
	}

	private string? Sign(string method, string url, string payloadHash, string? contentType)
	{
		if (string.IsNullOrEmpty(_accessKey) || string.IsNullOrEmpty(_secretKey)) return null; // open mode

		var uri = new Uri(url);
		var now = DateTime.UtcNow;
		var amzDate = now.ToString("yyyyMMddTHHmmssZ");
		var dateStamp = now.ToString("yyyyMMdd");

		// only sign headers actually sent
		var headers = "";
		var signed = "";
		if (contentType != null)
		{
			headers += "content-type:" + contentType + "\n";
			signed += "content-type;";
		}
		headers += "host:" + uri.Authority + "\n" +
			"x-amz-content-sha256:" + payloadHash + "\n" +
			"x-amz-date:" + amzDate + "\n";
		signed += "host;x-amz-content-sha256;x-amz-date";
		var path = Uri.EscapeUriString(uri.AbsolutePath);
		var canonical = method + "\n" + path + "\n" + uri.Query.TrimStart('?') + "\n" + headers + "\n" + signed + "\n" + payloadHash;

		var scope = dateStamp + "/" + _region + "/s3/aws4_request";
		var toSign = "AWS4-HMAC-SHA256\n" + amzDate + "\n" + scope + "\n" + Hash(Encoding.UTF8.GetBytes(canonical));

		var kDate = Hmac(Encoding.UTF8.GetBytes("AWS4" + _secretKey), dateStamp);
		var kRegion = Hmac(kDate, _region);
		var kService = Hmac(kRegion, "s3");
		var kSign = Hmac(kService, "aws4_request");
		var sig = BitConverter.ToString(Hmac(kSign, toSign)).Replace("-", "").ToLowerInvariant();

		return "AWS4-HMAC-SHA256 Credential=" + _accessKey + "/" + scope +
			", SignedHeaders=" + signed + ", Signature=" + sig + ",amzDate=" + amzDate;
	}

	private async Task<HttpResponseMessage> SendAsync(string method, string key, byte[]? body, string contentType)
	{
		var url = _endpoint + "/" + _bucket + "/" + key.TrimStart('/');
		var payloadHash = body == null
			? "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"
			: BitConverter.ToString(SHA256.HashData(body)).Replace("-", "").ToLowerInvariant();

		var client = _http.CreateClient();
		using var request = new HttpRequestMessage(new HttpMethod(method), url);
		request.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHash);

		var auth = Sign(method, url, payloadHash, body == null ? null : contentType);
		if (auth != null)
		{
			var parts = auth.Split(new[] { ",amzDate=" }, StringSplitOptions.None);
			request.Headers.TryAddWithoutValidation("Authorization", parts[0]);
			request.Headers.TryAddWithoutValidation("x-amz-date", parts[1]);
		}

		if (body != null)
		{
			request.Content = new ByteArrayContent(body);
			request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
		}

		return await client.SendAsync(request);
	}

	public async Task PutAsync(string key, byte[] content, string contentType = "application/octet-stream")
	{
		using var res = await SendAsync("PUT", key, content, contentType); // store object
		res.EnsureSuccessStatusCode();
	}

	public async Task<byte[]?> GetAsync(string key)
	{
		using var res = await SendAsync("GET", key, null, "application/octet-stream"); // read object
		if (res.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
		res.EnsureSuccessStatusCode();
		return await res.Content.ReadAsByteArrayAsync();
	}

	public async Task<bool> ExistsAsync(string key)
	{
		using var res = await SendAsync("HEAD", key, null, "application/octet-stream");
		return res.IsSuccessStatusCode;
	}

	public async Task DeleteAsync(string key)
	{
		using var res = await SendAsync("DELETE", key, null, "application/octet-stream");
		if (res.StatusCode != System.Net.HttpStatusCode.NotFound) res.EnsureSuccessStatusCode();
	}

}
