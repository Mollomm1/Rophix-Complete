using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;
using Roblox.Authentication.Api.Models;
using Roblox.Authentication.Api.Models.Request;

namespace Roblox.Authentication.Database.Models;

[Table("SavedStates")]
public class SavedState
{
    [Key]
    public Guid Id { get; set; } = Guid.NewGuid();

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; } = DateTime.UtcNow.AddMinutes(15);
    public bool Processing { get; set; }
    
    public string? username { get; set; }
    public string? passwordHash { get; set; }
    public Gender? gender { get; set; }
    public DateTime? birthday { get; set; }
    public bool isTosAgreementBoxChecked { get; set; }
    public string? email { get; set; }
    public string? locale { get; set; }

    public string? assetIds { get; set; }
    public int bodyColorId { get; set; }
    public double bodyTypeScale { get; set; }
    public double headScale { get; set; }
    public double heightScale { get; set; }
    public double widthScale { get; set; }
    public double proportionScale { get; set; }

    public string? referralData { get; set; }
    public string? agreementIds { get; set; }
    public string? identityVerificationResultToken { get; set; }
    public string? secureAuthenticationIntent { get; set; }
    public string? otpSession { get; set; }

    public string? captchaId { get; set; }
    public string? captchaToken { get; set; }
    public string? captchaProvider { get; set; }
    public string? challengeId { get; set; }
}