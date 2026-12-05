using System.Text.RegularExpressions;
using TelegramDownloader.Services.Library;

namespace TelegramDownloader.Services.Audiobooks
{
    /// <summary>What a folder or file name says about a book.</summary>
    public class ParsedBook
    {
        public string Title { get; set; } = string.Empty;
        public string? Author { get; set; }
        public string? Narrator { get; set; }
        public string? Series { get; set; }
        public string? Sequence { get; set; }
        public int? Year { get; set; }
        /// <summary>The parent folder name, when it is not a generic one: often the author or the series.</summary>
        public string? Context { get; set; }

        /// <summary>The text sent to the providers.</summary>
        public string Query
        {
            get
            {
                var author = Author ?? Context;
                return string.IsNullOrWhiteSpace(author) ? Title : $"{Title} {author}";
            }
        }
    }

    /// <summary>
    /// Reads audiobook names: "Autor - Título", "Autor - Saga 03 - Título (Narrado por X)",
    /// "01. Título"... Pure: no I/O.
    /// </summary>
    public static class AudiobookNames
    {
        /// <summary>Audio formats an audiobook can come in.</summary>
        public static readonly IReadOnlySet<string> AudioExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mp3", ".m4b", ".m4a", ".aac", ".ogg", ".oga", ".opus", ".flac", ".wma", ".wav", ".mp2"
        };

        /// <summary>Formats that only audiobooks use: found anywhere, not only in audiobook folders.</summary>
        public static readonly IReadOnlySet<string> BookOnlyExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".m4b" };

        /// <summary>Folder names that hold audiobooks.</summary>
        private static readonly HashSet<string> BookFolderNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "audiolibros", "audiolibro", "audio libros", "audio libro", "audiobooks", "audiobook", "audio books", "audio book",
            "audiolivros", "audiolivro", "livres audio", "livre audio", "audiolibri", "audiolibre", "audiollibres",
            "horbucher", "horbuch", "hoerbuecher", "hoerbuch", "luisterboeken", "audiokniga", "audioknigi"
        };

        private static readonly Regex DiscFolder = new(@"^(cd|disc|disco|disk|parte|part|pt|tomo|vol|volumen|volume)[\s._-]*\d{1,3}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex PartSuffix = new(@"[\s._-]*[\(\[]?\s*(parte|part|pt|cd|disc|disco|disk|tomo)\.?\s*\d{1,3}\s*(de|of|/)?\s*\d{0,3}\s*[\)\]]?\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Narrator = new(@"[\(\[]\s*(narrad[oa]|le[ií]d[oa]|narrador[a]?|voz|lectura|read|narrated|lu|gelesen)\s*(por|by|de|par|von|:)?\s*(?<n>[^\)\]]+?)\s*[\)\]]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex NarratorTail = new(@"\s+[-–]?\s*(narrad[oa] por|le[ií]d[oa] por|narrated by|read by)\s+(?<n>.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex YearInBrackets = new(@"[\(\[]\s*(?<y>(19|20)\d{2})\s*[\)\]]", RegexOptions.Compiled);
        // [64kbps], (MP3), {Unabridged}, (Audiolibro), (Voz humana)...
        private static readonly Regex Noise = new(@"[\(\[\{]\s*(\d{2,3}\s*k(bps)?|mp3|m4b|m4a|aac|flac|opus|unabridged|abridged|integral|completo|audiolibro|audiobook|audio\s*libro|voz\s*humana|castellano|espa[nñ]ol|spanish|latino|english|ingl[eé]s|libro\s*completo|\d+\s*cds?|vbr|cbr|\d+\s*hz)[^\)\]\}]*[\)\]\}]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Brackets = new(@"[\[\{][^\]\}]*[\]\}]", RegexOptions.Compiled);
        private static readonly Regex LeadingNumber = new(@"^\s*(?<n>\d{1,3}(\.\d)?)\s*[.\-_)–]\s*(?<rest>.+)$", RegexOptions.Compiled);
        // "Saga 03", "Saga #3", "Saga, Libro 3", "Saga Book 3", "Saga Vol. 2"
        private static readonly Regex SeriesWithNumber = new(@"^(?<s>.+?)[\s,]*(#|n[º°o]\.?\s*|libro\s*|book\s*|vol\.?\s*|volumen\s*|tomo\s*|band\s*|livre\s*)?(?<n>\d{1,3}(\.\d)?)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex DashSplit = new(@"\s+[-–—]\s+|\s*[-–—]{2,}\s*|_-_", RegexOptions.Compiled);
        private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

        public static bool IsAudio(string? extension) =>
            !string.IsNullOrEmpty(extension) && AudioExtensions.Contains(extension.StartsWith('.') ? extension : "." + extension);

        public static bool IsBookOnly(string? extension) =>
            !string.IsNullOrEmpty(extension) && BookOnlyExtensions.Contains(extension.StartsWith('.') ? extension : "." + extension);

        public static bool IsBookFolderName(string? name) =>
            !string.IsNullOrWhiteSpace(name) && BookFolderNames.Contains(MediaNameParser.NormalizeForMatch(name));

        public static bool IsDiscFolder(string? name) => !string.IsNullOrWhiteSpace(name) && DiscFolder.IsMatch(name.Trim());

        /// <summary>The deepest folder on the path named like an audiobook folder ("Audiolibros/"), or null.</summary>
        public static string? BookRootFromPath(string? folderPath)
        {
            var segments = LibraryFolderRules.Normalize(folderPath).Split('/', StringSplitOptions.RemoveEmptyEntries);
            for (int i = segments.Length - 1; i >= 0; i--)
                if (IsBookFolderName(segments[i]))
                    return "/" + string.Join('/', segments.Take(i + 1)) + "/";
            return null;
        }

        /// <summary>Last segment of a folder path ("/a/b/" → "b"), or null for the root.</summary>
        public static string? FolderName(string? folderPath) =>
            LibraryFolderRules.Normalize(folderPath).Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();

        /// <summary>The parent folder path ("/a/b/" → "/a/").</summary>
        public static string Parent(string folderPath)
        {
            var segments = LibraryFolderRules.Normalize(folderPath).Split('/', StringSplitOptions.RemoveEmptyEntries);
            return segments.Length <= 1 ? "/" : "/" + string.Join('/', segments.Take(segments.Length - 1)) + "/";
        }

        public static string StripExtension(string name)
        {
            var ext = Path.GetExtension(name);
            return IsAudio(ext) || ext.Equals(".cue", StringComparison.OrdinalIgnoreCase) ? name[..^ext.Length] : name;
        }

        /// <summary>A file name without its extension nor a "Parte 2" / "CD1" ending: files with the same key are parts of one book.</summary>
        public static string PartKey(string fileName)
        {
            var name = PartSuffix.Replace(StripExtension(fileName), string.Empty);
            return MediaNameParser.NormalizeForMatch(name);
        }

        /// <summary>
        /// Reads a book name. <paramref name="context"/> is the parent folder name
        /// (an author or a series, often), left out when it is a generic one.
        /// </summary>
        public static ParsedBook Parse(string name, string? context = null)
        {
            var p = new ParsedBook();
            var s = StripExtension(name).Replace('_', ' ');
            s = PartSuffix.Replace(s, string.Empty);

            var narrator = Narrator.Match(s);
            if (narrator.Success)
            {
                p.Narrator = Clean(narrator.Groups["n"].Value);
                s = s.Remove(narrator.Index, narrator.Length);
            }
            var year = YearInBrackets.Match(s);
            if (year.Success)
            {
                p.Year = int.Parse(year.Groups["y"].Value);
                s = s.Remove(year.Index, year.Length);
            }
            s = Noise.Replace(s, " ");
            s = Brackets.Replace(s, " ");
            s = s.Replace("()", " ");
            var tail = NarratorTail.Match(s);
            if (tail.Success && p.Narrator == null)
            {
                p.Narrator = Clean(tail.Groups["n"].Value);
                s = s[..tail.Index];
            }
            s = Spaces.Replace(s, " ").Trim(' ', '-', '.', ',', '–');

            var parts = DashSplit.Split(s).Select(Clean).Where(x => x.Length > 0).ToList();
            if (parts.Count == 0) parts.Add(s);

            if (parts.Count == 1)
            {
                p.Title = parts[0];
            }
            else if (parts.Count == 2)
            {
                // "Autor - Título" is the usual order; a number in the first part is a series or an order
                if (SeriesWithNumber.Match(parts[0]) is { Success: true } sm && sm.Groups["s"].Value.Trim().Length > 0 && !LooksLikeYear(sm.Groups["n"].Value))
                {
                    p.Series = Clean(sm.Groups["s"].Value);
                    p.Sequence = sm.Groups["n"].Value;
                    p.Title = parts[1];
                }
                else if (IsNumber(parts[0]))
                {
                    p.Sequence = parts[0];
                    p.Title = parts[1];
                }
                else
                {
                    p.Author = parts[0];
                    p.Title = parts[1];
                }
            }
            else
            {
                p.Author = parts[0];
                p.Title = parts[^1];
                var middle = parts.Skip(1).Take(parts.Count - 2).ToList();
                // "Autor - Saga - 03 - Título" or "Autor - Saga 03 - Título"
                if (middle.Count == 2 && IsNumber(middle[1]))
                {
                    p.Series = middle[0];
                    p.Sequence = middle[1];
                }
                else if (middle.Count == 1 && SeriesWithNumber.Match(middle[0]) is { Success: true } m && m.Groups["s"].Value.Trim().Length > 0)
                {
                    p.Series = Clean(m.Groups["s"].Value);
                    p.Sequence = m.Groups["n"].Value;
                }
                else if (middle.Count == 1 && IsNumber(middle[0]))
                {
                    p.Sequence = middle[0];
                }
                else
                {
                    p.Series = string.Join(" ", middle);
                }
            }

            // "03. Título" or "03 - Título" inside a series folder
            var lead = LeadingNumber.Match(p.Title);
            if (lead.Success && p.Sequence == null)
            {
                p.Sequence = lead.Groups["n"].Value;
                p.Title = Clean(lead.Groups["rest"].Value);
            }
            if (p.Year == null && Regex.Match(p.Title, @"\s(?<y>(19|20)\d{2})$") is { Success: true } ty && p.Title.Length > 6)
            {
                p.Year = int.Parse(ty.Groups["y"].Value);
                p.Title = p.Title[..ty.Index].Trim();
            }
            p.Sequence = p.Sequence?.TrimStart('0') is { Length: > 0 } seq ? seq : p.Sequence;

            if (!string.IsNullOrWhiteSpace(context) && !IsBookFolderName(context) && !IsDiscFolder(context))
            {
                var ctx = Parse(context);
                p.Context = ctx.Title.Length > 0 ? (ctx.Author == null ? ctx.Title : $"{ctx.Author} {ctx.Title}") : null;
                if (p.Sequence != null && p.Series == null && p.Context != null)
                    p.Series = ctx.Title;
            }
            return p;
        }

        private static bool IsNumber(string s) => Regex.IsMatch(s.Trim(), @"^\d{1,3}(\.\d)?$");

        private static bool LooksLikeYear(string s) => s.Length == 4;

        private static string Clean(string s) => Spaces.Replace(s, " ").Trim(' ', '-', '.', ',', '–', '_');

        /// <summary>Numbers inside names compare as numbers: "2" before "10".</summary>
        public static int NaturalCompare(string? a, string? b)
        {
            a ??= string.Empty;
            b ??= string.Empty;
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
                {
                    int si = i, sj = j;
                    while (i < a.Length && char.IsDigit(a[i])) i++;
                    while (j < b.Length && char.IsDigit(b[j])) j++;
                    var na = a[si..i].TrimStart('0');
                    var nb = b[sj..j].TrimStart('0');
                    if (na.Length != nb.Length) return na.Length.CompareTo(nb.Length);
                    var c = string.CompareOrdinal(na, nb);
                    if (c != 0) return c;
                }
                else
                {
                    var c = char.ToLowerInvariant(a[i]).CompareTo(char.ToLowerInvariant(b[j]));
                    if (c != 0) return c;
                    i++;
                    j++;
                }
            }
            return (a.Length - i).CompareTo(b.Length - j);
        }

        /// <summary>A readable chapter title from a track file name: "03 - La huida.mp3" → "La huida".</summary>
        public static string ChapterTitleFromFile(string fileName, int index)
        {
            var s = StripExtension(fileName).Replace('_', ' ');
            var lead = LeadingNumber.Match(s);
            if (lead.Success) s = lead.Groups["rest"].Value;
            s = Clean(s);
            return s.Length == 0 || IsNumber(s) ? $"Capítulo {index + 1}" : s;
        }
    }
}
