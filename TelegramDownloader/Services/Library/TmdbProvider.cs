using System.Text.Json;
using TelegramDownloader.Models.Library;

namespace TelegramDownloader.Services.Library
{
    /// <summary>
    /// The Movie Database (api.themoviedb.org v3). Accepts either a v3 API key
    /// or a v4 read access token (a long JWT, sent as a bearer token).
    /// </summary>
    public class TmdbProvider : HttpMetadataProviderBase, IMetadataExtrasProvider
    {
        public const string ProviderId = "tmdb";
        public const string ImageBase = "https://image.tmdb.org/t/p/original";

        public static readonly ProviderDescriptor Info = new()
        {
            Id = ProviderId,
            Name = "TMDB (The Movie Database)",
            Website = "https://www.themoviedb.org",
            KeyUrl = "https://www.themoviedb.org/settings/api",
            RequiresKey = true,
            SupportsEpisodes = true,
            SupportsImages = true,
            SupportsLanguage = true
        };

        private readonly string _language;
        private readonly bool _bearer;

        public TmdbProvider(HttpClient http, string apiKey, string language, ILogger logger) : base(http, apiKey, logger)
        {
            _language = string.IsNullOrWhiteSpace(language) ? "en-US" : language.Trim();
            _bearer = apiKey.StartsWith("ey", StringComparison.Ordinal) && apiKey.Length > 60;
            if (Http.BaseAddress == null)
                Http.BaseAddress = new Uri("https://api.themoviedb.org/3/");
        }

        public override string Id => ProviderId;
        public override ProviderDescriptor Descriptor => Info;
        // 25 requests per second; TMDB documents a limit of around 40
        protected override TimeSpan MinInterval => TimeSpan.FromMilliseconds(40);

        protected override void Authorize(HttpRequestMessage request)
        {
            if (_bearer)
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", ApiKey);
        }

        private string Url(string path, params (string key, string? value)[] query)
        {
            var parts = new List<string>();
            if (!_bearer) parts.Add($"api_key={Uri.EscapeDataString(ApiKey)}");
            foreach (var (key, value) in query)
                if (!string.IsNullOrEmpty(value))
                    parts.Add($"{key}={Uri.EscapeDataString(value)}");
            return parts.Count == 0 ? path : $"{path}?{string.Join("&", parts)}";
        }

        public override async Task<IReadOnlyList<ProviderCandidate>> SearchAsync(string kind, string query, int? year, CancellationToken ct)
        {
            var isMovie = kind == LibraryKind.Movie;
            var url = Url(isMovie ? "search/movie" : "search/tv",
                ("query", query),
                ("language", _language),
                ("include_adult", "false"),
                (isMovie ? "year" : "first_air_date_year", year?.ToString()));
            using var doc = await GetJsonAsync(url, ct);
            var list = new List<ProviderCandidate>();
            if (doc == null || !doc.RootElement.TryGetProperty("results", out var results)) return list;
            foreach (var r in results.EnumerateArray())
                list.Add(ToCandidate(r, kind));
            // Without a year TMDB returns everything with the words; a second pass
            // with the year is the cheapest way to disambiguate remakes.
            return list;
        }

        private static ProviderCandidate ToCandidate(JsonElement r, string kind)
        {
            var isMovie = kind == LibraryKind.Movie;
            var poster = Str(r, "poster_path");
            return new ProviderCandidate
            {
                Provider = ProviderId,
                ProviderId = Int(r, "id")?.ToString() ?? string.Empty,
                Kind = kind,
                Title = Str(r, isMovie ? "title" : "name") ?? string.Empty,
                OriginalTitle = Str(r, isMovie ? "original_title" : "original_name"),
                Year = YearOf(Str(r, isMovie ? "release_date" : "first_air_date")),
                Overview = Blank(Str(r, "overview")),
                PosterUrl = poster == null ? null : ImageBase + poster,
                Popularity = Dbl(r, "popularity") ?? 0
            };
        }

        public override async Task<LibraryItem?> GetItemAsync(string kind, string providerId, CancellationToken ct)
        {
            var isMovie = kind == LibraryKind.Movie;
            var path = (isMovie ? "movie/" : "tv/") + providerId;
            // One request brings the extras too: cast and crew, trailers, age ratings, recommendations
            var append = isMovie
                ? "external_ids,credits,videos,release_dates,recommendations"
                : "external_ids,aggregate_credits,videos,content_ratings,recommendations";
            using var doc = await GetJsonAsync(Url(path, ("language", _language), ("append_to_response", append),
                ("include_video_language", VideoLanguages)), ct);
            if (doc == null) return null;
            var root = doc.RootElement;

            var item = new LibraryItem
            {
                Kind = kind,
                Provider = ProviderId,
                ProviderId = providerId,
                Title = Str(root, isMovie ? "title" : "name") ?? string.Empty,
                OriginalTitle = Blank(Str(root, isMovie ? "original_title" : "original_name")),
                Year = YearOf(Str(root, isMovie ? "release_date" : "first_air_date")),
                Overview = Blank(Str(root, "overview")),
                Tagline = Blank(Str(root, "tagline")),
                Status = Blank(Str(root, "status")),
                Rating = Dbl(root, "vote_average") is double v && v > 0 ? Math.Round(v, 1) : null,
                VoteCount = Int(root, "vote_count"),
                PosterUrl = Str(root, "poster_path") is string p ? ImageBase + p : null,
                BackdropUrl = Str(root, "backdrop_path") is string b ? ImageBase + b : null,
                MetadataFetchedAt = DateTime.UtcNow
            };
            item.ExternalIds["tmdb"] = providerId;
            if (root.TryGetProperty("genres", out var genres))
                foreach (var g in genres.EnumerateArray())
                    if (Str(g, "name") is string name) item.Genres.Add(name);

            if (isMovie)
            {
                item.Runtime = Int(root, "runtime") is int rt && rt > 0 ? rt : null;
            }
            else
            {
                if (root.TryGetProperty("episode_run_time", out var runTimes) && runTimes.ValueKind == JsonValueKind.Array)
                    foreach (var r in runTimes.EnumerateArray())
                        if (r.TryGetInt32(out var rt) && rt > 0) { item.Runtime = rt; break; }
                if (root.TryGetProperty("seasons", out var seasons))
                    foreach (var s in seasons.EnumerateArray())
                    {
                        var number = Int(s, "season_number") ?? -1;
                        if (number < 0) continue;
                        item.Seasons.Add(new LibrarySeason
                        {
                            Number = number,
                            Name = Blank(Str(s, "name")),
                            Overview = Blank(Str(s, "overview")),
                            PosterUrl = Str(s, "poster_path") is string sp ? ImageBase + sp : null,
                            EpisodeCount = Int(s, "episode_count"),
                            AirDate = DateOf(Str(s, "air_date"))
                        });
                    }
            }

            var externalIds = root.TryGetProperty("external_ids", out var ext) ? ext : root;
            if (Blank(Str(externalIds, "imdb_id")) is string imdb) item.ExternalIds["imdb"] = imdb;
            else if (Blank(Str(root, "imdb_id")) is string imdb2) item.ExternalIds["imdb"] = imdb2;
            if (Int(externalIds, "tvdb_id") is int tvdb) item.ExternalIds["tvdb"] = tvdb.ToString();

            ReadExtras(root, item, isMovie);

            // Texts missing in the configured language: fall back to English
            if (item.Overview == null && !_language.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            {
                using var en = await GetJsonAsync(Url(path, ("language", "en-US")), ct);
                if (en != null)
                {
                    item.Overview = Blank(Str(en.RootElement, "overview"));
                    item.Tagline ??= Blank(Str(en.RootElement, "tagline"));
                }
            }

            item.SortTitle = MediaNameParser.SortTitle(item.Title);
            return item;
        }

        public override async Task<IReadOnlyList<LibraryEpisode>> GetSeasonAsync(string providerId, int season, CancellationToken ct)
        {
            using var doc = await GetJsonAsync(Url($"tv/{providerId}/season/{season}", ("language", _language)), ct);
            var list = new List<LibraryEpisode>();
            if (doc == null || !doc.RootElement.TryGetProperty("episodes", out var episodes)) return list;
            foreach (var e in episodes.EnumerateArray())
            {
                list.Add(new LibraryEpisode
                {
                    Season = Int(e, "season_number") ?? season,
                    Number = Int(e, "episode_number") ?? 0,
                    Title = Blank(Str(e, "name")),
                    Overview = Blank(Str(e, "overview")),
                    StillUrl = Str(e, "still_path") is string s ? ImageBase + s : null,
                    AirDate = DateOf(Str(e, "air_date")),
                    Runtime = Int(e, "runtime") is int rt && rt > 0 ? rt : null,
                    Rating = Dbl(e, "vote_average") is double v && v > 0 ? Math.Round(v, 1) : null
                });
            }
            return list;
        }

        public override async Task<ProviderCandidate?> FindByImdbAsync(string imdbId, string? kind, CancellationToken ct)
        {
            using var doc = await GetJsonAsync(Url($"find/{imdbId}", ("external_source", "imdb_id"), ("language", _language)), ct);
            if (doc == null) return null;
            var root = doc.RootElement;
            if (kind != LibraryKind.Series && root.TryGetProperty("movie_results", out var movies) && movies.GetArrayLength() > 0)
                return ToCandidate(movies[0], LibraryKind.Movie);
            if (kind != LibraryKind.Movie && root.TryGetProperty("tv_results", out var tv) && tv.GetArrayLength() > 0)
                return ToCandidate(tv[0], LibraryKind.Series);
            return null;
        }

        public override async Task EnrichAsync(LibraryItem item, CancellationToken ct)
        {
            if (item.Provider == ProviderId) return;
            if (item.PosterUrl != null && item.BackdropUrl != null && item.Overview != null && item.ExternalIds.ContainsKey("tmdb")
                && item.ExtrasVersion >= LibraryExtras.Version) return;

            string? tmdbId = item.ExternalIds.GetValueOrDefault("tmdb");
            if (tmdbId == null)
            {
                var imdb = item.ImdbId;
                if (imdb == null) return;
                var candidate = await FindByImdbAsync(imdb, item.Kind, ct);
                if (candidate == null) return;
                tmdbId = candidate.ProviderId;
            }
            var full = await GetItemAsync(item.Kind, tmdbId, ct);
            if (full == null) return;

            item.ExternalIds.TryAdd("tmdb", tmdbId);
            CopyExtras(full, item);
            item.PosterUrl ??= full.PosterUrl;
            item.BackdropUrl ??= full.BackdropUrl;
            item.Overview ??= full.Overview;
            item.Tagline ??= full.Tagline;
            item.OriginalTitle ??= full.OriginalTitle;
            item.Runtime ??= full.Runtime;
            item.Year ??= full.Year;
            if (item.Genres.Count == 0) item.Genres = full.Genres;
            if (item.Seasons.Count == 0) item.Seasons = full.Seasons;
            foreach (var s in item.Seasons)
                s.PosterUrl ??= full.Seasons.FirstOrDefault(x => x.Number == s.Number)?.PosterUrl;
        }

        #region Extras

        /// <summary>
        /// Languages of the trailers kept: the one of the library and those of
        /// the apps (Galician, Spanish, English), plus the ones without a language.
        /// </summary>
        private string VideoLanguages =>
            string.Join(",", new[] { _language.Split('-')[0].ToLowerInvariant(), "gl", "es", "en" }.Distinct().Append("null"));

        /// <summary>Copies the extras of <paramref name="from"/> (fetched from TMDB) to <paramref name="to"/>.</summary>
        public static void CopyExtras(LibraryItem from, LibraryItem to)
        {
            to.Credits = from.Credits;
            to.Videos = from.Videos;
            to.Collection = from.Collection;
            to.Recommendations = from.Recommendations;
            to.Certifications = from.Certifications;
            to.ExtrasVersion = from.ExtrasVersion;
        }

        private static void ReadExtras(JsonElement root, LibraryItem item, bool isMovie)
        {
            item.Credits = ReadCredits(root, isMovie);
            item.Videos = ReadVideos(root);
            item.Certifications = ReadCertifications(root, isMovie);
            if (root.TryGetProperty("recommendations", out var recs) && recs.TryGetProperty("results", out var recResults))
                item.Recommendations = recResults.EnumerateArray().Select(r => Int(r, "id")?.ToString()).OfType<string>().Take(20).ToList();
            if (isMovie && root.TryGetProperty("belongs_to_collection", out var col) && col.ValueKind == JsonValueKind.Object && Int(col, "id") is int colId)
                item.Collection = new LibraryCollectionRef
                {
                    Id = colId.ToString(),
                    Name = Str(col, "name") ?? string.Empty,
                    PosterUrl = Str(col, "poster_path") is string cp ? ImageBase + cp : null,
                    BackdropUrl = Str(col, "backdrop_path") is string cb ? ImageBase + cb : null
                };
            item.ExtrasVersion = LibraryExtras.Version;
        }

        private static string? Profile(JsonElement e) => Str(e, "profile_path") is string p ? ImageBase + p : null;

        private static List<LibraryCredit> ReadCredits(JsonElement root, bool isMovie)
        {
            var list = new List<LibraryCredit>();
            if (root.TryGetProperty(isMovie ? "credits" : "aggregate_credits", out var credits))
            {
                if (credits.TryGetProperty("cast", out var cast))
                    foreach (var c in cast.EnumerateArray().OrderBy(c => Int(c, "order") ?? int.MaxValue).Take(LibraryExtras.MaxCast))
                    {
                        if (Int(c, "id") is not int id) continue;
                        string? character = Blank(Str(c, "character"));
                        int? episodes = null;
                        if (c.TryGetProperty("roles", out var roles) && roles.ValueKind == JsonValueKind.Array)
                        {
                            // A series: every character the actor played, the main one first
                            var names = roles.EnumerateArray()
                                .OrderByDescending(r => Int(r, "episode_count") ?? 0)
                                .Select(r => Blank(Str(r, "character"))).OfType<string>().Distinct().Take(3).ToList();
                            character = names.Count > 0 ? string.Join(" / ", names) : null;
                            episodes = Int(c, "total_episode_count");
                        }
                        list.Add(new LibraryCredit
                        {
                            PersonId = id.ToString(),
                            Name = Str(c, "name") ?? string.Empty,
                            Role = LibraryCreditRole.Actor,
                            Character = character,
                            ProfileUrl = Profile(c),
                            Order = list.Count,
                            EpisodeCount = episodes
                        });
                    }
                if (isMovie && credits.TryGetProperty("crew", out var crew))
                {
                    AddCrew(list, crew.EnumerateArray().Where(c => Str(c, "job") == "Director"), LibraryCreditRole.Director, 4);
                    AddCrew(list, crew.EnumerateArray().Where(c => Str(c, "department") == "Writing"), LibraryCreditRole.Writer, 6);
                }
            }
            if (!isMovie && root.TryGetProperty("created_by", out var creators))
                AddCrew(list, creators.EnumerateArray(), LibraryCreditRole.Creator, 6);
            return list;
        }

        /// <summary>One credit per person and role, with every job they had (<c>Screenplay, Novel</c>).</summary>
        private static void AddCrew(List<LibraryCredit> list, IEnumerable<JsonElement> people, string role, int max)
        {
            int order = 0;
            foreach (var group in people.Where(p => Int(p, "id") != null).GroupBy(p => Int(p, "id")!.Value).Take(max))
            {
                var first = group.First();
                var jobs = group.Select(p => Blank(Str(p, "job"))).OfType<string>().Distinct().ToList();
                list.Add(new LibraryCredit
                {
                    PersonId = group.Key.ToString(),
                    Name = Str(first, "name") ?? string.Empty,
                    Role = role,
                    Job = jobs.Count > 0 ? string.Join(", ", jobs) : null,
                    ProfileUrl = Profile(first),
                    Order = order++
                });
            }
        }

        private static List<LibraryVideo> ReadVideos(JsonElement root)
        {
            var list = new List<LibraryVideo>();
            if (!root.TryGetProperty("videos", out var videos) || !videos.TryGetProperty("results", out var results))
                return list;
            foreach (var v in results.EnumerateArray())
            {
                var site = Str(v, "site");
                var type = Str(v, "type");
                var key = Blank(Str(v, "key"));
                if (key == null || site is not ("YouTube" or "Vimeo") || type is not ("Trailer" or "Teaser"))
                    continue;
                list.Add(new LibraryVideo
                {
                    Key = key,
                    Site = site,
                    Name = Blank(Str(v, "name")),
                    Type = type,
                    Language = Blank(Str(v, "iso_639_1"))?.ToLowerInvariant(),
                    Country = Blank(Str(v, "iso_3166_1"))?.ToUpperInvariant(),
                    Official = v.TryGetProperty("official", out var o) && o.ValueKind == JsonValueKind.True,
                    PublishedAt = DateOf(Str(v, "published_at"))
                });
            }
            return list.Take(30).ToList();
        }

        private static Dictionary<string, string> ReadCertifications(JsonElement root, bool isMovie)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!root.TryGetProperty(isMovie ? "release_dates" : "content_ratings", out var ratings) || !ratings.TryGetProperty("results", out var results))
                return map;
            foreach (var r in results.EnumerateArray())
            {
                var country = Blank(Str(r, "iso_3166_1"))?.ToUpperInvariant();
                if (country == null) continue;
                string? rating = null;
                if (isMovie && r.TryGetProperty("release_dates", out var dates))
                {
                    // The theatrical release (type 3) decides; else any release that has one
                    var all = dates.EnumerateArray().Where(d => Blank(Str(d, "certification")) != null).ToList();
                    if (all.Count > 0)
                    {
                        var theatrical = all.Where(d => Int(d, "type") == 3).ToList();
                        rating = Blank(Str(theatrical.Count > 0 ? theatrical[0] : all[0], "certification"));
                    }
                }
                else if (!isMovie)
                {
                    rating = Blank(Str(r, "rating"));
                }
                if (rating != null) map[country] = rating;
            }
            return map;
        }

        public async Task<LibraryPersonDetails?> GetPersonAsync(string personId, CancellationToken ct)
        {
            using var doc = await GetJsonAsync(Url($"person/{personId}", ("language", _language)), ct);
            if (doc == null) return null;
            var root = doc.RootElement;
            var person = new LibraryPersonDetails
            {
                Id = personId,
                Name = Str(root, "name") ?? string.Empty,
                Biography = Blank(Str(root, "biography")),
                Birthday = DateOf(Str(root, "birthday")),
                Deathday = DateOf(Str(root, "deathday")),
                PlaceOfBirth = Blank(Str(root, "place_of_birth")),
                KnownForDepartment = Blank(Str(root, "known_for_department")),
                ProfileUrl = Profile(root)
            };
            // Few biographies are translated: fall back to English
            if (person.Biography == null && !_language.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            {
                using var en = await GetJsonAsync(Url($"person/{personId}", ("language", "en-US")), ct);
                if (en != null) person.Biography = Blank(Str(en.RootElement, "biography"));
            }
            return person;
        }

        public async Task<LibraryCollectionDetails?> GetCollectionAsync(string collectionId, CancellationToken ct)
        {
            using var doc = await GetJsonAsync(Url($"collection/{collectionId}", ("language", _language)), ct);
            if (doc == null) return null;
            var root = doc.RootElement;
            var collection = new LibraryCollectionDetails
            {
                Id = collectionId,
                Name = Str(root, "name") ?? string.Empty,
                Overview = Blank(Str(root, "overview")),
                PosterUrl = Str(root, "poster_path") is string p ? ImageBase + p : null,
                BackdropUrl = Str(root, "backdrop_path") is string b ? ImageBase + b : null
            };
            if (root.TryGetProperty("parts", out var parts))
                foreach (var part in parts.EnumerateArray())
                {
                    if (Int(part, "id") is not int id) continue;
                    collection.Parts.Add(new LibraryCollectionPart
                    {
                        Id = id.ToString(),
                        Title = Str(part, "title") ?? string.Empty,
                        Overview = Blank(Str(part, "overview")),
                        ReleaseDate = DateOf(Str(part, "release_date")),
                        PosterUrl = Str(part, "poster_path") is string pp ? ImageBase + pp : null
                    });
                }
            // In release order; the announced ones (no date) last
            collection.Parts = collection.Parts.OrderBy(x => x.ReleaseDate ?? DateTime.MaxValue).ToList();
            return collection;
        }

        #endregion
    }
}
