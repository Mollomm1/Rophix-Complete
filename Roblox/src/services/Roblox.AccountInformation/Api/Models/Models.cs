namespace Roblox.AccountInformation.Api.Models;

public class BirthdateRequest
{
	public int birthMonth { get; set; }
	public int birthDay { get; set; }
	public int birthYear { get; set; }
}

public class BirthdateResponse
{
	public int birthMonth { get; set; }
	public int birthDay { get; set; }
	public int birthYear { get; set; }
}

public class DescriptionRequest
{
	public string? description { get; set; }
}

public class DescriptionResponse
{
	public string description { get; set; } = "";
}

public class GenderRequest
{
	public int? gender { get; set; }
}

public class GenderResponse
{
	public int gender { get; set; }
}
