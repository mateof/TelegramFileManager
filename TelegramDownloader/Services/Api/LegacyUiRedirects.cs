namespace TelegramDownloader.Services.Api
{
    /// <summary>
    /// The web app lives at <c>/app</c>. The server root and the page URLs of
    /// the retired classic (Blazor) interface redirect to their web app
    /// equivalents, so bookmarks and links keep working.
    /// </summary>
    public static class LegacyUiRedirects
    {
        /// <summary>Old path (an optional <c>{id}</c> segment) and where it goes now.</summary>
        public static readonly IReadOnlyList<(string Pattern, string Target)> Routes = new[]
        {
            ("/", "/app/"),
            ("/setup", "/app/setup"),
            ("/config", "/app/settings"),
            ("/downloads", "/app/transfers"),
            ("/logs", "/app/logs"),
            ("/loglist", "/app/logs"),
            ("/fetchdata", "/app/system"),
            ("/fetchdata/{id}", "/app/chat/{id}"),
            ("/filegrid/{id}", "/app/chat/{id}?view=media"),
            ("/fm/{id}", "/app/channels/{id}"),
            ("/local-files", "/app/local"),
            ("/localfm/{id}", "/app/local"),
            ("/shared/{id}", "/app/shared/{id}"),
            ("/shared-local/{id}", "/app/local"),
            ("/tempfm/{id}", "/app/temp")
        };

        /// <summary>
        /// The web app URL for an old path, or null when the path is not one
        /// of <see cref="Routes"/>. A trailing slash and the case are ignored.
        /// </summary>
        public static string? Resolve(string? path)
        {
            if (string.IsNullOrEmpty(path)) path = "/";
            var trimmed = path.Length > 1 ? path.TrimEnd('/') : path;
            if (trimmed.Length == 0) trimmed = "/";

            foreach (var (pattern, target) in Routes)
            {
                if (!pattern.EndsWith("/{id}", StringComparison.Ordinal))
                {
                    if (string.Equals(trimmed, pattern, StringComparison.OrdinalIgnoreCase)) return target;
                    continue;
                }

                var prefix = pattern[..^"{id}".Length];
                if (!trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                var id = trimmed[prefix.Length..];
                if (id.Length == 0 || id.Contains('/')) continue;
                return target.Replace("{id}", Uri.EscapeDataString(Uri.UnescapeDataString(id)), StringComparison.Ordinal);
            }
            return null;
        }

        /// <summary>Maps every old path to a (temporary) redirect to the web app.</summary>
        public static IEndpointRouteBuilder MapLegacyUiRedirects(this IEndpointRouteBuilder endpoints)
        {
            var methods = new[] { HttpMethods.Get, HttpMethods.Head };
            foreach (var (pattern, _) in Routes)
            {
                endpoints.MapMethods(pattern, methods, (HttpContext context) =>
                {
                    var target = Resolve(context.Request.Path.Value) ?? "/app/";
                    context.Response.Headers.CacheControl = "no-store";
                    return Results.Redirect(context.Request.PathBase + target, permanent: false);
                }).ExcludeFromDescription();
            }
            return endpoints;
        }
    }
}
