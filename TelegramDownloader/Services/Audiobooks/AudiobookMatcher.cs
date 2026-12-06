using TelegramDownloader.Models.Audiobooks;
using TelegramDownloader.Models.Library;
using TelegramDownloader.Services.Library;

namespace TelegramDownloader.Services.Audiobooks
{
    public sealed record BookMatch(BookCandidate Candidate, double Score)
    {
        public string Status => LibraryMatcher.StatusFor(Score);
    }

    /// <summary>Scores book candidates against what the names say. Pure: no I/O.</summary>
    public static class AudiobookMatcher
    {
        public static BookMatch? Best(ParsedBook parsed, IReadOnlyList<BookCandidate> candidates)
        {
            BookMatch? best = null;
            for (int i = 0; i < candidates.Count; i++)
            {
                // Providers return the most relevant first: earlier wins ties
                var score = Math.Min(1.0, Score(parsed, candidates[i]) + 0.01 * (1.0 - (double)i / Math.Max(1, candidates.Count)));
                if (best == null || score > best.Score)
                    best = new BookMatch(candidates[i], score);
            }
            return best;
        }

        public static double Score(ParsedBook parsed, BookCandidate c)
        {
            var title = MediaNameParser.NormalizeForMatch(parsed.Title);
            if (title.Length == 0) return 0;
            var candidateTitle = MediaNameParser.NormalizeForMatch(c.Title);
            var full = MediaNameParser.NormalizeForMatch($"{c.Title} {c.Subtitle}");
            // "El imperio final (Nacidos de la bruma 1)", "Dune: Las crónicas de Dune 1"
            var bare = MediaNameParser.NormalizeForMatch(BareTitle(c.Title));

            var direct = Math.Max(Math.Max(LibraryMatcher.Similarity(title, candidateTitle), LibraryMatcher.Similarity(title, full)), LibraryMatcher.Similarity(title, bare));
            var author = parsed.Author ?? parsed.Context;
            var directAuthor = AuthorFactor(author, c.Authors, parsed.Author != null);

            // "Título - Autor": the parts the other way round
            double swapped = 0, swappedAuthor = 0;
            if (parsed.Author != null)
            {
                var other = MediaNameParser.NormalizeForMatch(parsed.Author);
                swapped = Math.Max(Math.Max(LibraryMatcher.Similarity(other, candidateTitle), LibraryMatcher.Similarity(other, full)), LibraryMatcher.Similarity(other, bare));
                swappedAuthor = AuthorFactor(parsed.Title, c.Authors, true);
            }

            var score = Math.Max(direct * directAuthor, swapped * swappedAuthor);

            // A series and number that agree confirm it
            if (parsed.Sequence != null && c.Series.Any(s => s.Sequence != null && Same(s.Sequence, parsed.Sequence)))
                score = Math.Min(1.0, score + 0.03);
            if (parsed.Year.HasValue && c.Year.HasValue && Math.Abs(parsed.Year.Value - c.Year.Value) <= 1)
                score = Math.Min(1.0, score + 0.02);
            return score;
        }

        private static readonly System.Text.RegularExpressions.Regex Bracketed = new(@"\s*[\(\[][^\)\]]*[\)\]]", System.Text.RegularExpressions.RegexOptions.Compiled);

        /// <summary>The title without the series in brackets nor what follows a colon.</summary>
        public static string BareTitle(string title)
        {
            var s = Bracketed.Replace(title, string.Empty);
            var colon = s.IndexOf(':');
            if (colon > 2) s = s[..colon];
            return s.Trim();
        }

        private static bool Same(string a, string b) =>
            a.TrimStart('0').Equals(b.TrimStart('0'), StringComparison.OrdinalIgnoreCase);

        /// <summary>How much the author agrees: 1 when it does, less when it does not, a little less when unknown.</summary>
        private static double AuthorFactor(string? wanted, IReadOnlyList<string> authors, bool explicitAuthor)
        {
            if (string.IsNullOrWhiteSpace(wanted)) return 0.9;
            if (authors.Count == 0) return 0.88;
            var w = MediaNameParser.NormalizeForMatch(wanted);
            var best = 0.0;
            foreach (var a in authors)
            {
                var n = MediaNameParser.NormalizeForMatch(a);
                var sim = LibraryMatcher.Similarity(w, n);
                // "Sanderson" for "Brandon Sanderson", or the author inside a longer folder name
                var tokens = n.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var wanted_ = w.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length > 0 && tokens.Where(t => t.Length > 2).All(t => wanted_.Contains(t))) sim = Math.Max(sim, 0.95);
                else if (tokens.Length > 1 && wanted_.Contains(tokens[^1]) && tokens[^1].Length > 3) sim = Math.Max(sim, 0.85);
                best = Math.Max(best, sim);
            }
            if (best >= 0.85) return 1.0;
            if (best >= 0.6) return 0.93;
            // The parent folder may be a series rather than the author: a mismatch there means little
            return explicitAuthor ? 0.72 : 0.88;
        }

        /// <summary>
        /// Fills what <paramref name="book"/> lacks from a candidate. With <paramref name="primary"/>
        /// the candidate also sets the identity and the main fields.
        /// </summary>
        public static void Apply(Audiobook book, BookCandidate c, bool primary)
        {
            if (primary)
            {
                book.Provider = c.Provider;
                book.ProviderId = c.ProviderId;
                book.Title = c.Title;
                book.Subtitle = c.Subtitle;
                if (c.Authors.Count > 0) book.Authors = c.Authors.ToList();
            }
            book.ExternalIds[c.Provider] = c.ProviderId;
            if (!string.IsNullOrWhiteSpace(c.Asin)) book.ExternalIds.TryAdd("asin", c.Asin);
            if (!string.IsNullOrWhiteSpace(c.Isbn)) book.ExternalIds.TryAdd("isbn", c.Isbn);
            if (book.Authors.Count == 0 && c.Authors.Count > 0) book.Authors = c.Authors.ToList();
            if (book.Narrators.Count == 0 && c.Narrators.Count > 0) book.Narrators = c.Narrators.ToList();
            if (book.Series.Count == 0 && c.Series.Count > 0) book.Series = c.Series.ToList();
            book.Subtitle ??= c.Subtitle;
            book.Publisher ??= c.Publisher;
            book.Year ??= c.Year;
            book.Language ??= c.Language;
            if (book.Genres.Count == 0 && c.Genres.Count > 0) book.Genres = c.Genres.ToList();
            book.Description ??= c.Description;
            book.CoverUrl ??= c.CoverUrl;
            book.Rating ??= c.Rating;
            book.ProviderDurationMs ??= c.DurationMs;
        }

        /// <summary>Back to what the names say: no provider data.</summary>
        public static void Clear(Audiobook book)
        {
            book.Provider = null;
            book.ProviderId = null;
            book.ExternalIds = new Dictionary<string, string>();
            book.Title = book.ParsedTitle;
            book.Subtitle = null;
            book.Authors = book.ParsedAuthor != null ? new List<string> { book.ParsedAuthor } : new List<string>();
            book.Narrators = book.ParsedNarrator != null ? new List<string> { book.ParsedNarrator } : new List<string>();
            book.Series = book.ParsedSeries != null ? new List<AudiobookSeriesRef> { new() { Name = book.ParsedSeries, Sequence = book.ParsedSequence } } : new List<AudiobookSeriesRef>();
            book.Publisher = null;
            book.Year = book.ParsedYear;
            book.Language = null;
            book.Genres = new List<string>();
            book.Description = null;
            book.CoverUrl = null;
            book.Rating = null;
            book.ProviderDurationMs = null;
            book.Confidence = 0;
            book.SortTitle = MediaNameParser.SortTitle(book.Title);
        }
    }
}
