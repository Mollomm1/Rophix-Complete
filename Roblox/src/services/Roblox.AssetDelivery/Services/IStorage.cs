namespace Roblox.AssetDelivery.Services;

public interface IStorage
{
	Task PutAsync(string key, byte[] content, string contentType = "application/octet-stream");
	Task<byte[]?> GetAsync(string key);
	Task<bool> ExistsAsync(string key);
	Task DeleteAsync(string key);
}
