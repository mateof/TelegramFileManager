using TelegramDownloader.Models;
using TelegramDownloader.Services.WebAuth;

namespace TelegramDownloader.Services.Library
{
    /// <summary>
    /// Who is looking at the library: the profile its progress is read and
    /// saved under, and what it may see.
    /// </summary>
    public interface ILibraryProfile
    {
        string Current { get; }

        /// <summary>A user who is not the administrator: it sees only what its permissions allow.</summary>
        bool Restricted { get; }

        /// <summary>Highest age it may see; null: no limit.</summary>
        int? MaxAge { get; }
    }

    /// <summary>The user of the current request; the administrator outside of a request (scans).</summary>
    public sealed class HttpLibraryProfile : ILibraryProfile
    {
        private readonly IHttpContextAccessor _http;

        public HttpLibraryProfile(IHttpContextAccessor http) => _http = http;

        private CurrentUser User => _http.HttpContext.GetCurrentUser();

        public string Current => User.Profile;
        public bool Restricted => !User.IsAdmin;
        public int? MaxAge => User.IsAdmin ? null : User.Permissions.MaxAge;
    }

    /// <summary>A fixed viewer (tests, and code that works for the administrator).</summary>
    public sealed class FixedLibraryProfile : ILibraryProfile
    {
        public FixedLibraryProfile(string profile = WebUser.AdminId, int? maxAge = null)
        {
            Current = profile;
            MaxAge = maxAge;
        }

        public string Current { get; }
        public bool Restricted => Current != WebUser.AdminId;
        public int? MaxAge { get; }
    }
}
