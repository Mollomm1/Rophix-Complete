namespace Roblox.Users.Database.Models.Audit;

public class StatusChange
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public string Status { get; set; }
    public DateTime ChangedAt { get; set; }
    public string Cause { get; set; } // for audit, format `{{cause},{mod},{orig},{at}}`
}
