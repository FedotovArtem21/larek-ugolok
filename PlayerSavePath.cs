using System.Security.Cryptography;

namespace Larek;

internal static class PlayerSavePath
{
    private const string CookieName = "larek.player";

    public static string Resolve(HttpContext context, string directory)
    {
        string? playerId = context.Request.Cookies[CookieName];
        if (playerId is not { Length: 64 } || !playerId.All(Uri.IsHexDigit))
        {
            playerId = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            context.Response.Cookies.Append(CookieName, playerId, new CookieOptions
            {
                HttpOnly = true,
                Secure = context.Request.IsHttps || !context.Request.Host.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                    && context.Request.Host.Host != "127.0.0.1",
                SameSite = SameSiteMode.Lax,
                Path = "/",
                MaxAge = TimeSpan.FromDays(365)
            });
        }

        return Path.Combine(directory, playerId.ToUpperInvariant() + ".json");
    }
}
