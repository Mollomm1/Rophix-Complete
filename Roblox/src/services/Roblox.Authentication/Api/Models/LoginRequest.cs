namespace Roblox.Authentication.Api.Models;

public class LoginRequest
{
    public string? ctype { get; set; }
    public string? cvalue { get; set; }
    public string? password { get; set; }
    public long? userId { get; set; }
}
