using TelegramDownloader.Models;
using TelegramDownloader.Services.WebAuth;

namespace TelegramDownloader.Services.Library
{
    /// <summary>The profile the progress in the library is read and saved under: the user of the request.</summary>
    public interface ILibraryProfile
    {
        string Current { get; }
    }

    /// <summary>The user of the current request; the administrator outside of a request (scans).</summary>
    public sealed class HttpLibraryProfile : ILibraryProfile
    {
        private readonly IHttpContextAccessor _http;

        public HttpLibraryProfile(IHttpContextAccessor http) => _http = http;

        public string Current => _http.HttpContext.GetCurrentUser().Profile;
    }

    /// <summary>Always the same profile (tests, and code that works for the administrator).</summary>
    public sealed class FixedLibraryProfile : ILibraryProfile
    {
        public FixedLibraryProfile(string profile = WebUser.AdminId) => Current = profile;

        public string Current { get; }
    }
}
