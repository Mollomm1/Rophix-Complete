namespace Roblox.Authentication.Api.Models;

public enum UsernameValidationStatus
{
	ValidUsername,
	AlreadyInUseError,
	ModerationError,
	InvalidLengthError,
	StartsOrEndsWithUnderscoreError,
	TooManyUnderscoresError,
	ContainsSpacesError,
	InvalidCharactersError,
	ContainsPiiError,
	ContainsReservedUsernameError
}

public class UsernameValidationResponse
{
	public UsernameValidationStatus code { get; set; }
	public string message { get; set; } = "";
}
