using Roblox.Authentication.Api.Models.Request;

namespace Roblox.Authentication.Api.Models;

// site sends "Male", clients send 2, take both
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum Gender
{
	Unknown = 1, Male = 2, Female = 3
}

// the android app writes 2003-1-1T12:00:00.000Z (no zero padding), strict iso parsing failed the whole body
public class LenientDate : System.Text.Json.Serialization.JsonConverter<DateTime?>
{
	public override DateTime? Read(ref System.Text.Json.Utf8JsonReader r, Type t, System.Text.Json.JsonSerializerOptions o)
	{
		if (r.TokenType != System.Text.Json.JsonTokenType.String) return null;
		return DateTime.TryParse(r.GetString(), System.Globalization.CultureInfo.InvariantCulture,
			System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : null;
	}

	public override void Write(System.Text.Json.Utf8JsonWriter w, DateTime? v, System.Text.Json.JsonSerializerOptions o)
	{
		if (v is { } d) w.WriteStringValue(d);
		else w.WriteNullValue();
	}
}

public class SignupRequest
{
    public string? username { get; set; }
    public string? password { get; set; }
    public Gender? gender { get; set; }
    [System.Text.Json.Serialization.JsonConverter(typeof(LenientDate))]
    public DateTime? birthday { get; set; }
    public bool isTosAgreementBoxChecked { get; set; }
    public string? email { get; set; }
    public string? locale { get; set; }
    public long[]? assetIds { get; set; }
    public int bodyColorId { get; set; }
    public double bodyTypeScale { get; set; }
    public double headScale { get; set; }
    public double heightScale { get; set; }
    public double widthScale { get; set; }
    public double proportionScale { get; set; }
    public ReferralDataModel? referralData { get; set; }
    public string[]? agreementIds { get; set; }
    public string? identityVerificationResultToken { get; set; }
    public SecureAuthenticationIntentModel? secureAuthenticationIntent { get; set; }
    public OtpSessionModel? otpSession { get; set; }
    public string? captchaId { get; set; }
    public string? captchaToken { get; set; }
    public string? captchaProvider { get; set; }
    public string? challengeId { get; set; }

}
