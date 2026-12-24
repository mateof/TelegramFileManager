using System.Security.Cryptography;
using System.Text;

namespace TelegramDownloader.Services.WebAuth
{
    /// <summary>
    /// The HTTP Basic check of <c>/webdav</c>.
    ///
    /// With a WebDAV user configured the credentials must match (constant time)
    /// and wrong ones are rate limited per client IP, like the web password.
    /// Without one, WebDAV only answers genuinely local requests (the rule of the
    /// LAN bypass): it used to be open to anyone who could reach the port.
    /// </summary>
    public static class WebDavAccess
    {
        /// <summary>Wrong WebDAV passwords, per client IP (separate from the web password).</summary>
        public static readonly LoginRateLimiter Limiter = new();

        public static bool IsAuthorized(string? user, string? password, string? authorizationHeader, bool genuinelyLocal,
            string clientKey, LoginRateLimiter? limiter = null)
        {
            limiter ??= Limiter;
            if (string.IsNullOrEmpty(user)) return genuinelyLocal;

            if (!limiter.IsAllowed(clientKey, out _)) return false;
            if (string.IsNullOrEmpty(authorizationHeader) || !authorizationHeader.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
                return false;

            string decoded;
            try
            {
                decoded = Encoding.UTF8.GetString(Convert.FromBase64String(authorizationHeader["Basic ".Length..].Trim()));
            }
            catch (FormatException)
            {
                limiter.RegisterFailure(clientKey);
                return false;
            }

            var sep = decoded.IndexOf(':');
            var ok = sep >= 0
                     && FixedTimeEquals(decoded[..sep], user)
                     & FixedTimeEquals(decoded[(sep + 1)..], password ?? "");
            if (!ok) limiter.RegisterFailure(clientKey);
            return ok;
        }

        private static bool FixedTimeEquals(string a, string b) =>
            CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
    }
}
