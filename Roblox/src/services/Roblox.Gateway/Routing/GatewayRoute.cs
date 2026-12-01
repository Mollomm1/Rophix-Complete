namespace Roblox.Gateway.Routing;

public class GatewayRoute
{
    public string[] Hosts { get; set; } = Array.Empty<string>();
    public string Service { get; set; } = "";
    public string? Path { get; set; }
    public string? Rewrite { get; set; }
}