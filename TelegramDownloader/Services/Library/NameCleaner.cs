using System.Text.RegularExpressions;
using TelegramDownloader.Models;

namespace TelegramDownloader.Services.Library
{
    /// <summary>
    /// Cleans a file or folder name before <see cref="MediaNameParser"/> looks
    /// for the title: web addresses, channel prefixes, tags glued to the title...
    /// Built-in rules the user turns on or off (<see cref="Presets"/>), then the
    /// user's own regular expressions, in order. Rules that cut the name keep
    /// the year and the episode number found in what they drop.
    /// </summary>
    public sealed class NameCleaner
    {
        public const string Remove = "remove";
        public const string Cut = "cut";
        public const int MaxRules = 50;
        public const int MaxPatternLength = 500;

        /// <summary>A user regex must not hold the scan: it gives up after this long on a name.</summary>
        public static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(100);

        private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

        private const string Tlds = "com|net|org|to|tv|cc|ws|biz|info|xyz|site|online|club|io|es|eu|me|li|nu|se|ch|co|ru|in|pro|top|link|one|app|vip|lat|mx|ar|cl|pe|uk|fr|it|de|pw|su|tk|ml|ga|cf|gq|ac|re|ag|sx|is|cx|la|ly|st|ph|pm|fm|cam|lol|win|bid|nz|cz|pl|eus|cat|gal";

        /// <summary>"www.newpct.com" anywhere. Always removed: dots in a web address would otherwise end up in the title.</summary>
        internal static readonly Regex WwwAddress = new($@"(?:https?://)?www\.(?:[a-z0-9-]+\.)+?(?:{Tlds})(?![a-z0-9-])(?:/\S*)?", Opts);

        private static readonly Regex Url = new(@"https?://\S+", Opts);
        // "DonTorrent.com" as a word of its own, or at the end of a dotted name
        private static readonly Regex StandaloneAddress = new($@"(?<![\w.])[a-z0-9][a-z0-9-]{{2,}}\.(?:{Tlds})(?![\w.])", Opts);
        private static readonly Regex TrailingAddress = new($@"\.[a-z0-9][a-z0-9-]{{3,}}\.(?:{Tlds})$", Opts);

        // "Atlantis1M1080", "PeliculaHDTV720p", "Tenet1080p": the uppercase M of newpct releases only
        private static readonly Regex GluedQuality = new(@"(?<=[\p{L}\d])(?:(?-i:M)|MicroHD|HDTV|BluRay|BDRip|BRRip|DVDRip|HDRip|WEB-?DL|WEBRip)?(?:2160|1080|720|576|480)[pi]?(?!\d)", Opts);
        private static readonly Regex Parentheses = new(@"\((?!\s*(?:19|20)\d{2}\s*\))[^()]*\)", Opts);
        private static readonly Regex Brackets = new(@"[\[\{](?!\s*(?:19|20)\d{2}\s*[\]\}])[^\[\]\{\}]*[\]\}]", Opts);
        private static readonly Regex ChannelPrefix = new(@"^\s*(?:(?:\[(?!\s*(?:19|20)\d{2}\s*\])[^\]]*\]|\{[^}]*\}|\(@[^)]*\)|@\w+)\s*[-–—:|·.]*\s*)+", Opts);
        private static readonly Regex Mentions = new(@"(?<![\w@#])[@#]\w+", Opts);
        private static readonly Regex LeadingNumber = new(@"^\s*\d{1,3}(?:\s*[-–_)]\s*|\.\s+)(?=\S)", Opts);
        private static readonly Regex Dash = new(@"\s[-–—]\s", Opts);
        private static readonly Regex Year = new(@"(?<!\d)(?:19|20)\d{2}(?!\d)", Opts);
        private static readonly Regex BracketedYear = new(@"[\(\[]\s*(?:19|20)\d{2}\s*[\)\]]", Opts);
        private static readonly Regex Spaces = new(@"\s+", Opts);

        /// <summary>The built-in rules, in the order they run, and whether they are on when the user has not chosen.</summary>
        public static readonly IReadOnlyList<(string Id, bool Default)> Presets = new[]
        {
            ("websites", true),
            ("channel-prefix", true),
            ("mentions", true),
            ("leading-number", false),
            ("cut-parenthesis", false),
            ("cut-bracket", false),
            ("cut-dash", false),
            ("glued-quality", true),
            ("parentheses", false),
            ("brackets", true),
        };

        public static IReadOnlyList<string> DefaultPresets { get; } = Presets.Where(p => p.Default).Select(p => p.Id).ToList();

        public static bool IsPreset(string? id) => Presets.Any(p => p.Id == id);

        /// <summary>Only the address fix every name gets.</summary>
        public static NameCleaner Basic { get; } = new(new List<Step>());

        private readonly List<Step> _steps;

        private NameCleaner(List<Step> steps) => _steps = steps;

        /// <summary>One rule that changed the name, and the name after it.</summary>
        public record Change(string Rule, string Result);

        public record Trace(string Result, IReadOnlyList<Change> Changes);

        private sealed record Step(string Id, Func<string, string> Apply);

        /// <summary>The cleaner of these settings. Invalid user rules are left out (the settings refuse them anyway).</summary>
        public static NameCleaner Create(IEnumerable<string>? presets, IEnumerable<LibraryCleanupRule>? rules)
        {
            var on = (presets ?? DefaultPresets).ToHashSet(StringComparer.Ordinal);
            var steps = Presets.Where(p => on.Contains(p.Id)).Select(p => new Step(p.Id, PresetStep(p.Id))).ToList();
            var index = 0;
            foreach (var rule in rules ?? Enumerable.Empty<LibraryCleanupRule>())
            {
                index++;
                if (rule == null || !rule.Enabled || Validate(rule) != null) continue;
                var rx = new Regex(rule.Pattern, Opts, Timeout);
                var replacement = rule.Replacement ?? string.Empty;
                steps.Add(new Step($"custom:{index}", rule.Mode == Cut
                    ? name => rx.Match(name) is { Success: true } m ? CutAt(name, m.Index) : name
                    : name => rx.Replace(name, replacement)));
            }
            return new NameCleaner(steps);
        }

        private sealed record Cached(List<string>? Presets, List<LibraryCleanupRule>? Rules, NameCleaner Cleaner);
        private static Cached? _cached;

        /// <summary>The cleaner of the current settings, built again only when they change.</summary>
        public static NameCleaner For(GeneralConfig config)
        {
            var cached = _cached;
            if (cached is Cached c && ReferenceEquals(c.Presets, config.LibraryCleanupPresets) && ReferenceEquals(c.Rules, config.LibraryCleanupRules))
                return c.Cleaner;
            var cleaner = Create(config.LibraryCleanupPresets, config.LibraryCleanupRules);
            _cached = new Cached(config.LibraryCleanupPresets, config.LibraryCleanupRules, cleaner);
            return cleaner;
        }

        /// <summary>Why a user rule cannot be used, or null when it can.</summary>
        public static string? Validate(LibraryCleanupRule rule)
        {
            if (string.IsNullOrWhiteSpace(rule.Pattern)) return "pattern is empty";
            if (rule.Pattern.Length > MaxPatternLength) return $"pattern is longer than {MaxPatternLength} characters";
            if (rule.Mode != Remove && rule.Mode != Cut) return "mode must be remove or cut";
            try
            {
                _ = new Regex(rule.Pattern, Opts, Timeout);
                return null;
            }
            catch (ArgumentException ex)
            {
                return "invalid regular expression: " + ex.Message;
            }
        }

        public string Clean(string name) => Run(name).Result;

        /// <summary>Cleans the name and tells which rules changed it, for the settings tester.</summary>
        public Trace Run(string name)
        {
            var changes = new List<Change>();
            var dotted = !string.IsNullOrEmpty(name) && !name.Contains(' ');
            var text = Apply("addresses", name ?? string.Empty, n => WwwAddress.Replace(n, " "), changes, dotted);
            foreach (var step in _steps)
                text = Apply(step.Id, text, step.Apply, changes, dotted);
            return new Trace(text, changes);
        }

        private static string Apply(string id, string text, Func<string, string> apply, List<Change> changes, bool dotted)
        {
            string result;
            try
            {
                result = apply(text);
            }
            catch (RegexMatchTimeoutException)
            {
                return text;
            }
            if (result == text) return text;
            // Removing a piece of "Some.Movie.[HDO].2019" leaves a space: the parser
            // would no longer see a dotted name, so the dots become spaces too
            if (dotted && result.Contains(' ')) result = result.Replace('.', ' ');
            result = Spaces.Replace(result, " ").Trim();
            changes.Add(new Change(id, result));
            return result;
        }

        private static Func<string, string> PresetStep(string id) => id switch
        {
            "websites" => n => TrailingAddress.Replace(StandaloneAddress.Replace(Url.Replace(n, " "), " "), string.Empty),
            "channel-prefix" => n => ChannelPrefix.Replace(n, string.Empty),
            "mentions" => n => Mentions.Replace(n, " "),
            "leading-number" => n => LeadingNumber.Replace(n, string.Empty),
            "cut-parenthesis" => n => CutAtFirst(n, "("),
            "cut-bracket" => n => CutAtFirst(n, "[{"),
            "cut-dash" => n => Dash.Matches(n).FirstOrDefault(m => HasText(n[..m.Index])) is { } m ? CutAt(n, m.Index) : n,
            "glued-quality" => n => GluedQuality.Match(n) is { Success: true } m ? CutAt(n, m.Index) : n,
            "parentheses" => n => Parentheses.Replace(n, " "),
            "brackets" => n => Brackets.Replace(n, " "),
            _ => n => n
        };

        /// <summary>Cuts at the first of these characters with some title before it.</summary>
        private static string CutAtFirst(string name, string chars)
        {
            for (var i = name.IndexOfAny(chars.ToCharArray()); i >= 0; i = name.IndexOfAny(chars.ToCharArray(), i + 1))
                if (HasText(name[..i])) return CutAt(name, i);
            return name;
        }

        private static bool HasText(string s) => s.Any(char.IsLetterOrDigit);

        /// <summary>
        /// Drops everything from <paramref name="index"/> on, but puts back the
        /// episode number and the year it held: "Serie (Castellano) 1x02" → "Serie 1x02".
        /// </summary>
        internal static string CutAt(string name, int index)
        {
            var head = name[..index];
            var tail = name[index..];
            var keep = new List<string>();
            if (MediaNameParser.FindEpisodeMarker(head) == null && MediaNameParser.FindEpisodeMarker(tail) is string episode)
                keep.Add(episode);
            if (!BracketedYear.IsMatch(head) && Year.Match(tail) is { Success: true } year && int.Parse(year.Value) <= DateTime.UtcNow.Year + 1)
                keep.Add($"({year.Value})");
            head = head.TrimEnd(' ', '.', '-', '–', '_', '(', '[', '{');
            return keep.Count == 0 ? head : $"{head} {string.Join(' ', keep)}";
        }
    }
}
