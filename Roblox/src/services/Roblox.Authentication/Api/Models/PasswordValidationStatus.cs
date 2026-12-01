namespace Roblox.Authentication.Api.Models;

public enum PasswordValidationStatus
{
    ValidPassword = 0, 
    WeakPasswordError = 1, 
    ShortPasswordError = 2, 
    PasswordSameAsUsernameError = 3, 
    ForbiddenPasswordError = 4, 
    DumbStringsError = 5, 
}