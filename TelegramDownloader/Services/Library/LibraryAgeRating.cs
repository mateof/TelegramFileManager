using System.Text.RegularExpressions;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Api;
using TelegramDownloader.Models.Library;

namespace TelegramDownloader.Services.Library
{
    /// <summary>
    /// The minimum age of a title, from the age ratings TMDB keeps per country
    /// (or the one the administrator set by hand). Null when it is not known:
    /// a user with an age limit does not see it.
    /// </summary>
    public static partial class LibraryAgeRating
    {
        /// <summary>Ages offered to the administrator for a user and for a title.</summary>
        public static readonly int[] Steps = { 0, 7, 12, 16, 18 };

        /// <summary>Ratings that are not a number, per country (upper case).</summary>
        private static readonly Dictionary<string, Dictionary<string, int>> Named = new(StringComparer.OrdinalIgnoreCase)
        {
            ["ES"] = new(StringComparer.OrdinalIgnoreCase) { ["A"] = 0, ["AI"] = 0, ["TP"] = 0, ["APTA"] = 0, ["X"] = 18 },
            ["US"] = new(StringComparer.OrdinalIgnoreCase)
            {
                ["G"] = 0, ["PG"] = 10, ["PG-13"] = 13, ["R"] = 17, ["NC-17"] = 18,
                ["TV-Y"] = 0, ["TV-Y7"] = 7, ["TV-Y7-FV"] = 7, ["TV-G"] = 0, ["TV-PG"] = 10, ["TV-14"] = 14, ["TV-MA"] = 17
            },
            ["GB"] = new(StringComparer.OrdinalIgnoreCase) { ["U"] = 0, ["UC"] = 0, ["PG"] = 8, ["12A"] = 12, ["R18"] = 18 },
            ["FR"] = new(StringComparer.OrdinalIgnoreCase) { ["U"] = 0, ["TP"] = 0 },
            ["IT"] = new(StringComparer.OrdinalIgnoreCase) { ["T"] = 0 },
            ["PT"] = new(StringComparer.OrdinalIgnoreCase) { ["T"] = 0, ["M/3"] = 3, ["M/6"] = 6, ["M/12"] = 12, ["M/14"] = 14, ["M/16"] = 16, ["M/18"] = 18 },
            ["CA"] = new(StringComparer.OrdinalIgnoreCase) { ["G"] = 0, ["PG"] = 10, ["14A"] = 14, ["18A"] = 18, ["R"] = 18, ["A"] = 18 },
            ["AU"] = new(StringComparer.OrdinalIgnoreCase) { ["G"] = 0, ["PG"] = 10, ["M"] = 15, ["MA15+"] = 15, ["MA 15+"] = 15, ["R18+"] = 18, ["R 18+"] = 18, ["X18+"] = 18 },
            ["BR"] = new(StringComparer.OrdinalIgnoreCase) { ["L"] = 0 },
            ["MX"] = new(StringComparer.OrdinalIgnoreCase) { ["AA"] = 0, ["A"] = 0, ["B"] = 12, ["B-15"] = 15, ["C"] = 18, ["D"] = 18 },
            ["NL"] = new(StringComparer.OrdinalIgnoreCase) { ["AL"] = 0 }
        };

        [GeneratedRegex(@"\d{1,2}")]
        private static partial Regex Digits();

        /// <summary>The age a rating means in its country; null when it is not understood (NR, Unrated...).</summary>
        public static int? AgeOf(string? country, string? rating)
        {
            if (string.IsNullOrWhiteSpace(rating)) return null;
            var r = rating.Trim();
            if (country != null && Named.TryGetValue(country, out var names) && names.TryGetValue(r, out var named)) return named;
            var m = Digits().Match(r);
            if (m.Success && int.TryParse(m.Value, out var age) && age <= 21) return age;
            return null;
        }

        /// <summary>
        /// The age of a title: the one set by hand, else the rating of the library
        /// country (or the US one), else the highest of the other countries.
        /// </summary>
        public static int? AgeOf(LibraryItem item)
        {
            if (item.AgeOverride.HasValue) return item.AgeOverride;
            var ratings = item.Certifications;
            if (ratings == null || ratings.Count == 0) return null;
            var (rating, country) = LibraryCertifications.Pick(ratings, GeneralConfigStatic.config?.LibraryLanguage);
            if (AgeOf(country, rating) is int picked) return picked;
            var others = ratings.Select(kv => AgeOf(kv.Key, kv.Value)).OfType<int>().ToList();
            return others.Count > 0 ? others.Max() : null;
        }

        /// <summary>Whether a user limited to <paramref name="maxAge"/> may see the title (no limit: always).</summary>
        public static bool Allows(int? maxAge, LibraryItem item) =>
            maxAge is not int limit || AgeOf(item) is int age && age <= limit;
    }
}
