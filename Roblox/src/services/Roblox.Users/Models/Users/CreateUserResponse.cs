using Roblox.Users.Database.Models;

namespace Roblox.Users.Models.Users;

public class CreateUserResponse
{
    public CreateUserStatus Status { get; set; }
    public User? User { get; set; }
}
