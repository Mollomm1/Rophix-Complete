using Microsoft.AspNetCore.Http.HttpResults;
using Roblox.Authentication.Api.Models;

namespace Roblox.Authentication.Validators;

public static class PasswordValidator
{

    private static readonly string[] PasswordBlacklist =
    {
        "roblox123",
        "password",
        "password1",
        "password12",
        "password123",
        "trustno1",
        "iloveyou",
        "princess",
        "abcd1234",
        "qwertyui",
        "qwerty",
        "football",
        "baseball",
        "michael",
        "jennifer",
        "michelle",
        "babygirl",
        "superman",
        "12345678",
        "123456789",
        "1234567890",
        "123123123",
        "69696969",
        "11111111",
        "22222222",
        "33333333",
        "44444444",
        "55555555",
        "66666666",
        "77777777",
        "88888888",
        "99999999",
        "00000000"
    };

    public class PasswordValidationResult
    {
        public PasswordValidationStatus Status { get; set; }

        public bool Valid => Status == PasswordValidationStatus.ValidPassword;
    }

    private static bool DumbStringsBlacklist(string password)
    {
        if (string.IsNullOrEmpty(password))
            return true;

        for (int i = 0; i < PasswordBlacklist.Length; i++)
        {
            if (string.Equals(password, PasswordBlacklist[i], StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return string.IsNullOrWhiteSpace(password);
    }

    public static PasswordValidationResult Validate(string? username, string? password)
    {
        if (string.IsNullOrWhiteSpace(password) || string.IsNullOrWhiteSpace(username)) throw new ArgumentException("Username and password cannot be null or whitespace.");
        if (string.Equals(username, password, StringComparison.OrdinalIgnoreCase)) return new PasswordValidationResult { Status = PasswordValidationStatus.PasswordSameAsUsernameError };

        if (DumbStringsBlacklist(password)) return new PasswordValidationResult { Status = PasswordValidationStatus.DumbStringsError };
        if (password.Length < 8 || password.Length > 200) return new PasswordValidationResult { Status = PasswordValidationStatus.ShortPasswordError };
        return new PasswordValidationResult
        {
            Status = PasswordValidationStatus.ValidPassword
        };
    }
}
