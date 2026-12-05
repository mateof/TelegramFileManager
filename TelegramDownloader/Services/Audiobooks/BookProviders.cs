using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using TelegramDownloader.Data.db;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Audiobooks;
using TelegramDownloader.Services.Library;

namespace TelegramDownloader.Services.Audiobooks
{
    /// <summary>A book at a metadata provider, with everything the search gave.</summary>
    public class BookCandidate
    {
        public string Provider { get; set; } = string.Empty;
        public string ProviderId { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string? Subtitle { get; set; }
        public List<string> Authors { get; set; } = new();
        public List<string> Narrators { get; set; } = new();
        public List<AudiobookSeriesRef> Series { get; set; } = new();
        public string? Publisher { get; set; }
        public int? Year { get; set; }
        public string? Language { get; set; }
        public List<string> Genres { get; set; } = new();
        public string? Description { get; set; }
        public string? CoverUrl { get; set; }
        public double? Rating { get; set; }
        public long? DurationMs { get; set; }
        public string? Isbn { get; set; }
        public string? Asin { get; set; }
        /// <summary>A page about the book at the provider.</summary>
        public string? Link { get; set; }
    }

    /// <summary>A source of book metadata. Implementations keep no state but their HTTP client.</summary>
    public interface IBookProvider
    {
        string Id { get; }
        ProviderDescriptor Descriptor { get; }
        /// <summary>Books for a title, and its author when known. Best first.</summary>
        Task<IReadOnlyList<BookCandidate>> SearchAsync(string title, string? author, CancellationToken ct);
        /// <summary>One book by its id at this provider, with every detail (description...).</summary>
        Task<BookCandidate?> GetAsync(string providerId, CancellationToken ct);
    }

    /// <summary>Where the scan and the manual actions get their book providers from.</summary>
    public interface IBookProviderSource
    {
        /// <summary>Enabled providers, preferred first.</summary>
        IReadOnlyList<IBookProvider> GetEnabled();
        IBookProvider? Get(string id);
    }

    /// <summary>The settings a book provider is built with.</summary>
    public sealed record BookProviderSettings(string ApiKey, string Language, string AudibleRegion);

    /// <summary>Base of the book providers: JSON over HTTP with a polite rate.</summary>
    public abstract class BookProviderBase : HttpJsonSource, IBookProvider
    {
        protected readonly BookProviderSettings Settings;

        protected BookProviderBase(HttpClient http, BookProviderSettings settings, ILogger logger) : base(http, settings.ApiKey, logger)
        {
            Settings = settings;
        }

        public abstract ProviderDescriptor Descriptor { get; }
        protected override string SourceName => Descriptor.Name;
        public abstract Task<IReadOnlyList<BookCandidate>> SearchAsync(string title, string? author, CancellationToken ct);
        public abstract Task<BookCandidate?> GetAsync(string providerId, CancellationToken ct);

        protected static string Q(string s) => Uri.EscapeDataString(s.Trim());

        private static readonly Regex Tags = new("<[^>]+>", RegexOptions.Compiled);

        /// <summary>Plain text from the HTML some providers send.</summary>
        protected static string? PlainText(string? html)
        {
            if (string.IsNullOrWhiteSpace(html)) return null;
            var s = Regex.Replace(html, @"<\s*(br|/p|/div|/li)\s*/?>", "\n", RegexOptions.IgnoreCase);
            s = Tags.Replace(s, string.Empty);
            s = System.Net.WebUtility.HtmlDecode(s);
            s = Regex.Replace(s, @"[ \t]+", " ");
            s = Regex.Replace(s, @"\n\s*\n+", "\n\n");
            return Blank(s);
        }

        protected static List<string> Strings(JsonElement e, string name)
        {
            if (!e.TryGetProperty(name, out var p) || p.ValueKind != JsonValueKind.Array) return new List<string>();
            return p.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!.Trim()).Where(x => x.Length > 0).Distinct().ToList();
        }

        protected static List<string> Names(JsonElement e, string name)
        {
            if (!e.TryGetProperty(name, out var p) || p.ValueKind != JsonValueKind.Array) return new List<string>();
            return p.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Object ? Str(x, "name") : x.ValueKind == JsonValueKind.String ? x.GetString() : null)
                .Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Trim()).Distinct().ToList();
        }

        /// <summary>ISO 639-1 code of the configured language ("es-ES" → "es").</summary>
        protected string Lang => (Settings.Language ?? "es").Split('-', '_')[0].Trim().ToLowerInvariant() is { Length: 2 } l ? l : "es";
    }

    /// <summary>The iTunes Search API: official, free and without a key. Audiobooks of the Apple Books store.</summary>
    public class ITunesBookProvider : BookProviderBase
    {
        public const string ProviderId = "itunes";
        public static readonly ProviderDescriptor Info = new()
        {
            Id = ProviderId,
            Name = "iTunes (Apple Books)",
            Website = "https://www.apple.com/apple-books/",
            KeyUrl = string.Empty,
            RequiresKey = false,
            SupportsImages = true,
            SupportsLanguage = true
        };

        public ITunesBookProvider(HttpClient http, BookProviderSettings settings, ILogger logger) : base(http, settings, logger) { }

        public override string Id => ProviderId;
        public override ProviderDescriptor Descriptor => Info;
        // Apple allows about 20 requests a minute
        protected override TimeSpan MinInterval => TimeSpan.FromMilliseconds(3100);

        private string Country => Lang switch
        {
            "es" or "gl" or "ca" or "eu" => "es",
            "en" => "us",
            "pt" => "pt",
            "ja" => "jp",
            "fr" or "de" or "it" or "ru" or "nl" or "pl" or "sv" => Lang,
            _ => "us"
        };

        public override async Task<IReadOnlyList<BookCandidate>> SearchAsync(string title, string? author, CancellationToken ct)
        {
            var term = string.IsNullOrWhiteSpace(author) ? title : $"{title} {author}";
            var list = await QueryAsync($"https://itunes.apple.com/search?term={Q(term)}&media=audiobook&entity=audiobook&country={Country}&limit=15", ct);
            if (list.Count == 0 && !string.IsNullOrWhiteSpace(author))
                list = await QueryAsync($"https://itunes.apple.com/search?term={Q(title)}&media=audiobook&entity=audiobook&country={Country}&limit=15", ct);
            return list;
        }

        public override async Task<BookCandidate?> GetAsync(string providerId, CancellationToken ct) =>
            (await QueryAsync($"https://itunes.apple.com/lookup?id={Q(providerId)}&entity=audiobook&country={Country}", ct)).FirstOrDefault();

        private async Task<List<BookCandidate>> QueryAsync(string url, CancellationToken ct)
        {
            using var doc = await GetJsonAsync(url, ct);
            var result = new List<BookCandidate>();
            if (doc == null || !doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array) return result;
            foreach (var r in results.EnumerateArray())
            {
                var id = r.TryGetProperty("collectionId", out var cid) && cid.ValueKind == JsonValueKind.Number ? cid.GetInt64().ToString() : null;
                var name = Str(r, "collectionName");
                if (id == null || string.IsNullOrWhiteSpace(name)) continue;
                var cover = Str(r, "artworkUrl100") ?? Str(r, "artworkUrl60");
                result.Add(new BookCandidate
                {
                    Provider = Id,
                    ProviderId = id,
                    Title = name.Trim(),
                    Authors = SplitAuthors(Str(r, "artistName")),
                    Year = YearOf(Str(r, "releaseDate")),
                    Genres = Blank(Str(r, "primaryGenreName")) is string g ? new List<string> { g } : new List<string>(),
                    Description = PlainText(Str(r, "description")),
                    CoverUrl = cover == null ? null : Regex.Replace(cover, @"/\d+x\d+bb\.", "/600x600bb."),
                    Language = Lang,
                    Link = Str(r, "collectionViewUrl")
                });
            }
            return result;
        }

        private static List<string> SplitAuthors(string? artist) =>
            string.IsNullOrWhiteSpace(artist) ? new List<string>()
                : Regex.Split(artist, @"\s*(?:,|&| y | and )\s*").Select(a => a.Trim()).Where(a => a.Length > 1).Distinct().ToList();
    }

    /// <summary>The Google Books API: free; the key is optional (a key raises the daily quota).</summary>
    public class GoogleBooksProvider : BookProviderBase
    {
        public const string ProviderId = "google";
        public static readonly ProviderDescriptor Info = new()
        {
            Id = ProviderId,
            Name = "Google Books",
            Website = "https://books.google.com",
            KeyUrl = "https://console.cloud.google.com/apis/library/books.googleapis.com",
            RequiresKey = false,
            SupportsImages = true,
            SupportsLanguage = true
        };

        public GoogleBooksProvider(HttpClient http, BookProviderSettings settings, ILogger logger) : base(http, settings, logger) { }

        public override string Id => ProviderId;
        public override ProviderDescriptor Descriptor => Info;
        protected override TimeSpan MinInterval => TimeSpan.FromMilliseconds(400);

        private string KeyParam => string.IsNullOrWhiteSpace(ApiKey) ? string.Empty : "&key=" + Q(ApiKey);

        public override async Task<IReadOnlyList<BookCandidate>> SearchAsync(string title, string? author, CancellationToken ct)
        {
            var q = string.IsNullOrWhiteSpace(author) ? $"intitle:{title}" : $"intitle:{title} inauthor:{author}";
            var list = await QueryAsync($"https://www.googleapis.com/books/v1/volumes?q={Q(q)}&langRestrict={Lang}&maxResults=15&printType=books{KeyParam}", ct);
            if (list.Count == 0)
                list = await QueryAsync($"https://www.googleapis.com/books/v1/volumes?q={Q(string.IsNullOrWhiteSpace(author) ? title : $"{title} {author}")}&maxResults=15&printType=books{KeyParam}", ct);
            return list;
        }

        public override async Task<BookCandidate?> GetAsync(string providerId, CancellationToken ct)
        {
            using var doc = await GetJsonAsync($"https://www.googleapis.com/books/v1/volumes/{Q(providerId)}?{KeyParam.TrimStart('&')}", ct);
            return doc == null ? null : Read(doc.RootElement);
        }

        private async Task<List<BookCandidate>> QueryAsync(string url, CancellationToken ct)
        {
            using var doc = await GetJsonAsync(url, ct);
            var result = new List<BookCandidate>();
            if (doc == null || !doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) return result;
            foreach (var item in items.EnumerateArray())
                if (Read(item) is { } c) result.Add(c);
            return result;
        }

        private BookCandidate? Read(JsonElement item)
        {
            var id = Str(item, "id");
            if (id == null || !item.TryGetProperty("volumeInfo", out var v)) return null;
            var title = Str(v, "title");
            if (string.IsNullOrWhiteSpace(title)) return null;
            string? isbn = null;
            if (v.TryGetProperty("industryIdentifiers", out var ids) && ids.ValueKind == JsonValueKind.Array)
            {
                var all = ids.EnumerateArray().Select(x => (Type: Str(x, "type"), Value: Str(x, "identifier"))).ToList();
                isbn = all.FirstOrDefault(x => x.Type == "ISBN_13").Value ?? all.FirstOrDefault(x => x.Type == "ISBN_10").Value;
            }
            string? cover = null;
            if (v.TryGetProperty("imageLinks", out var images))
                cover = Str(images, "large") ?? Str(images, "medium") ?? Str(images, "thumbnail") ?? Str(images, "smallThumbnail");
            if (cover != null)
                cover = cover.Replace("http://", "https://").Replace("&edge=curl", string.Empty);
            return new BookCandidate
            {
                Provider = Id,
                ProviderId = id,
                Title = title.Trim(),
                Subtitle = Blank(Str(v, "subtitle")),
                Authors = Strings(v, "authors"),
                Publisher = Blank(Str(v, "publisher")),
                Year = YearOf(Str(v, "publishedDate")),
                Language = Blank(Str(v, "language")),
                Genres = Strings(v, "categories").SelectMany(c => c.Split('/')).Select(c => c.Trim()).Where(c => c.Length > 0).Distinct().ToList(),
                Description = PlainText(Str(v, "description")),
                CoverUrl = cover,
                Rating = Dbl(v, "averageRating"),
                Isbn = isbn,
                Link = Str(v, "infoLink")
            };
        }
    }

    /// <summary>Open Library: free and open, without a key. Uneven data, good as a fallback.</summary>
    public class OpenLibraryProvider : BookProviderBase
    {
        public const string ProviderId = "openlibrary";
        public static readonly ProviderDescriptor Info = new()
        {
            Id = ProviderId,
            Name = "Open Library",
            Website = "https://openlibrary.org",
            KeyUrl = string.Empty,
            RequiresKey = false,
            SupportsImages = true,
            SupportsLanguage = true
        };

        private const string Fields = "key,title,subtitle,author_name,first_publish_year,isbn,cover_i,language,publisher,subject";

        public OpenLibraryProvider(HttpClient http, BookProviderSettings settings, ILogger logger) : base(http, settings, logger) { }

        public override string Id => ProviderId;
        public override ProviderDescriptor Descriptor => Info;
        protected override TimeSpan MinInterval => TimeSpan.FromMilliseconds(1000);

        private string Lang3 => Lang switch
        {
            "es" => "spa", "en" => "eng", "fr" => "fre", "de" => "ger", "it" => "ita", "pt" => "por", "ru" => "rus",
            "gl" => "glg", "ca" => "cat", "eu" => "baq", "nl" => "dut", "ja" => "jpn", "pl" => "pol", _ => "eng"
        };

        public override async Task<IReadOnlyList<BookCandidate>> SearchAsync(string title, string? author, CancellationToken ct)
        {
            var url = $"https://openlibrary.org/search.json?title={Q(title)}{(string.IsNullOrWhiteSpace(author) ? string.Empty : "&author=" + Q(author))}&fields={Fields}&limit=10&lang={Lang}";
            var list = await QueryAsync(url, ct);
            if (list.Count == 0 && !string.IsNullOrWhiteSpace(author))
                list = await QueryAsync($"https://openlibrary.org/search.json?q={Q(title + " " + author)}&fields={Fields}&limit=10&lang={Lang}", ct);
            return list;
        }

        public override async Task<BookCandidate?> GetAsync(string providerId, CancellationToken ct)
        {
            var key = providerId.StartsWith("/works/") ? providerId : "/works/" + providerId;
            var found = (await QueryAsync($"https://openlibrary.org/search.json?q={Q("key:" + key)}&fields={Fields}&limit=1&lang={Lang}", ct)).FirstOrDefault();
            if (found == null) return null;
            using var work = await GetJsonAsync($"https://openlibrary.org{key}.json", ct);
            if (work != null && work.RootElement.TryGetProperty("description", out var d))
                found.Description = PlainText(d.ValueKind == JsonValueKind.String ? d.GetString() : d.ValueKind == JsonValueKind.Object ? Str(d, "value") : null);
            return found;
        }

        protected override void Authorize(HttpRequestMessage request) =>
            request.Headers.UserAgent.ParseAdd("TelegramFileManager/1.0 (+https://github.com/mateof/TelegramFileManager)");

        private async Task<List<BookCandidate>> QueryAsync(string url, CancellationToken ct)
        {
            using var doc = await GetJsonAsync(url, ct);
            var result = new List<BookCandidate>();
            if (doc == null || !doc.RootElement.TryGetProperty("docs", out var docs) || docs.ValueKind != JsonValueKind.Array) return result;
            foreach (var d in docs.EnumerateArray())
            {
                var key = Str(d, "key");
                var title = Str(d, "title");
                if (key == null || string.IsNullOrWhiteSpace(title)) continue;
                var languages = Strings(d, "language");
                var isbns = Strings(d, "isbn");
                result.Add(new BookCandidate
                {
                    Provider = Id,
                    ProviderId = key.Replace("/works/", string.Empty),
                    Title = title.Trim(),
                    Subtitle = Blank(Str(d, "subtitle")),
                    Authors = Strings(d, "author_name"),
                    Year = Int(d, "first_publish_year"),
                    Publisher = Strings(d, "publisher").FirstOrDefault(),
                    Language = languages.Contains(Lang3) ? Lang : null,
                    Genres = Strings(d, "subject").Take(5).ToList(),
                    CoverUrl = Int(d, "cover_i") is int cover && cover > 0 ? $"https://covers.openlibrary.org/b/id/{cover}-L.jpg" : null,
                    Isbn = isbns.FirstOrDefault(i => i.Length == 13) ?? isbns.FirstOrDefault(),
                    Link = "https://openlibrary.org" + key
                });
            }
            return result;
        }
    }

    /// <summary>
    /// The Audible catalogue API of a region (audible.es, .com, .co.uk...). Not an
    /// official public API, though open and without a key (the one Audiobookshelf
    /// uses): best for narrators, series and runtime, and may break someday.
    /// </summary>
    public class AudibleProvider : BookProviderBase
    {
        public const string ProviderId = "audible";
        public static readonly ProviderDescriptor Info = new()
        {
            Id = ProviderId,
            Name = "Audible",
            Website = "https://www.audible.com",
            KeyUrl = string.Empty,
            RequiresKey = false,
            SupportsImages = true,
            SupportsLanguage = false
        };

        /// <summary>Region code → domain of its store.</summary>
        public static readonly IReadOnlyDictionary<string, string> Regions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["es"] = "es", ["us"] = "com", ["uk"] = "co.uk", ["de"] = "de", ["fr"] = "fr", ["it"] = "it",
            ["ca"] = "ca", ["au"] = "com.au", ["jp"] = "co.jp", ["in"] = "in"
        };

        private const string Groups = "contributors,media,product_attrs,product_desc,product_extended_attrs,series,category_ladders,rating";

        public AudibleProvider(HttpClient http, BookProviderSettings settings, ILogger logger) : base(http, settings, logger) { }

        public override string Id => ProviderId;
        public override ProviderDescriptor Descriptor => Info;
        protected override TimeSpan MinInterval => TimeSpan.FromMilliseconds(500);

        public static string NormalizeRegion(string? region) => region != null && Regions.ContainsKey(region.Trim()) ? region.Trim().ToLowerInvariant() : "es";
        private string Domain => Regions[NormalizeRegion(Settings.AudibleRegion)];
        public string Region => NormalizeRegion(Settings.AudibleRegion);

        public override async Task<IReadOnlyList<BookCandidate>> SearchAsync(string title, string? author, CancellationToken ct)
        {
            var url = $"https://api.audible.{Domain}/1.0/catalog/products?num_results=15&products_sort_by=Relevance&title={Q(title)}"
                      + (string.IsNullOrWhiteSpace(author) ? string.Empty : "&author=" + Q(author))
                      + $"&response_groups={Groups}&image_sizes=500,1024";
            var list = await QueryAsync(url, ct);
            if (list.Count == 0 && !string.IsNullOrWhiteSpace(author))
                list = await QueryAsync($"https://api.audible.{Domain}/1.0/catalog/products?num_results=15&products_sort_by=Relevance&keywords={Q(title + " " + author)}&response_groups={Groups}&image_sizes=500,1024", ct);
            return list;
        }

        public override async Task<BookCandidate?> GetAsync(string providerId, CancellationToken ct)
        {
            using var doc = await GetJsonAsync($"https://api.audible.{Domain}/1.0/catalog/products/{Q(providerId)}?response_groups={Groups}&image_sizes=500,1024", ct);
            return doc != null && doc.RootElement.TryGetProperty("product", out var p) ? Read(p) : null;
        }

        private async Task<List<BookCandidate>> QueryAsync(string url, CancellationToken ct)
        {
            using var doc = await GetJsonAsync(url, ct);
            var result = new List<BookCandidate>();
            if (doc == null || !doc.RootElement.TryGetProperty("products", out var products) || products.ValueKind != JsonValueKind.Array) return result;
            foreach (var p in products.EnumerateArray())
                if (Read(p) is { } c) result.Add(c);
            return result;
        }

        private BookCandidate? Read(JsonElement p)
        {
            var asin = Str(p, "asin");
            var title = Str(p, "title");
            if (asin == null || string.IsNullOrWhiteSpace(title)) return null;
            string? cover = null;
            if (p.TryGetProperty("product_images", out var images) && images.ValueKind == JsonValueKind.Object)
                cover = Str(images, "1024") ?? Str(images, "500");
            var series = new List<AudiobookSeriesRef>();
            if (p.TryGetProperty("series", out var s) && s.ValueKind == JsonValueKind.Array)
                foreach (var x in s.EnumerateArray())
                    if (Blank(Str(x, "title")) is string name)
                        series.Add(new AudiobookSeriesRef { Name = name, Sequence = Blank(Str(x, "sequence")) });
            var genres = new List<string>();
            if (p.TryGetProperty("category_ladders", out var ladders) && ladders.ValueKind == JsonValueKind.Array)
                foreach (var ladder in ladders.EnumerateArray())
                    if (ladder.TryGetProperty("ladder", out var steps) && steps.ValueKind == JsonValueKind.Array)
                        genres.AddRange(Names(ladder, "ladder"));
            double? rating = null;
            if (p.TryGetProperty("rating", out var r) && r.TryGetProperty("overall_distribution", out var od))
                rating = Dbl(od, "display_average_rating") ?? Dbl(od, "average_rating");
            var minutes = Int(p, "runtime_length_min");
            return new BookCandidate
            {
                Provider = Id,
                ProviderId = asin,
                Asin = asin,
                Title = title.Trim(),
                Subtitle = Blank(Str(p, "subtitle")),
                Authors = Names(p, "authors"),
                Narrators = Names(p, "narrators"),
                Series = series,
                Publisher = Blank(Str(p, "publisher_name")),
                Year = YearOf(Str(p, "release_date") ?? Str(p, "issue_date")),
                Language = LanguageCode(Str(p, "language")),
                Genres = genres.Distinct().Take(6).ToList(),
                Description = PlainText(Str(p, "publisher_summary") ?? Str(p, "merchandising_summary")),
                CoverUrl = cover,
                Rating = rating is > 0 ? rating : null,
                DurationMs = minutes is > 0 ? minutes.Value * 60_000L : null,
                Isbn = Blank(Str(p, "isbn")),
                Link = $"https://www.audible.{Domain}/pd/{asin}"
            };
        }

        private static string? LanguageCode(string? language) => language?.Trim().ToLowerInvariant() switch
        {
            null or "" => null,
            "spanish" or "español" or "castellano" => "es",
            "english" => "en",
            "german" => "de",
            "french" => "fr",
            "italian" => "it",
            "portuguese" => "pt",
            "japanese" => "ja",
            "catalan" => "ca",
            "galician" => "gl",
            var other => other.Length == 2 ? other : null
        };
    }

    /// <summary>
    /// Audnexus (api.audnex.us): free and open; the chapters of the Audible edition
    /// of a book, by its ASIN.
    /// </summary>
    public class AudnexusClient : HttpJsonSource
    {
        public AudnexusClient(HttpClient http, ILogger<AudnexusClient> logger) : base(http, string.Empty, logger) { }

        public override string Id => "audnexus";
        protected override string SourceName => "Audnexus";
        protected override TimeSpan MinInterval => TimeSpan.FromMilliseconds(400);

        /// <summary>Chapters and runtime of an Audible edition; null when unknown.</summary>
        public async Task<(List<AudiobookChapter> Chapters, long RuntimeMs)?> GetChaptersAsync(string asin, string region, CancellationToken ct)
        {
            using var doc = await GetJsonAsync($"https://api.audnex.us/books/{Uri.EscapeDataString(asin)}/chapters?region={Uri.EscapeDataString(region)}", ct);
            if (doc == null || !doc.RootElement.TryGetProperty("chapters", out var list) || list.ValueKind != JsonValueKind.Array) return null;
            var chapters = new List<AudiobookChapter>();
            foreach (var c in list.EnumerateArray())
            {
                var start = c.TryGetProperty("startOffsetMs", out var s) && s.TryGetInt64(out var sv) ? sv : 0;
                var length = c.TryGetProperty("lengthMs", out var l) && l.TryGetInt64(out var lv) ? lv : 0;
                chapters.Add(new AudiobookChapter { Title = Blank(Str(c, "title")) ?? $"Capítulo {chapters.Count + 1}", StartMs = start, EndMs = start + length });
            }
            var runtime = doc.RootElement.TryGetProperty("runtimeLengthMs", out var rt) && rt.TryGetInt64(out var rv) ? rv : chapters.LastOrDefault()?.EndMs ?? 0;
            return chapters.Count == 0 ? null : (chapters, runtime);
        }
    }

    /// <summary>
    /// Builds the book providers the user enabled, in priority order, with their
    /// searches cached in MongoDB for a week.
    /// </summary>
    public class BookProviderRegistry : IBookProviderSource
    {
        public static readonly IReadOnlyList<ProviderDescriptor> Known = new[] { ITunesBookProvider.Info, GoogleBooksProvider.Info, OpenLibraryProvider.Info, AudibleProvider.Info };
        /// <summary>Enabled out of the box: the official and open ones. Audible is opt-in.</summary>
        private static readonly HashSet<string> EnabledByDefault = new(StringComparer.OrdinalIgnoreCase) { ITunesBookProvider.ProviderId, GoogleBooksProvider.ProviderId, OpenLibraryProvider.ProviderId };
        private static readonly TimeSpan CacheTtl = TimeSpan.FromDays(7);

        private readonly IHttpClientFactory _httpFactory;
        private readonly ILibraryDbService _cache;
        private readonly ILoggerFactory _loggerFactory;
        private readonly ConcurrentDictionary<string, IBookProvider> _instances = new();

        public BookProviderRegistry(IHttpClientFactory httpFactory, ILibraryDbService cache, ILoggerFactory loggerFactory)
        {
            _httpFactory = httpFactory;
            _cache = cache;
            _loggerFactory = loggerFactory;
        }

        public static ProviderDescriptor? Describe(string id) => Known.FirstOrDefault(k => k.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

        /// <summary>One entry per known provider, in priority order.</summary>
        public static List<LibraryProviderConfig> EffectiveConfigs(GeneralConfig config)
        {
            var list = config.AudiobookProviders ?? new List<LibraryProviderConfig>();
            var result = new List<LibraryProviderConfig>();
            foreach (var known in Known)
            {
                var existing = list.FirstOrDefault(p => p.Id.Equals(known.Id, StringComparison.OrdinalIgnoreCase));
                result.Add(existing ?? new LibraryProviderConfig { Id = known.Id, Enabled = EnabledByDefault.Contains(known.Id), Priority = result.Count + 1 });
            }
            return result.OrderBy(p => p.Priority).ThenBy(p => p.Id).ToList();
        }

        public static BookProviderSettings SettingsFor(GeneralConfig config, LibraryProviderConfig pc) =>
            new(pc.ApiKey?.Trim() ?? string.Empty, string.IsNullOrWhiteSpace(config.AudiobookLanguage) ? "es" : config.AudiobookLanguage.Trim(), AudibleProvider.NormalizeRegion(config.AudibleRegion));

        public IReadOnlyList<IBookProvider> GetEnabled() => GetEnabled(null);

        public IReadOnlyList<IBookProvider> GetEnabled(GeneralConfig? config)
        {
            config ??= GeneralConfigStatic.config;
            var result = new List<IBookProvider>();
            foreach (var pc in EffectiveConfigs(config))
            {
                if (!pc.Enabled || Describe(pc.Id) == null) continue;
                var settings = SettingsFor(config, pc);
                var key = $"{pc.Id}|{settings}";
                result.Add(_instances.GetOrAdd(key, _ => new CachedBookProvider(Create(pc.Id, settings), _cache, $"{settings.Language}|{settings.AudibleRegion}")));
            }
            return result;
        }

        public IBookProvider? Get(string id) => GetEnabled().FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

        private IBookProvider Create(string id, BookProviderSettings settings)
        {
            var http = _httpFactory.CreateClient("books");
            var logger = _loggerFactory.CreateLogger("Audiobooks." + id);
            return id switch
            {
                ITunesBookProvider.ProviderId => new ITunesBookProvider(http, settings, logger),
                GoogleBooksProvider.ProviderId => new GoogleBooksProvider(http, settings, logger),
                OpenLibraryProvider.ProviderId => new OpenLibraryProvider(http, settings, logger),
                AudibleProvider.ProviderId => new AudibleProvider(http, settings, logger),
                _ => throw new ArgumentException($"Unknown book provider '{id}'")
            };
        }

        /// <summary>Searches remembered for a week, so rescans and corrections do not repeat them.</summary>
        private sealed class CachedBookProvider : IBookProvider
        {
            private readonly IBookProvider _inner;
            private readonly ILibraryDbService _cache;
            private readonly string _scope;

            public CachedBookProvider(IBookProvider inner, ILibraryDbService cache, string scope)
            {
                _inner = inner;
                _cache = cache;
                _scope = scope;
            }

            public string Id => _inner.Id;
            public ProviderDescriptor Descriptor => _inner.Descriptor;

            public async Task<IReadOnlyList<BookCandidate>> SearchAsync(string title, string? author, CancellationToken ct)
            {
                var key = $"book:{Id}:{_scope}:search:{title.ToLowerInvariant()}|{author?.ToLowerInvariant()}";
                var cached = await _cache.GetCached(key);
                if (cached != null)
                    return JsonSerializer.Deserialize<List<BookCandidate>>(cached) ?? new List<BookCandidate>();
                var result = await _inner.SearchAsync(title, author, ct);
                await _cache.SetCached(key, JsonSerializer.Serialize(result), CacheTtl);
                return result;
            }

            public Task<BookCandidate?> GetAsync(string providerId, CancellationToken ct) => _inner.GetAsync(providerId, ct);
        }
    }
}
