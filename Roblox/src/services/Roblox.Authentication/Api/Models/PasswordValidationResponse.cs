using Microsoft.VisualBasic;

namespace Roblox.Authentication.Api.Models;

/// <summary>
/// A result representing the information about if password is valid or not.
/// </summary>
public class PasswordValidationResponse
{
    /// <summary>
    /// The {Roblox.Authentication.Api.Models.PasswordValidationStatus} of the password validation
    /// </summary>
    public PasswordValidationStatus code { get; set; }

    /// <summary>
    /// The response message of the password validation.
    /// </summary>
    public string message { get; set; }
}
