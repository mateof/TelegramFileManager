using TelegramDownloader.Models.Library;
using TelegramDownloader.Services;
using TelegramDownloader.Services.Library;

namespace TelegramDownloader.Models.Api
{
    /// <summary>Playback progress of one file.</summary>
    public class ApiWatchStateDto
    {
        public long ChannelId { get; set; }
        public string FileId { get; set; } = string.Empty;
        public string? FileName { get; set; }
        public string? ItemId { get; set; }
        public int? Season { get; set; }
        public int? Episode { get; set; }
        public long PositionMs { get; set; }
        public long DurationMs { get; set; }
        /// <summary>0-1 fraction of the duration already played.</summary>
        public double Progress { get; set; }
        public bool Completed { get; set; }
        public int PlayCount { get; set; }
        public DateTime FirstPlayedAt { get; set; }
        public DateTime LastPlayedAt { get; set; }

        public static ApiWatchStateDto From(WatchState w) => new()
        {
            ChannelId = w.ChannelId,
            FileId = w.FileId,
            FileName = w.FileName,
            ItemId = w.ItemId,
            Season = w.Season,
            Episode = w.Episode,
            PositionMs = w.PositionMs,
            DurationMs = w.DurationMs,
            Progress = Math.Round(w.Progress, 4),
            Completed = w.Completed,
            PlayCount = w.PlayCount,
            FirstPlayedAt = w.FirstPlayedAt,
            LastPlayedAt = w.LastPlayedAt
        };
    }

    /// <summary>Watch state of a whole item (a movie or a series).</summary>
    public class ApiWatchSummaryDto
    {
        /// <summary>Movie: watched. Series: every available episode watched.</summary>
        public bool Completed { get; set; }
        public bool InProgress { get; set; }
        /// <summary>Position of the most recently played file, when in progress.</summary>
        public long PositionMs { get; set; }
        public long DurationMs { get; set; }
        public double Progress { get; set; }
        public int EpisodesTotal { get; set; }
        public int EpisodesWatched { get; set; }
        public DateTime? LastPlayedAt { get; set; }
    }

    public class ApiParsedNameDto
    {
        public string Title { get; set; } = string.Empty;
        public int? Year { get; set; }
        public int? Season { get; set; }
        public int? Episode { get; set; }
        public bool IsSeries { get; set; }
        public string Source { get; set; } = "file";

        public static ApiParsedNameDto From(ParsedName p) => new()
        {
            Title = p.Title, Year = p.Year, Season = p.Season, Episode = p.Episode, IsSeries = p.IsSeries, Source = p.Source
        };
    }

    /// <summary>A channel video file as seen by the library.</summary>
    public class ApiLibraryFileDto
    {
        public long ChannelId { get; set; }
        public string FileId { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string FolderPath { get; set; } = "/";
        public long Size { get; set; }
        public string SizeText { get; set; } = "0 B";
        /// <summary><c>matched</c>, <c>review</c>, <c>unmatched</c> or <c>ignored</c>.</summary>
        public string Status { get; set; } = LibraryFileStatus.Unmatched;
        public double Confidence { get; set; }
        /// <summary><c>auto</c> or <c>manual</c>.</summary>
        public string MatchSource { get; set; } = LibraryMatchSource.Auto;
        public bool Locked { get; set; }
        public ApiParsedNameDto Parsed { get; set; } = new();
        public string? ItemId { get; set; }
        public string? Kind { get; set; }
        public int? Season { get; set; }
        public int? Episode { get; set; }
        /// <summary>The regular file DTO, with its stream and download URLs.</summary>
        public ApiFileDto File { get; set; } = new();
        public ApiWatchStateDto? Watch { get; set; }
        /// <summary>The item the file belongs to. Present in flat lists (continue, review).</summary>
        public ApiLibraryItemDto? Item { get; set; }
        public DateTime ScannedAt { get; set; }
        public string? Error { get; set; }

        public static ApiLibraryFileDto From(LibraryFile f, string baseUrl, WatchState? watch = null, ApiLibraryItemDto? item = null)
        {
            var bson = new BsonFileManagerModel
            {
                Id = f.FileId,
                Name = f.FileName,
                FilterPath = f.FolderPath,
                IsFile = true,
                Size = f.Size,
                Type = f.Type,
                MessageId = f.MessageId,
                isSplit = f.IsSplit,
                DateCreated = f.FileDate,
                DateModified = f.FileDate
            };
            return new ApiLibraryFileDto
            {
                ChannelId = f.ChannelId,
                FileId = f.FileId,
                FileName = f.FileName,
                FolderPath = f.FolderPath,
                Size = f.Size,
                SizeText = HelperService.SizeSuffix(f.Size),
                Status = f.Status,
                Confidence = Math.Round(f.Confidence, 3),
                MatchSource = f.MatchSource,
                Locked = f.Locked,
                Parsed = ApiParsedNameDto.From(f.Parsed),
                ItemId = f.ItemId,
                Kind = f.Kind,
                Season = f.Season,
                Episode = f.Episode,
                File = ApiFileDto.FromBson(bson, f.ChannelId.ToString(), baseUrl),
                Watch = watch == null ? null : ApiWatchStateDto.From(watch),
                Item = item,
                ScannedAt = f.ScannedAt,
                Error = f.Error
            };
        }
    }

    /// <summary>A movie or a series of the library.</summary>
    public class ApiLibraryItemDto
    {
        public string Id { get; set; } = string.Empty;
        /// <summary><c>movie</c> or <c>series</c>.</summary>
        public string Kind { get; set; } = LibraryKind.Movie;
        /// <summary>
        /// A documentary (its genre, or the rule of its folder or topic): it is
        /// in the <c>documentary</c> section, not in the movies or the series.
        /// </summary>
        public bool IsDocumentary { get; set; }
        public string Title { get; set; } = string.Empty;
        public string? OriginalTitle { get; set; }
        public int? Year { get; set; }
        public string? Overview { get; set; }
        public List<string> Genres { get; set; } = new();
        public double? Rating { get; set; }
        public int? VoteCount { get; set; }
        /// <summary>Minutes.</summary>
        public int? Runtime { get; set; }
        /// <summary>Absolute URL served by this server (cached copy of the provider image).</summary>
        public string? PosterUrl { get; set; }
        public string? BackdropUrl { get; set; }
        public string Provider { get; set; } = string.Empty;
        public string ProviderId { get; set; } = string.Empty;
        public string? ImdbId { get; set; }
        public Dictionary<string, string> ExternalIds { get; set; } = new();
        public bool Locked { get; set; }
        public int FileCount { get; set; }
        public List<long> ChannelIds { get; set; } = new();
        public int SeasonCount { get; set; }
        public DateTime AddedAt { get; set; }
        public ApiWatchSummaryDto Watch { get; set; } = new();

        public static ApiLibraryItemDto From(LibraryItem item, string baseUrl, ApiWatchSummaryDto? watch = null)
        {
            var dto = new ApiLibraryItemDto();
            Fill(dto, item, baseUrl, watch);
            return dto;
        }

        protected static void Fill(ApiLibraryItemDto dto, LibraryItem item, string baseUrl, ApiWatchSummaryDto? watch)
        {
            dto.Id = item.Id;
            dto.Kind = item.Kind;
            dto.IsDocumentary = item.IsDocumentary;
            dto.Title = item.Title;
            dto.OriginalTitle = item.OriginalTitle;
            dto.Year = item.Year;
            dto.Overview = item.Overview;
            dto.Genres = item.Genres;
            dto.Rating = item.Rating;
            dto.VoteCount = item.VoteCount;
            dto.Runtime = item.Runtime;
            dto.PosterUrl = LibraryImageService.ProxyUrl(baseUrl, item.PosterUrl, "w342");
            dto.BackdropUrl = LibraryImageService.ProxyUrl(baseUrl, item.BackdropUrl, "w1280");
            dto.Provider = item.Provider;
            dto.ProviderId = item.ProviderId;
            dto.ImdbId = item.ImdbId;
            dto.ExternalIds = item.ExternalIds;
            dto.Locked = item.Locked;
            dto.FileCount = item.FileCount;
            dto.ChannelIds = item.ChannelIds;
            dto.SeasonCount = item.Seasons.Count(s => s.Number > 0);
            dto.AddedAt = item.CreatedAt;
            dto.Watch = watch ?? new ApiWatchSummaryDto();
        }
    }

    public class ApiLibraryItemDetailDto : ApiLibraryItemDto
    {
        public string? Tagline { get; set; }
        public string? Status { get; set; }
        /// <summary>Movies: the files (versions) of the movie.</summary>
        public List<ApiLibraryFileDto> Files { get; set; } = new();
        /// <summary>Series: seasons that have at least one file, with their episodes.</summary>
        public List<ApiLibrarySeasonDto> Seasons { get; set; } = new();
        /// <summary>Series: the episode to play next (the one in progress, or the first unwatched).</summary>
        public ApiLibraryEpisodeDto? NextUp { get; set; }
        /// <summary>The file to resume, when something is in progress.</summary>
        public ApiLibraryFileDto? Resume { get; set; }

        /// <summary>Main cast, in billing order. Empty when the provider has none (TMDB only).</summary>
        public List<ApiLibraryCreditDto> Cast { get; set; } = new();
        /// <summary>Directors and writers (movies) or creators (series).</summary>
        public List<ApiLibraryCreditDto> Crew { get; set; } = new();
        /// <summary>Trailers and teasers in every language kept; the client picks one for its language.</summary>
        public List<ApiLibraryVideoDto> Videos { get; set; } = new();
        /// <summary>Movies: the collection (saga) it belongs to.</summary>
        public ApiLibraryCollectionRefDto? Collection { get; set; }
        /// <summary>Titles of this library TMDB recommends for this one.</summary>
        public List<ApiLibraryItemDto> Recommendations { get; set; } = new();
        /// <summary>Age rating in the country of the library language (else the US one).</summary>
        public string? Certification { get; set; }
        /// <summary>Country of <see cref="Certification"/> (ISO 3166-1).</summary>
        public string? CertificationCountry { get; set; }
        /// <summary>Minimum age used for users with an age limit (null: unknown, they do not see it).</summary>
        public int? Age { get; set; }
        /// <summary>The age set by hand by the administrator, if any.</summary>
        public int? AgeOverride { get; set; }
        /// <summary>The manual lists of the user that have it ("Mi lista" is <c>{user}:watchlist</c>).</summary>
        public List<string> InLists { get; set; } = new();
        /// <summary>It is in "Mi lista" of the user.</summary>
        public bool InWatchlist { get; set; }
        /// <summary>Series: aired seasons with no file at all.</summary>
        public List<ApiLibraryMissingSeasonDto> MissingSeasons { get; set; } = new();
        /// <summary>Series: aired episodes without a file (those of <see cref="MissingSeasons"/> included).</summary>
        public int MissingEpisodeCount { get; set; }

        public static ApiLibraryItemDetailDto From(LibraryItem item, string baseUrl, ApiWatchSummaryDto watch)
        {
            var dto = new ApiLibraryItemDetailDto { Tagline = item.Tagline, Status = item.Status };
            Fill(dto, item, baseUrl, watch);
            dto.PosterUrl = LibraryImageService.ProxyUrl(baseUrl, item.PosterUrl, "w500");
            dto.Cast = item.Credits.Where(c => c.Role == LibraryCreditRole.Actor).OrderBy(c => c.Order)
                .Select(c => ApiLibraryCreditDto.From(c, baseUrl)).ToList();
            dto.Crew = item.Credits.Where(c => c.Role != LibraryCreditRole.Actor)
                .OrderBy(c => c.Role == LibraryCreditRole.Director || c.Role == LibraryCreditRole.Creator ? 0 : 1).ThenBy(c => c.Order)
                .Select(c => ApiLibraryCreditDto.From(c, baseUrl)).ToList();
            dto.Videos = item.Videos.Select(ApiLibraryVideoDto.From).ToList();
            if (item.Collection != null)
                dto.Collection = ApiLibraryCollectionRefDto.From(item.Collection, baseUrl);
            (dto.Certification, dto.CertificationCountry) = LibraryCertifications.Pick(item.Certifications, GeneralConfigStatic.config?.LibraryLanguage);
            dto.Age = TelegramDownloader.Services.Library.LibraryAgeRating.AgeOf(item);
            dto.AgeOverride = item.AgeOverride;
            return dto;
        }
    }

    /// <summary>Picks the age rating of the library country.</summary>
    public static class LibraryCertifications
    {
        /// <summary>
        /// The rating of the country of <paramref name="language"/> (<c>es-ES</c>: <c>ES</c>;
        /// a bare language goes to its main country), else the US one, else none.
        /// </summary>
        public static (string? Rating, string? Country) Pick(Dictionary<string, string>? ratings, string? language)
        {
            if (ratings == null || ratings.Count == 0) return (null, null);
            var parts = (language ?? string.Empty).Split('-', '_');
            string? country = parts.Length > 1 ? parts[1].ToUpperInvariant() : parts[0].ToLowerInvariant() switch
            {
                "es" or "gl" or "ca" or "eu" => "ES",
                "en" => "US",
                "fr" => "FR",
                "de" => "DE",
                "it" => "IT",
                "pt" => "PT",
                _ => null
            };
            foreach (var c in new[] { country, "US" })
                if (c != null && ratings.TryGetValue(c, out var r) && !string.IsNullOrWhiteSpace(r))
                    return (r, c);
            return (null, null);
        }
    }

    /// <summary>A person of the cast or the crew of a title.</summary>
    public class ApiLibraryCreditDto
    {
        /// <summary>TMDB person id: <c>GET /api/v1/library/people/{personId}</c>.</summary>
        public string PersonId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        /// <summary><c>actor</c>, <c>director</c>, <c>writer</c> or <c>creator</c>.</summary>
        public string Role { get; set; } = LibraryCreditRole.Actor;
        public string? Character { get; set; }
        /// <summary>Crew: the jobs at TMDB (<c>Screenplay, Novel</c>).</summary>
        public string? Job { get; set; }
        public string? ProfileUrl { get; set; }
        /// <summary>Series: episodes the actor appears in.</summary>
        public int? EpisodeCount { get; set; }

        public static ApiLibraryCreditDto From(LibraryCredit c, string baseUrl) => new()
        {
            PersonId = c.PersonId,
            Name = c.Name,
            Role = c.Role,
            Character = c.Character,
            Job = c.Job,
            ProfileUrl = LibraryImageService.ProxyUrl(baseUrl, c.ProfileUrl, "w185"),
            EpisodeCount = c.EpisodeCount
        };
    }

    /// <summary>A trailer or teaser, hosted by YouTube or Vimeo.</summary>
    public class ApiLibraryVideoDto
    {
        public string Key { get; set; } = string.Empty;
        /// <summary><c>YouTube</c> or <c>Vimeo</c>.</summary>
        public string Site { get; set; } = string.Empty;
        public string? Name { get; set; }
        /// <summary><c>Trailer</c> or <c>Teaser</c>.</summary>
        public string Type { get; set; } = string.Empty;
        /// <summary>ISO 639-1 of the audio, null when unknown.</summary>
        public string? Language { get; set; }
        public string? Country { get; set; }
        public bool Official { get; set; }
        public DateTime? PublishedAt { get; set; }
        /// <summary>The page of the video at the site.</summary>
        public string WatchUrl { get; set; } = string.Empty;
        /// <summary>The player to embed (YouTube without cookies until it plays).</summary>
        public string EmbedUrl { get; set; } = string.Empty;

        public static ApiLibraryVideoDto From(LibraryVideo v)
        {
            var key = Uri.EscapeDataString(v.Key);
            var youtube = v.Site != "Vimeo";
            return new ApiLibraryVideoDto
            {
                Key = v.Key,
                Site = v.Site,
                Name = v.Name,
                Type = v.Type,
                Language = v.Language,
                Country = v.Country,
                Official = v.Official,
                PublishedAt = v.PublishedAt,
                WatchUrl = youtube ? $"https://www.youtube.com/watch?v={key}" : $"https://vimeo.com/{key}",
                EmbedUrl = youtube ? $"https://www.youtube-nocookie.com/embed/{key}" : $"https://player.vimeo.com/video/{key}"
            };
        }
    }

    /// <summary>The collection (saga) of a movie.</summary>
    /// <summary>A saga of the library: a TMDB collection with at least one of its movies in it.</summary>
    public class ApiLibrarySagaDto
    {
        /// <summary>TMDB collection id: <c>GET /api/v1/library/collections/{id}</c>.</summary>
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? PosterUrl { get; set; }
        public string? BackdropUrl { get; set; }
        /// <summary>Movies of the saga in the library (that the user may see).</summary>
        public int Owned { get; set; }
        /// <summary>Of those, watched to the end.</summary>
        public int Watched { get; set; }
        public int? FirstYear { get; set; }
        public int? LastYear { get; set; }
    }

    public class ApiLibraryCollectionRefDto
    {
        /// <summary>TMDB collection id: <c>GET /api/v1/library/collections/{id}</c>.</summary>
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? PosterUrl { get; set; }
        public string? BackdropUrl { get; set; }
        /// <summary>Movies of the collection in the library.</summary>
        public int Owned { get; set; }

        public static ApiLibraryCollectionRefDto From(LibraryCollectionRef c, string baseUrl) => new()
        {
            Id = c.Id,
            Name = c.Name,
            PosterUrl = LibraryImageService.ProxyUrl(baseUrl, c.PosterUrl, "w342"),
            BackdropUrl = LibraryImageService.ProxyUrl(baseUrl, c.BackdropUrl, "w1280")
        };
    }

    /// <summary>A collection (saga) with every movie of it, owned or not.</summary>
    public class ApiLibraryCollectionDto
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Overview { get; set; }
        public string? PosterUrl { get; set; }
        public string? BackdropUrl { get; set; }
        /// <summary>Movies of the collection (only the owned ones when TMDB is not available).</summary>
        public int Total { get; set; }
        public int Owned { get; set; }
        /// <summary>In release order.</summary>
        public List<ApiLibraryCollectionPartDto> Parts { get; set; } = new();
    }

    public class ApiLibraryCollectionPartDto
    {
        /// <summary>TMDB movie id.</summary>
        public string ProviderId { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public int? Year { get; set; }
        public DateTime? ReleaseDate { get; set; }
        public string? Overview { get; set; }
        public string? PosterUrl { get; set; }
        /// <summary>The movie in the library; null when it is not.</summary>
        public ApiLibraryItemDto? Item { get; set; }
    }

    /// <summary>A person and the titles of the library they are in.</summary>
    public class ApiLibraryPersonDto
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? ProfileUrl { get; set; }
        /// <summary>Null when TMDB is not available (the rest comes from the library).</summary>
        public string? Biography { get; set; }
        public DateTime? Birthday { get; set; }
        public DateTime? Deathday { get; set; }
        public string? PlaceOfBirth { get; set; }
        /// <summary><c>Acting</c>, <c>Directing</c>, <c>Writing</c>...</summary>
        public string? KnownForDepartment { get; set; }
        /// <summary>The titles of the library, newest first.</summary>
        public List<ApiLibraryPersonCreditDto> Credits { get; set; } = new();
    }

    public class ApiLibraryPersonCreditDto
    {
        public ApiLibraryItemDto Item { get; set; } = new();
        /// <summary>What they did in it: <c>actor</c>, <c>director</c>, <c>writer</c>, <c>creator</c>.</summary>
        public List<string> Roles { get; set; } = new();
        public string? Character { get; set; }
        public string? Job { get; set; }
        public int? EpisodeCount { get; set; }
    }

    /// <summary>A season of a series with no file.</summary>
    public class ApiLibraryMissingSeasonDto
    {
        public int Number { get; set; }
        public string? Name { get; set; }
        public int? EpisodeCount { get; set; }
        public DateTime? AirDate { get; set; }
        public string? PosterUrl { get; set; }
    }

    /// <summary>An aired episode without a file.</summary>
    public class ApiLibraryMissingEpisodeDto
    {
        public int Season { get; set; }
        public int Number { get; set; }
        public string? Title { get; set; }
        public DateTime? AirDate { get; set; }
    }

    public class ApiLibrarySeasonDto
    {
        public int Number { get; set; }
        public string? Name { get; set; }
        public string? Overview { get; set; }
        public string? PosterUrl { get; set; }
        public int? EpisodeCount { get; set; }
        /// <summary>Episodes that have files, in order.</summary>
        public List<ApiLibraryEpisodeDto> Episodes { get; set; } = new();
        public int EpisodesWatched { get; set; }
        /// <summary>Aired episodes without a file. Empty when the episodes of the season are not known.</summary>
        public List<ApiLibraryMissingEpisodeDto> MissingEpisodes { get; set; } = new();
        /// <summary>Episodes aired so far; null when not known.</summary>
        public int? AiredEpisodeCount { get; set; }
    }

    public class ApiLibraryEpisodeDto
    {
        public int Season { get; set; }
        public int Number { get; set; }
        public string? Title { get; set; }
        public string? Overview { get; set; }
        public string? StillUrl { get; set; }
        public DateTime? AirDate { get; set; }
        public int? Runtime { get; set; }
        public double? Rating { get; set; }
        public List<ApiLibraryFileDto> Files { get; set; } = new();
        /// <summary>Progress of the most recently played file of the episode.</summary>
        public ApiWatchStateDto? Watch { get; set; }
        public bool Completed { get; set; }
    }

    public class ApiProviderCandidateDto
    {
        public string Provider { get; set; } = string.Empty;
        public string ProviderId { get; set; } = string.Empty;
        public string Kind { get; set; } = LibraryKind.Movie;
        public string Title { get; set; } = string.Empty;
        public string? OriginalTitle { get; set; }
        public int? Year { get; set; }
        public string? Overview { get; set; }
        public string? PosterUrl { get; set; }
        public string? ImdbId { get; set; }

        public static ApiProviderCandidateDto From(ProviderCandidate c, string baseUrl) => new()
        {
            Provider = c.Provider,
            ProviderId = c.ProviderId,
            Kind = c.Kind,
            Title = c.Title,
            OriginalTitle = c.OriginalTitle,
            Year = c.Year,
            Overview = c.Overview,
            PosterUrl = LibraryImageService.ProxyUrl(baseUrl, c.PosterUrl, "w185"),
            ImdbId = c.ImdbId
        };
    }

    /// <summary>A metadata provider and how it is configured.</summary>
    public class ApiLibraryProviderDto
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Website { get; set; } = string.Empty;
        public string KeyUrl { get; set; } = string.Empty;
        public bool RequiresKey { get; set; }
        public bool SupportsEpisodes { get; set; }
        public bool SupportsImages { get; set; }
        public bool SupportsLanguage { get; set; }
        public bool Enabled { get; set; }
        public bool HasKey { get; set; }
        /// <summary>Last characters of the key, for display.</summary>
        public string? ApiKeyMasked { get; set; }
        public int Priority { get; set; }

        public static ApiLibraryProviderDto From(ProviderDescriptor d, LibraryProviderConfig c)
        {
            var key = c.ApiKey?.Trim() ?? string.Empty;
            return new ApiLibraryProviderDto
            {
                Id = d.Id,
                Name = d.Name,
                Website = d.Website,
                KeyUrl = d.KeyUrl,
                RequiresKey = d.RequiresKey,
                SupportsEpisodes = d.SupportsEpisodes,
                SupportsImages = d.SupportsImages,
                SupportsLanguage = d.SupportsLanguage,
                Enabled = c.Enabled,
                HasKey = key.Length > 0,
                ApiKeyMasked = key.Length == 0 ? null : key.Length <= 4 ? "****" : "****" + key[^4..],
                Priority = c.Priority
            };
        }
    }

    /// <summary>Provider settings as sent by a client (the key is optional: omit it to keep the current one).</summary>
    public class LibraryProviderConfigDto
    {
        public string Id { get; set; } = string.Empty;
        public bool? Enabled { get; set; }
        public string? ApiKey { get; set; }
        public int? Priority { get; set; }
    }

    /// <summary>A channel folder, with its subfolders.</summary>
    public class ApiLibraryScanFolder
    {
        public long ChannelId { get; set; }
        /// <summary><c>/Series/</c>; <c>/</c> is the whole channel.</summary>
        public string Path { get; set; } = "/";
    }

    public class ApiLibraryScanStateDto
    {
        public bool Running { get; set; }
        public bool Cancelled { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? FinishedAt { get; set; }
        /// <summary><c>all</c>, a channel id, or <c>folders</c> (of several channels).</summary>
        public string Scope { get; set; } = "all";
        /// <summary>The folders it is limited to; null when it is not.</summary>
        public List<ApiLibraryScanFolder>? Folders { get; set; }
        public bool Force { get; set; }
        public int ChannelsTotal { get; set; }
        public int ChannelsScanned { get; set; }
        public string? CurrentChannel { get; set; }
        public int FilesSeen { get; set; }
        /// <summary>Files that have to be identified; 0 until every channel index has been read.</summary>
        public int FilesToProcess { get; set; }
        public int FilesProcessed { get; set; }
        public int FilesNew { get; set; }
        public int FilesRemoved { get; set; }
        public int Matched { get; set; }
        public int Review { get; set; }
        public int Unmatched { get; set; }
        public int Failed { get; set; }
        public string? Error { get; set; }

        public static ApiLibraryScanStateDto? From(LibraryScanState? s) => s == null ? null : new()
        {
            Running = s.Running, Cancelled = s.Cancelled, StartedAt = s.StartedAt, FinishedAt = s.FinishedAt, Scope = s.Scope, Force = s.Force,
            Folders = s.Folders?.Select(f => new ApiLibraryScanFolder { ChannelId = f.ChannelId, Path = f.Path }).ToList(),
            ChannelsTotal = s.ChannelsTotal, ChannelsScanned = s.ChannelsScanned, CurrentChannel = s.CurrentChannel,
            FilesSeen = s.FilesSeen, FilesToProcess = s.FilesToProcess, FilesProcessed = s.FilesProcessed, FilesNew = s.FilesNew, FilesRemoved = s.FilesRemoved,
            Matched = s.Matched, Review = s.Review, Unmatched = s.Unmatched, Failed = s.Failed, Error = s.Error
        };
    }

    public class ApiLibraryStatsDto
    {
        public bool Enabled { get; set; }
        public string Language { get; set; } = string.Empty;
        public bool AutoScan { get; set; }
        public double WatchedThreshold { get; set; }
        public List<ApiLibraryProviderDto> Providers { get; set; } = new();
        /// <summary>True when at least one enabled provider has its key.</summary>
        public bool Ready { get; set; }
        /// <summary>Movies that are not documentaries.</summary>
        public int Movies { get; set; }
        /// <summary>Series that are not documentaries.</summary>
        public int Series { get; set; }
        /// <summary>Movies and series that are documentaries.</summary>
        public int Documentaries { get; set; }
        /// <summary>Files by status: matched, review, unmatched, ignored.</summary>
        public Dictionary<string, int> Files { get; set; } = new();
        public int InProgress { get; set; }
        public ApiLibraryScanStateDto? Scan { get; set; }
    }

    public class ApiLibraryGenreDto
    {
        public string Name { get; set; } = string.Empty;
        public int Count { get; set; }
    }

    /// <summary>
    /// The filters a file list can take, with how many files each one keeps. Each count
    /// applies the other filters sent, not its own.
    /// </summary>
    public class ApiLibraryFileFacetsDto
    {
        /// <summary>Files of the status (and search), without filters.</summary>
        public int Total { get; set; }
        /// <summary>Files with every filter sent.</summary>
        public int Matching { get; set; }
        /// <summary><c>series</c> and <c>movie</c> of the channel and rule sent: identified kind, else the one the name suggests.</summary>
        public List<ApiLibraryFacetCountDto> Kinds { get; set; } = new();
        /// <summary>Channels with files of the kind sent, most files first.</summary>
        public List<ApiLibraryChannelFacetDto> Channels { get; set; } = new();
        /// <summary>Folder rules (of every channel) that decide at least one file of the kind sent (the most specific rule of each file).</summary>
        public List<ApiLibraryRuleFacetDto> Rules { get; set; } = new();
    }

    public class ApiLibraryFacetCountDto
    {
        public string Value { get; set; } = string.Empty;
        public int Count { get; set; }
    }

    public class ApiLibraryChannelFacetDto
    {
        public long ChannelId { get; set; }
        public int Count { get; set; }
    }

    public class ApiLibraryRuleFacetDto
    {
        public long ChannelId { get; set; }
        public string Path { get; set; } = "/";
        /// <summary><c>movie</c>, <c>series</c> or <c>ignore</c>.</summary>
        public string Kind { get; set; } = string.Empty;
        /// <summary>The series the rule assigns, if any.</summary>
        public string? Title { get; set; }
        public int Count { get; set; }
    }

    /// <summary>What <c>GET items</c> and <c>GET random</c> keep.</summary>
    public class LibraryItemsFilter
    {
        public string? Kind { get; set; }
        public string? Search { get; set; }
        public string? Genre { get; set; }
        public string? Status { get; set; }
        public bool IncludeHidden { get; set; }
        public int? MinYear { get; set; }
        public int? MaxYear { get; set; }
        /// <summary>0-10.</summary>
        public double? MinRating { get; set; }
        /// <summary>Minutes (movies) or minutes per episode (series).</summary>
        public int? MaxRuntime { get; set; }
        /// <summary><see cref="LibraryWatchFilter"/>.</summary>
        public string? Watch { get; set; }
        /// <summary>Only titles with more than one file for the same movie or episode.</summary>
        public bool Duplicates { get; set; }
    }

    public static class LibraryWatchFilter
    {
        /// <summary>Nothing played: no movie progress, no episode watched.</summary>
        public const string Unwatched = "unwatched";
        /// <summary>Started but not finished.</summary>
        public const string InProgress = "inprogress";
        public const string Watched = "watched";
    }

    // ----- request bodies -----

    /// <summary>A name to clean and parse with some name cleanup settings, for trying them before saving.</summary>
    public class LibraryNameTestRequest
    {
        /// <summary>File name, extension included (<c>Atlantis1M1080.www.newpct.com.mkv</c>).</summary>
        public string Name { get; set; } = string.Empty;
        /// <summary>Folder of the file in the channel index (<c>/Peliculas/</c>), optional.</summary>
        public string? FolderPath { get; set; }
        /// <summary>Built-in rules turned on. Omit for the saved ones.</summary>
        public List<string>? Presets { get; set; }
        /// <summary>The user's own rules. Omit for the saved ones.</summary>
        public List<LibraryCleanupRule>? Rules { get; set; }
    }

    /// <summary>What the library reads from a name: each rule that changed it, and the title it will look for.</summary>
    public class ApiLibraryNameTestDto
    {
        /// <summary>The file name after every rule (without the extension).</summary>
        public string Cleaned { get; set; } = string.Empty;
        /// <summary>Rules that changed the name, in order: <c>addresses</c> (always), a built-in id, or <c>custom:N</c> (1-based).</summary>
        public List<ApiLibraryNameStepDto> Steps { get; set; } = new();
        /// <summary>User rules that cannot be used: <c>custom:N</c> and why.</summary>
        public List<ApiLibraryNameStepDto> Errors { get; set; } = new();
        public string Title { get; set; } = string.Empty;
        public int? Year { get; set; }
        public bool IsSeries { get; set; }
        public int? Season { get; set; }
        public int? Episode { get; set; }
        public int? EpisodeEnd { get; set; }
        /// <summary>Where the title came from: <c>file</c> or <c>folder</c>.</summary>
        public string Source { get; set; } = "file";
    }

    public class ApiLibraryNameStepDto
    {
        public string Rule { get; set; } = string.Empty;
        public string Result { get; set; } = string.Empty;
    }

    public class LibraryScanRequest
    {
        /// <summary>Scan only this channel. Omit for every channel with an index.</summary>
        public string? ChannelId { get; set; }
        /// <summary>Scan only these folders (those of some folder rules, for example). Not together with <c>channelId</c>.</summary>
        public List<ApiLibraryScanFolder>? Folders { get; set; }
        /// <summary>Re-identify files that were already matched automatically. Manual matches are never touched.</summary>
        public bool Force { get; set; }
    }

    public class LibraryMatchFileRequest
    {
        public string Provider { get; set; } = string.Empty;
        public string ProviderId { get; set; } = string.Empty;
        /// <summary><c>movie</c> or <c>series</c>.</summary>
        public string Kind { get; set; } = LibraryKind.Movie;
        public int? Season { get; set; }
        public int? Episode { get; set; }
    }

    /// <summary>A folder of a channel as the library sees it.</summary>
    public class ApiLibraryFolderDto
    {
        public long ChannelId { get; set; }
        public string Path { get; set; } = "/";
        /// <summary>Videos in the folder and its subfolders.</summary>
        public int Videos { get; set; }
        /// <summary>How many of them were identified by hand: assigning the folder leaves them alone by default.</summary>
        public int Locked { get; set; }
        /// <summary>The rule of exactly this folder.</summary>
        public LibraryFolderRule? Rule { get; set; }
        /// <summary>The rule that applies, which may be the one of a parent folder.</summary>
        public LibraryFolderRule? EffectiveRule { get; set; }
        /// <summary>Only after assigning: the library item of the series.</summary>
        public string? ItemId { get; set; }
        /// <summary>Only after assigning: the files are being identified, or will be when the running scan ends.</summary>
        public bool? ScanStarted { get; set; }
    }

    public class LibraryAssignFolderRequest
    {
        public long ChannelId { get; set; }
        /// <summary>Folder path, as listed by <c>channel-folders</c>; <c>/</c> is the whole channel.</summary>
        public string? Path { get; set; }
        public string Provider { get; set; } = string.Empty;
        public string ProviderId { get; set; } = string.Empty;
        /// <summary>Also reassign the files identified by hand. Ignored files stay ignored.</summary>
        public bool IncludeLocked { get; set; }
    }

    public class LibraryIdentifyItemRequest
    {
        public string Provider { get; set; } = string.Empty;
        public string ProviderId { get; set; } = string.Empty;
        /// <summary>Defaults to the item's current kind.</summary>
        public string? Kind { get; set; }
    }

    public class LibraryWatchUpdateRequest
    {
        public long PositionMs { get; set; }
        public long DurationMs { get; set; }
        /// <summary>Force the watched flag (e.g. the player reached the end).</summary>
        public bool? Completed { get; set; }
        /// <summary>
        /// When it was played, for progress saved offline and sent later. Older
        /// than the saved progress: only a finished file still counts as watched.
        /// Null: now.
        /// </summary>
        public DateTime? PlayedAt { get; set; }
    }

    /// <summary>A list of the user ("Mi lista", its own, or a smart one).</summary>
    public class ApiLibraryListDto
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        /// <summary><c>manual</c> or <c>smart</c>.</summary>
        public string Kind { get; set; } = LibraryListKind.Manual;
        /// <summary>"Mi lista": the user's watch later list (cannot be renamed nor deleted).</summary>
        public bool IsWatchlist { get; set; }
        /// <summary>Movies watched to the end leave the list.</summary>
        public bool RemoveWatched { get; set; }
        /// <summary>Smart lists: what a title must be.</summary>
        public LibraryListFilter? Filter { get; set; }
        /// <summary>Titles it has now (those the user may see).</summary>
        public int Count { get; set; }
        /// <summary>Posters of its first titles.</summary>
        public List<string> Posters { get; set; } = new();
        /// <summary>Only in <c>GET /lists/{id}</c>: its titles, in order.</summary>
        public List<ApiLibraryItemDto>? Items { get; set; }
        public DateTime UpdatedAt { get; set; }

        public static ApiLibraryListDto From(LibraryList l) => new()
        {
            Id = l.Id,
            Name = l.Name,
            Kind = l.Kind,
            IsWatchlist = l.IsWatchlist,
            RemoveWatched = l.RemoveWatched,
            Filter = l.Filter,
            UpdatedAt = l.UpdatedAt
        };
    }

    /// <summary>Body of <c>POST /api/v1/library/lists</c>.</summary>
    public class LibraryListCreateRequest
    {
        public string? Name { get; set; }
        /// <summary><c>manual</c> (default) or <c>smart</c>.</summary>
        public string? Kind { get; set; }
        public LibraryListFilter? Filter { get; set; }
        public bool? RemoveWatched { get; set; }
    }

    /// <summary>Body of <c>PATCH /api/v1/library/lists/{id}</c>: only what is sent changes.</summary>
    public class LibraryListUpdateRequest
    {
        public string? Name { get; set; }
        public LibraryListFilter? Filter { get; set; }
        public bool? RemoveWatched { get; set; }
    }

    /// <summary>Body of the reorder endpoints: the ids in the new order.</summary>
    public class LibraryOrderRequest
    {
        public List<string> Ids { get; set; } = new();
    }

    /// <summary>Body of <c>PUT /api/v1/library/items/{id}/age</c>.</summary>
    public class LibraryItemAgeRequest
    {
        /// <summary>Minimum age (0-21); null: the one of the ratings.</summary>
        public int? Age { get; set; }
    }

    public class LibraryItemWatchedRequest
    {
        /// <summary>Series: limit to one season.</summary>
        public int? Season { get; set; }
    }
}
