namespace Roblox.Authentication.Database.Models
{
    public class UserCredentials
    {
        public long Id { get; set; }
        public long UserId { get; set; }
        public string PasswordHash { get; set; } = null!;
        public bool IsBanned { get; set; }
        public string? BanReason { get; set; }

    }
}
