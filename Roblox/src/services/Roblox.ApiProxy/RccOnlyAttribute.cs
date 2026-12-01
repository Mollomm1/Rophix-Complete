using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Roblox.ApiProxy;

// game server only endpoints: rcc sends HKLM\SOFTWARE\(WOW6432Node\)ROBLOX Corporation\Roblox\AccessKey as the "accesskey" header,
// tools\set-rcc-key.ps1 writes Rcc:AccessKey from appsettings into that registry value
public class RccOnlyAttribute : ActionFilterAttribute
{
	public override void OnActionExecuting(ActionExecutingContext context)
	{
		var config = context.HttpContext.RequestServices.GetRequiredService<IConfiguration>();
		var want = config["Rcc:AccessKey"] ?? "";
		var got = context.HttpContext.Request.Headers["accesskey"].ToString();
		var ok = want.Length >= 32 && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(got), Encoding.UTF8.GetBytes(want));
		if (!ok)
			context.Result = new ObjectResult(new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } }) { StatusCode = 403 };
	}
}
