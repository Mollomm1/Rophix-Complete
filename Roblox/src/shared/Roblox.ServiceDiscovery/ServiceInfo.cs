namespace Roblox.ServiceDiscovery;

public class ServiceInfo
{
    public string Uid { get; internal set; } = "";
    public string Host { get; internal set; } = "";
    public ushort Port { get; internal set; }
}