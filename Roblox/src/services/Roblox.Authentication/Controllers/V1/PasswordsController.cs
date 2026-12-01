using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Identity.Client;
using Roblox.Authentication.Api.Models;
using Roblox.Authentication.Database;
using Roblox.Authentication.Validators;
using Roblox.ServiceDiscovery;
using System.Numerics;

namespace Roblox.Authentication.Controllers;
[ApiController]
[Route("/v1")]
[ApiExplorerSettings(GroupName = "v1")]
public class PasswordsController : ControllerBase
{
    private readonly ServiceInfo _service;
    private readonly AppDbContext _db;

    public PasswordsController(ServiceInfo service, AppDbContext db)
    {
        _service = service;
        _db = db;
    }

    /// <summary>
    /// Endpoint for checking if a password is valid.
    /// </summary>
    /// <param name="request">The {Roblox.Authentication.Api.Models.PasswordValidationModel}.</param>
    /// <response code="200">Success</response>
    /// <response code="400">
    /// 1: Valid Username and Password are required. Please try again.
    /// </response>
    [HttpPost("passwords/validate")]
    [HttpPost("/v2/passwords/validate")]
    [ProducesResponseType(200, Type = typeof(PasswordValidationResponse))]
    // TODO requires authentication, but we don't have a way to do that yet
    public IActionResult ValidatePasswordPost([FromBody] PasswordValidationModel request) => ValidatePassword(request);

    /// <summary>
    /// Endpoint for checking if a password is valid.
    /// </summary>
    /// <param name="request"></param>
    /// <response code="200">Success</response>
    /// <response code="400">
    /// 1: Valid Username and Password are required. Please try again.
    /// </response>
    [HttpGet("passwords/validate")]
    [HttpGet("/v2/passwords/validate")] // android lua app signup
    [ProducesResponseType(200, Type= typeof(PasswordValidationResponse))]
    public IActionResult ValidatePasswordGet([FromQuery(Name = "request")] PasswordValidationModel request) => ValidatePassword(request);

    private IActionResult ValidatePassword(PasswordValidationModel request)
    {
        try
        {
            PasswordValidator.PasswordValidationResult result = PasswordValidator.Validate(request.username, request.password);

            string message = result.Status switch
            {
                PasswordValidationStatus.ValidPassword => "Password is valid",
                PasswordValidationStatus.ShortPasswordError => "Password must be between 8 and 200 characters long",
                PasswordValidationStatus.WeakPasswordError => "Password is too weak",
                PasswordValidationStatus.PasswordSameAsUsernameError => "Password must not be your username",
                PasswordValidationStatus.ForbiddenPasswordError => "Password is not allowed",
                PasswordValidationStatus.DumbStringsError => "Please create a more complex password",
                _ => "stop complaining"
            };

            return Ok(new PasswordValidationResponse { code = result.Status, message = message });
        } catch (ArgumentException e) { return BadRequest(new { errors = new[] { new { code = 1, message = "Valid Username and Password are required. Please try again." } } }); }
    }
}