namespace Roblox.Users.Models.Users;

public enum CreateUserStatus
{
    Success = 0,
    UserAlreadyExists = 1,
    InvalidUsername = 2,
    UsernameAlreadyExists = 3,
    InvalidDisplayName = 4,
    InvalidStatus = 5,
    InvalidUserId = 7,
    UnknownError = 6,
    DiscordLimitReached = 8
}
