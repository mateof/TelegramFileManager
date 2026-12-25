namespace TelegramDownloader.Middleware
{
    /// <summary>
    /// Security headers of every response.
    ///
    /// Everywhere: <c>X-Content-Type-Options: nosniff</c>, <c>X-Frame-Options:
    /// SAMEORIGIN</c> (no other site can frame the app) and <c>Referrer-Policy:
    /// same-origin</c>.
    ///
    /// Files served as such (Telegram files, local files, WebDAV...) may be HTML
    /// or SVG written by anyone who can post in a channel: opened in the browser
    /// they would run with the app's origin and drive the API with the session.
    /// Outside the web app and the API docs, a document of an active type gets
    /// <c>Content-Security-Policy: sandbox</c>: it opens, but in a unique origin and
    /// without scripts.
    /// </summary>
    public class SecurityHeadersMiddleware
    {
        private static readonly string[] ActiveTypes =
        {
            "text/html", "application/xhtml+xml", "image/svg+xml", "text/xml", "application/xml"
        };

        private readonly RequestDelegate _next;

        public SecurityHeadersMiddleware(RequestDelegate next) => _next = next;

        public Task InvokeAsync(HttpContext context)
        {
            // The path as it arrived: the SPA fallback rewrites it to /index.html
            // before the response starts, and /app must not be sandboxed.
            var path = context.Request.PathBase + context.Request.Path;
            context.Response.OnStarting(() =>
            {
                Apply(path, context.Response.ContentType, context.Response.Headers);
                return Task.CompletedTask;
            });
            return _next(context);
        }

        public static void Apply(PathString path, string? contentType, IHeaderDictionary headers)
        {
            headers["X-Content-Type-Options"] = "nosniff";
            headers["X-Frame-Options"] = "SAMEORIGIN";
            headers["Referrer-Policy"] = "same-origin";
            if (NeedsSandbox(path, contentType))
                headers["Content-Security-Policy"] = "sandbox";
        }

        /// <summary>Whether a response is a document of an active type that is not part of the app itself.</summary>
        public static bool NeedsSandbox(PathString path, string? contentType)
        {
            if (string.IsNullOrEmpty(contentType)) return false;
            var type = contentType.Split(';')[0].Trim();
            if (!ActiveTypes.Any(t => t.Equals(type, StringComparison.OrdinalIgnoreCase))) return false;
            // The web app and the Swagger UI are the server's own pages
            return !(path.StartsWithSegments("/app", StringComparison.OrdinalIgnoreCase)
                     || path.StartsWithSegments("/api-docs", StringComparison.OrdinalIgnoreCase)
                     || path.StartsWithSegments("/swagger", StringComparison.OrdinalIgnoreCase)
                     || path == "/" || !path.HasValue);
        }
    }
}
