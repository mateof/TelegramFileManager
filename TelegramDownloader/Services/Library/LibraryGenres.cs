using TelegramDownloader.Services.Library;

namespace TelegramDownloader.Models.Library
{
    /// <summary>What the genres the providers give say about a title.</summary>
    public static class LibraryGenres
    {
        /// <summary>
        /// Whether a genre is "documentary", in the language of the library:
        /// Documentary, Documental, Documentaire, Dokumentarfilm, Documentário...
        /// (TMDB genre 99; OMDb gives it in English).
        /// </summary>
        public static bool IsDocumentary(string? genre)
        {
            if (string.IsNullOrWhiteSpace(genre)) return false;
            var g = MediaNameParser.RemoveDiacritics(genre.Trim().ToLowerInvariant());
            return g.StartsWith("docu") || g.StartsWith("dokument") || g.StartsWith("документ");
        }
    }
}
