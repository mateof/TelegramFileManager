using TelegramDownloader.Data.db;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Api;
using TelegramDownloader.Models.Library;

namespace TelegramDownloader.Services.Library
{
    /// <summary>
    /// Read side of the library (catalogue, detail, continue watching) plus the
    /// user actions: playback progress and manual identification.
    /// </summary>
    public partial class LibraryService
    {
        private readonly ILibraryDbService _lib;
        private readonly LibraryScanService _scan;
        private readonly IMetadataProviderSource _providers;
        private readonly IDbService _config;
        private readonly ILogger<LibraryService> _logger;
        private static readonly SemaphoreSlim _rulesLock = new(1, 1);

        private readonly ILibraryProfile _profile;

        public LibraryService(ILibraryDbService lib, LibraryScanService scan, IMetadataProviderSource providers, IDbService config, ILogger<LibraryService> logger,
            ILibraryProfile? profile = null)
        {
            _profile = profile ?? new FixedLibraryProfile();
            _config = config;
            _lib = lib;
            _scan = scan;
            _providers = providers;
            _logger = logger;
        }

        private static GeneralConfig Config => GeneralConfigStatic.config;

        /// <summary>Whose progress: the user of the request.</summary>
        private string Profile => _profile.Current;

        /// <summary>
        /// Whether the user of the request may see the title: the administrator
        /// sees everything; a user, no title of a hidden channel and none above
        /// its age limit (nor one whose age is not known).
        /// </summary>
        public bool CanSee(LibraryItem item) =>
            !_profile.Restricted || (!IsHidden(item) && LibraryAgeRating.Allows(_profile.MaxAge, item));

        /// <summary>Whether the user of the request may play this file through the library.</summary>
        public async Task<bool> CanSeeFileAsync(long channelId, string fileId)
        {
            if (!_profile.Restricted) return true;
            var file = await _lib.GetFile(channelId, fileId);
            if (file?.ItemId == null || file.Status == LibraryFileStatus.Ignored) return false;
            var item = await _lib.GetItem(file.ItemId);
            return item != null && CanSee(item);
        }

        /// <summary>A user never gets the titles of hidden channels, whatever it asks.</summary>
        private bool WithHidden(bool includeHidden) => !_profile.Restricted && (includeHidden || Config.ShowHiddenChannels);

        #region Catalogue

        public Task<List<ApiLibraryItemDto>> ListItemsAsync(string? kind, string? search, string? genre, string? status,
            bool includeHidden, string? sortBy, bool sortDescending, string baseUrl) =>
            ListItemsAsync(new LibraryItemsFilter { Kind = kind, Search = search, Genre = genre, Status = status, IncludeHidden = includeHidden },
                sortBy, sortDescending, baseUrl);

        public async Task<List<ApiLibraryItemDto>> ListItemsAsync(LibraryItemsFilter filter, string? sortBy, bool sortDescending, string baseUrl)
        {
            var dtos = await FilterItemsAsync(filter, baseUrl);

            IEnumerable<ApiLibraryItemDto> sorted = (sortBy ?? "title").ToLowerInvariant() switch
            {
                "year" => dtos.OrderBy(d => d.Year ?? 0).ThenBy(d => d.Title),
                "added" => dtos.OrderBy(d => d.AddedAt),
                "rating" => dtos.OrderBy(d => d.Rating ?? 0).ThenBy(d => d.Title),
                "lastplayed" => dtos.OrderBy(d => d.Watch.LastPlayedAt ?? DateTime.MinValue),
                _ => dtos.OrderBy(d => MediaNameParser.SortTitle(d.Title)).ThenBy(d => d.Year)
            };
            return (sortDescending ? sorted.Reverse() : sorted).ToList();
        }

        /// <summary>The items that pass <paramref name="filter"/>, with their watch state, in no particular order.</summary>
        private async Task<List<ApiLibraryItemDto>> FilterItemsAsync(LibraryItemsFilter filter, string baseUrl)
        {
            var items = (await _lib.GetAllItems()).Where(CanSee).ToList();
            items = items.Where(i => LibraryKind.InSection(i, filter.Kind)).ToList();
            if (!WithHidden(filter.IncludeHidden)) items = items.Where(i => !IsHidden(i)).ToList();
            if (!string.IsNullOrWhiteSpace(filter.Genre))
                items = items.Where(i => i.Genres.Any(g => g.Equals(filter.Genre, StringComparison.OrdinalIgnoreCase))).ToList();
            if (!string.IsNullOrWhiteSpace(filter.Search))
            {
                var q = MediaNameParser.NormalizeForMatch(filter.Search);
                items = items.Where(i =>
                    MediaNameParser.NormalizeForMatch(i.Title).Contains(q) ||
                    (i.OriginalTitle != null && MediaNameParser.NormalizeForMatch(i.OriginalTitle).Contains(q))).ToList();
            }
            if (filter.MinYear.HasValue) items = items.Where(i => i.Year >= filter.MinYear).ToList();
            if (filter.MaxYear.HasValue) items = items.Where(i => i.Year <= filter.MaxYear).ToList();
            if (filter.MinRating.HasValue) items = items.Where(i => i.Rating >= filter.MinRating).ToList();
            if (filter.MaxRuntime.HasValue) items = items.Where(i => i.Runtime.HasValue && i.Runtime <= filter.MaxRuntime).ToList();
            if (filter.Duplicates)
            {
                var repeated = await RepeatedAsync(items);
                items = items.Where(i => repeated.Contains(i.Id)).ToList();
            }
            if (filter.Status == LibraryFileStatus.Review)
            {
                var reviewItems = (await _lib.GetFilesByStatus(LibraryFileStatus.Review)).Select(f => f.ItemId).ToHashSet();
                items = items.Where(i => reviewItems.Contains(i.Id)).ToList();
            }

            var watches = (await _lib.GetWatchByItems(Profile, items.Select(i => i.Id))).GroupBy(w => w.ItemId!).ToDictionary(g => g.Key, g => g.ToList());
            var dtos = items.Select(i => ApiLibraryItemDto.From(i, baseUrl, Summarize(i, watches.GetValueOrDefault(i.Id) ?? new()))).ToList();
            return (filter.Watch ?? string.Empty).ToLowerInvariant() switch
            {
                LibraryWatchFilter.Unwatched => dtos.Where(d => !d.Watch.Completed && !d.Watch.InProgress && d.Watch.EpisodesWatched == 0).ToList(),
                LibraryWatchFilter.InProgress => dtos.Where(d => !d.Watch.Completed && (d.Watch.InProgress || d.Watch.EpisodesWatched > 0)).ToList(),
                LibraryWatchFilter.Watched => dtos.Where(d => d.Watch.Completed).ToList(),
                _ => dtos
            };
        }

        /// <summary>
        /// The items with two files or more for the same thing: the movie, or one
        /// of the episodes of the series. Files of a series without an episode
        /// number are not compared: nothing says they are the same one.
        /// </summary>
        private async Task<HashSet<string>> RepeatedAsync(IEnumerable<LibraryItem> items)
        {
            var several = items.Where(i => i.FileCount > 1).ToDictionary(i => i.Id);
            var files = (await _lib.GetFilesByItems(several.Keys)).Where(f => f.ItemId != null && f.Status != LibraryFileStatus.Ignored);
            return files.GroupBy(f => f.ItemId!)
                .Where(g => several[g.Key].Kind == LibraryKind.Series
                    ? g.Where(f => f.Episode.HasValue).GroupBy(f => (f.Season ?? 1, f.Episode)).Any(e => e.Count() > 1)
                    : g.Count() > 1)
                .Select(g => g.Key).ToHashSet();
        }

        /// <summary>A title picked at random among those that pass <paramref name="filter"/>; null when none does.</summary>
        public async Task<ApiLibraryItemDto?> RandomAsync(LibraryItemsFilter filter, string baseUrl, string? excludeId = null)
        {
            var items = await FilterItemsAsync(filter, baseUrl);
            // "Another one" should not give the same title again, unless it is the only one
            if (excludeId != null && items.Count > 1) items = items.Where(i => i.Id != excludeId).ToList();
            return items.Count == 0 ? null : items[Random.Shared.Next(items.Count)];
        }

        public async Task<ApiLibraryItemDetailDto?> GetItemDetailAsync(string id, string baseUrl)
        {
            var item = await _lib.GetItem(id);
            if (item == null || !CanSee(item)) return null;
            var files = (await _lib.GetFilesByItem(id)).Where(f => f.Status != LibraryFileStatus.Ignored).ToList();
            var watches = await _lib.GetWatchByItem(Profile, id);
            var watchByKey = watches.ToDictionary(w => LibraryFile.KeyOf(w.ChannelId, w.FileId));
            var summary = Summarize(item, watches);
            var dto = ApiLibraryItemDetailDto.From(item, baseUrl, summary);
            dto.InLists = await ListsWithItemAsync(id);
            dto.InWatchlist = dto.InLists.Contains(LibraryList.WatchlistId(Profile));
            await AddRelatedAsync(item, dto, baseUrl);

            if (item.Kind == LibraryKind.Movie)
            {
                dto.Files = files.OrderByDescending(f => f.Size)
                    .Select(f => ApiLibraryFileDto.From(f, baseUrl, watchByKey.GetValueOrDefault(f.Key))).ToList();
                dto.Resume = dto.Files.Where(f => f.Watch is { Completed: false, PositionMs: > 0 })
                    .OrderByDescending(f => f.Watch!.LastPlayedAt).FirstOrDefault();
                return dto;
            }

            var episodesMeta = (await _lib.GetEpisodes(id)).ToDictionary(e => (e.Season, e.Number));
            var bySeason = files.GroupBy(f => f.Season ?? 1).OrderBy(g => g.Key == 0 ? int.MaxValue : g.Key);
            var allEpisodes = new List<ApiLibraryEpisodeDto>();
            foreach (var seasonFiles in bySeason)
            {
                var meta = item.Seasons.FirstOrDefault(s => s.Number == seasonFiles.Key);
                var seasonDto = new ApiLibrarySeasonDto
                {
                    Number = seasonFiles.Key,
                    Name = meta?.Name ?? (seasonFiles.Key == 0 ? "Especiales" : $"Temporada {seasonFiles.Key}"),
                    Overview = meta?.Overview,
                    PosterUrl = LibraryImageService.ProxyUrl(baseUrl, meta?.PosterUrl ?? item.PosterUrl, "w342"),
                    EpisodeCount = meta?.EpisodeCount
                };
                AddMissingEpisodes(seasonDto, seasonFiles.ToList(), episodesMeta.Values.Where(e => e.Season == seasonFiles.Key).ToList());
                foreach (var group in seasonFiles.GroupBy(f => f.Episode ?? 0).OrderBy(g => g.Key))
                {
                    episodesMeta.TryGetValue((seasonFiles.Key, group.Key), out var em);
                    var ep = new ApiLibraryEpisodeDto
                    {
                        Season = seasonFiles.Key,
                        Number = group.Key,
                        Title = em?.Title ?? (group.Key == 0 ? "Sin número de episodio" : $"Episodio {group.Key}"),
                        Overview = em?.Overview,
                        StillUrl = LibraryImageService.ProxyUrl(baseUrl, em?.StillUrl, "w300"),
                        AirDate = em?.AirDate,
                        Runtime = em?.Runtime ?? item.Runtime,
                        Rating = em?.Rating,
                        Files = group.OrderByDescending(f => f.Size).Select(f => ApiLibraryFileDto.From(f, baseUrl, watchByKey.GetValueOrDefault(f.Key))).ToList()
                    };
                    var epWatches = ep.Files.Where(f => f.Watch != null).Select(f => f.Watch!).ToList();
                    ep.Completed = epWatches.Any(w => w.Completed);
                    ep.Watch = epWatches.Where(w => !w.Completed && w.PositionMs > 0).OrderByDescending(w => w.LastPlayedAt).FirstOrDefault()
                        ?? epWatches.OrderByDescending(w => w.LastPlayedAt).FirstOrDefault();
                    seasonDto.Episodes.Add(ep);
                    allEpisodes.Add(ep);
                }
                seasonDto.EpisodesWatched = seasonDto.Episodes.Count(e => e.Completed);
                dto.Seasons.Add(seasonDto);
            }

            var withFiles = dto.Seasons.Select(x => x.Number).ToHashSet();
            dto.MissingSeasons = item.Seasons
                .Where(x => x.Number > 0 && !withFiles.Contains(x.Number) && Aired(x.AirDate))
                .OrderBy(x => x.Number)
                .Select(x => new ApiLibraryMissingSeasonDto
                {
                    Number = x.Number,
                    Name = x.Name,
                    EpisodeCount = x.EpisodeCount,
                    AirDate = x.AirDate,
                    PosterUrl = LibraryImageService.ProxyUrl(baseUrl, x.PosterUrl ?? item.PosterUrl, "w342")
                }).ToList();
            dto.MissingEpisodeCount = dto.Seasons.Sum(x => x.MissingEpisodes.Count) + dto.MissingSeasons.Sum(x => x.EpisodeCount ?? 0);

            dto.NextUp = NextUp(allEpisodes);
            if (dto.NextUp?.Watch is { Completed: false, PositionMs: > 0 } w2)
                dto.Resume = dto.NextUp.Files.FirstOrDefault(f => f.FileId == w2.FileId && f.ChannelId == w2.ChannelId);
            return dto;
        }

        private static bool Aired(DateTime? date) => date.HasValue && date.Value.Date <= DateTime.UtcNow.Date;

        /// <summary>
        /// The aired episodes of a season that have no file. Needs the episodes of
        /// the season from the provider; specials (season 0) are left out.
        /// </summary>
        public static void AddMissingEpisodes(ApiLibrarySeasonDto season, List<LibraryFile> files, List<LibraryEpisode> known)
        {
            if (season.Number == 0 || known.Count == 0) return;
            var have = new HashSet<int>();
            foreach (var f in files)
            {
                if (f.Episode is not int first) continue;
                // A file with two episodes ("S01E01-E02") counts for both
                int last = f.Parsed.EpisodeEnd is int end && end > first && end - first < 10 ? end : first;
                for (int e = first; e <= last; e++) have.Add(e);
            }
            var aired = known.Where(e => e.Number > 0 && Aired(e.AirDate)).OrderBy(e => e.Number).ToList();
            season.AiredEpisodeCount = aired.Count;
            season.MissingEpisodes = aired.Where(e => !have.Contains(e.Number))
                .Select(e => new ApiLibraryMissingEpisodeDto { Season = e.Season, Number = e.Number, Title = e.Title, AirDate = e.AirDate })
                .ToList();
        }

        /// <summary>The recommendations of this library and how many movies of the saga it has.</summary>
        private async Task AddRelatedAsync(LibraryItem item, ApiLibraryItemDetailDto dto, string baseUrl)
        {
            try
            {
                if (item.Recommendations.Count > 0)
                {
                    var order = item.Recommendations.Select((id, i) => (id, i)).GroupBy(x => x.id).ToDictionary(g => g.Key, g => g.First().i);
                    var recs = (await _lib.FindItemsByExternalIds("tmdb", item.Recommendations, item.Kind))
                        .Where(i => i.Id != item.Id && (WithHidden(false) || !IsHidden(i)) && CanSee(i))
                        .OrderBy(i => order.GetValueOrDefault(i.TmdbId!, int.MaxValue))
                        .ToList();
                    var watches = (await _lib.GetWatchByItems(Profile, recs.Select(i => i.Id))).GroupBy(w => w.ItemId!).ToDictionary(g => g.Key, g => g.ToList());
                    dto.Recommendations = recs.Select(i => ApiLibraryItemDto.From(i, baseUrl, Summarize(i, watches.GetValueOrDefault(i.Id) ?? new()))).ToList();
                }
                if (dto.Collection != null)
                    dto.Collection.Owned = (await _lib.FindItemsByCollection(dto.Collection.Id)).Count(i => (WithHidden(false) || !IsHidden(i)) && CanSee(i));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "The related titles of '{Title}' are not available", item.Title);
            }
        }

        private IMetadataExtrasProvider? Extras => _providers.Get(TmdbProvider.ProviderId) as IMetadataExtrasProvider;

        /// <summary>A person (TMDB id) and the titles of the library they are in. Null when they are in none and TMDB does not know them.</summary>
        public async Task<ApiLibraryPersonDto?> PersonAsync(string personId, string baseUrl, bool includeHidden, CancellationToken ct)
        {
            var items = (await _lib.FindItemsByPerson(personId)).Where(CanSee).ToList();
            if (!WithHidden(includeHidden)) items = items.Where(i => !IsHidden(i)).ToList();
            LibraryPersonDetails? details = null;
            if (Extras is IMetadataExtrasProvider extras)
            {
                try { details = await extras.GetPersonAsync(personId, ct); }
                catch (ProviderException ex) { _logger.LogWarning("The details of person {PersonId} are not available: {Message}", personId, ex.Message); }
            }
            if (items.Count == 0 && details == null) return null;

            // The photo may be missing in some credits of the person
            var known = items.SelectMany(i => i.Credits).Where(c => c.PersonId == personId).OrderBy(c => c.ProfileUrl == null).FirstOrDefault();
            var watches = (await _lib.GetWatchByItems(Profile, items.Select(i => i.Id))).GroupBy(w => w.ItemId!).ToDictionary(g => g.Key, g => g.ToList());
            return new ApiLibraryPersonDto
            {
                Id = personId,
                Name = details?.Name is { Length: > 0 } name ? name : known?.Name ?? string.Empty,
                ProfileUrl = LibraryImageService.ProxyUrl(baseUrl, details?.ProfileUrl ?? known?.ProfileUrl, "w342"),
                Biography = details?.Biography,
                Birthday = details?.Birthday,
                Deathday = details?.Deathday,
                PlaceOfBirth = details?.PlaceOfBirth,
                KnownForDepartment = details?.KnownForDepartment,
                Credits = items.OrderByDescending(i => i.Year ?? 0).ThenBy(i => i.SortTitle).Select(i =>
                {
                    var mine = i.Credits.Where(c => c.PersonId == personId).ToList();
                    var acting = mine.FirstOrDefault(c => c.Role == LibraryCreditRole.Actor);
                    var jobs = mine.Where(c => c.Role != LibraryCreditRole.Actor).Select(c => c.Job).OfType<string>().Distinct().ToList();
                    return new ApiLibraryPersonCreditDto
                    {
                        Item = ApiLibraryItemDto.From(i, baseUrl, Summarize(i, watches.GetValueOrDefault(i.Id) ?? new())),
                        Roles = mine.Select(c => c.Role).Distinct().ToList(),
                        Character = acting?.Character,
                        Job = jobs.Count > 0 ? string.Join(", ", jobs) : null,
                        EpisodeCount = acting?.EpisodeCount
                    };
                }).ToList()
            };
        }

        /// <summary>The sagas of the library (TMDB collections with movies in it), by name.</summary>
        public async Task<List<ApiLibrarySagaDto>> SagasAsync(string baseUrl, bool includeHidden)
        {
            var items = (await _lib.GetAllItems())
                .Where(i => i.Collection != null && !string.IsNullOrEmpty(i.Collection.Id) && CanSee(i))
                .Where(i => WithHidden(includeHidden) || !IsHidden(i))
                .ToList();
            if (items.Count == 0) return new List<ApiLibrarySagaDto>();
            var watches = (await _lib.GetWatchByItems(Profile, items.Select(i => i.Id))).GroupBy(w => w.ItemId!).ToDictionary(g => g.Key, g => g.ToList());
            return items.GroupBy(i => i.Collection!.Id).Select(g =>
            {
                var reference = g.Select(i => i.Collection!).FirstOrDefault(c => c.PosterUrl != null) ?? g.First().Collection!;
                var years = g.Select(i => i.Year).OfType<int>().ToList();
                return new ApiLibrarySagaDto
                {
                    Id = g.Key,
                    Name = reference.Name,
                    PosterUrl = LibraryImageService.ProxyUrl(baseUrl, reference.PosterUrl ?? g.Select(i => i.PosterUrl).FirstOrDefault(p => p != null), "w342"),
                    BackdropUrl = LibraryImageService.ProxyUrl(baseUrl, reference.BackdropUrl, "w1280"),
                    Owned = g.Count(),
                    Watched = g.Count(i => Summarize(i, watches.GetValueOrDefault(i.Id) ?? new()).Completed),
                    FirstYear = years.Count > 0 ? years.Min() : null,
                    LastYear = years.Count > 0 ? years.Max() : null
                };
            }).OrderBy(s => MediaNameParser.SortTitle(s.Name)).ToList();
        }

        /// <summary>A collection (saga): every movie of it from TMDB, each with the library one when there is. Null when unknown.</summary>
        public async Task<ApiLibraryCollectionDto?> CollectionAsync(string collectionId, string baseUrl, bool includeHidden, CancellationToken ct)
        {
            var owned = (await _lib.FindItemsByCollection(collectionId)).Where(CanSee).ToList();
            if (!WithHidden(includeHidden)) owned = owned.Where(i => !IsHidden(i)).ToList();
            LibraryCollectionDetails? details = null;
            if (Extras is IMetadataExtrasProvider extras)
            {
                try { details = await extras.GetCollectionAsync(collectionId, ct); }
                catch (ProviderException ex) { _logger.LogWarning("Collection {CollectionId} is not available: {Message}", collectionId, ex.Message); }
            }
            if (owned.Count == 0 && details == null) return null;

            // A movie identified before its saga was known does not say it yet: found by its own id
            var known = owned.Select(i => i.Id).ToHashSet();
            var partIds = (details?.Parts ?? new List<LibraryCollectionPart>()).Select(p => p.Id);
            owned.AddRange((await _lib.FindItemsByExternalIds("tmdb", partIds, LibraryKind.Movie))
                .Where(i => !known.Contains(i.Id) && CanSee(i) && (WithHidden(includeHidden) || !IsHidden(i))));
            var watches = (await _lib.GetWatchByItems(Profile, owned.Select(i => i.Id))).GroupBy(w => w.ItemId!).ToDictionary(g => g.Key, g => g.ToList());
            ApiLibraryItemDto Dto(LibraryItem i) => ApiLibraryItemDto.From(i, baseUrl, Summarize(i, watches.GetValueOrDefault(i.Id) ?? new()));
            var byTmdb = owned.Where(i => i.TmdbId != null).GroupBy(i => i.TmdbId!).ToDictionary(g => g.Key, g => g.First());

            var parts = new List<ApiLibraryCollectionPartDto>();
            foreach (var p in details?.Parts ?? new List<LibraryCollectionPart>())
            {
                var mine = byTmdb.GetValueOrDefault(p.Id);
                parts.Add(new ApiLibraryCollectionPartDto
                {
                    ProviderId = p.Id,
                    Title = mine?.Title ?? p.Title,
                    Year = p.ReleaseDate?.Year ?? mine?.Year,
                    ReleaseDate = p.ReleaseDate,
                    Overview = p.Overview,
                    PosterUrl = LibraryImageService.ProxyUrl(baseUrl, p.PosterUrl ?? mine?.PosterUrl, "w342"),
                    Item = mine == null ? null : Dto(mine)
                });
            }
            // Owned movies TMDB does not list (or no TMDB at all)
            var listed = parts.Select(x => x.ProviderId).ToHashSet();
            foreach (var i in owned.Where(i => i.TmdbId == null || !listed.Contains(i.TmdbId)).OrderBy(i => i.Year ?? int.MaxValue))
                parts.Add(new ApiLibraryCollectionPartDto
                {
                    ProviderId = i.TmdbId ?? i.ProviderId,
                    Title = i.Title,
                    Year = i.Year,
                    Overview = i.Overview,
                    PosterUrl = LibraryImageService.ProxyUrl(baseUrl, i.PosterUrl, "w342"),
                    Item = Dto(i)
                });

            var reference = owned.FirstOrDefault()?.Collection;
            return new ApiLibraryCollectionDto
            {
                Id = collectionId,
                Name = details?.Name is { Length: > 0 } name ? name : reference?.Name ?? string.Empty,
                Overview = details?.Overview,
                PosterUrl = LibraryImageService.ProxyUrl(baseUrl, details?.PosterUrl ?? reference?.PosterUrl, "w500"),
                BackdropUrl = LibraryImageService.ProxyUrl(baseUrl, details?.BackdropUrl ?? reference?.BackdropUrl, "w1280"),
                Parts = parts,
                Total = parts.Count,
                Owned = parts.Count(x => x.Item != null)
            };
        }

        /// <summary>
        /// The next episode of the series being followed: those with a watched
        /// episode and nothing in progress (that is "continue watching"), most
        /// recently watched first. Each is the file of the first unwatched
        /// episode after the last watched one.
        /// </summary>
        public async Task<List<ApiLibraryFileDto>> UpNextAsync(string baseUrl, int limit, bool includeHidden)
        {
            var inProgress = (await _lib.GetWatchInProgress(Profile)).Where(w => w.ItemId != null).Select(w => w.ItemId!).ToHashSet();
            var ids = (await _lib.GetWatchCompleted(Profile))
                .Where(w => w.ItemId != null && w.Episode.HasValue)
                .Select(w => w.ItemId!).Distinct()
                .Where(id => !inProgress.Contains(id))
                .Take(Math.Max(limit * 2, 20)).ToList();
            if (ids.Count == 0) return new List<ApiLibraryFileDto>();

            var items = (await _lib.GetItems(ids)).Where(i => i.Kind == LibraryKind.Series && (WithHidden(includeHidden) || !IsHidden(i)) && CanSee(i)).ToDictionary(i => i.Id);
            var files = (await _lib.GetFilesByItems(items.Keys)).Where(f => f.Status != LibraryFileStatus.Ignored && f.Episode.HasValue).ToLookup(f => f.ItemId!);
            var watches = (await _lib.GetWatchByItems(Profile, items.Keys)).ToLookup(w => w.ItemId!);
            var result = new List<ApiLibraryFileDto>();
            foreach (var id in ids)
            {
                if (!items.TryGetValue(id, out var item)) continue;
                var next = NextEpisodeFile(files[id].ToList(), watches[id].ToList());
                if (next == null) continue;
                var watch = watches[id].FirstOrDefault(w => w.ChannelId == next.ChannelId && w.FileId == next.FileId);
                result.Add(ApiLibraryFileDto.From(next, baseUrl, watch, ApiLibraryItemDto.From(item, baseUrl)));
                if (result.Count >= limit) break;
            }
            return result;
        }

        /// <summary>The file of the first unwatched episode after the last watched one (specials last), or null.</summary>
        public static LibraryFile? NextEpisodeFile(List<LibraryFile> files, List<WatchState> watches)
        {
            var completed = watches.Where(w => w.Completed && w.Episode.HasValue).Select(w => (w.Season ?? 1, w.Episode!.Value)).ToHashSet();
            var episodes = files.GroupBy(f => (Season: f.Season ?? 1, Episode: f.Episode!.Value))
                .OrderBy(g => g.Key.Season == 0 ? int.MaxValue : g.Key.Season).ThenBy(g => g.Key.Episode)
                .ToList();
            int last = -1;
            for (int i = 0; i < episodes.Count; i++)
                if (completed.Contains(episodes[i].Key)) last = i;
            if (last < 0) return null;
            for (int i = last + 1; i < episodes.Count; i++)
                if (!completed.Contains(episodes[i].Key))
                    return episodes[i].OrderByDescending(f => f.Size).First();
            return null;
        }

        private static ApiLibraryEpisodeDto? NextUp(List<ApiLibraryEpisodeDto> episodes)
        {
            if (episodes.Count == 0) return null;
            var inProgress = episodes.Where(e => e.Watch is { Completed: false, PositionMs: > 0 })
                .OrderByDescending(e => e.Watch!.LastPlayedAt).FirstOrDefault();
            if (inProgress != null) return inProgress;
            var lastCompleted = -1;
            for (int i = 0; i < episodes.Count; i++)
                if (episodes[i].Completed) lastCompleted = i;
            for (int i = lastCompleted + 1; i < episodes.Count; i++)
                if (!episodes[i].Completed) return episodes[i];
            return null;
        }

        public async Task<List<ApiLibraryFileDto>> ContinueAsync(string baseUrl, int limit, bool includeHidden)
        {
            var watches = await _lib.GetWatchInProgress(Profile);
            var hidden = WithHidden(includeHidden) ? new List<long>() : Config.HiddenChannels ?? new List<long>();
            // One entry per title: the last episode played of a series, not every one with some progress
            watches = watches.Where(w => !hidden.Contains(w.ChannelId))
                .DistinctBy(w => w.ItemId ?? LibraryFile.KeyOf(w.ChannelId, w.FileId))
                .Take(limit).ToList();
            return await FilesForWatchesAsync(watches, baseUrl);
        }

        public async Task<List<ApiLibraryFileDto>> HistoryAsync(string baseUrl, int limit, bool includeHidden)
        {
            var watches = await _lib.GetWatchCompleted(Profile);
            var hidden = WithHidden(includeHidden) ? new List<long>() : Config.HiddenChannels ?? new List<long>();
            watches = watches.Where(w => !hidden.Contains(w.ChannelId)).Take(limit).ToList();
            return await FilesForWatchesAsync(watches, baseUrl);
        }

        private async Task<List<ApiLibraryFileDto>> FilesForWatchesAsync(List<WatchState> watches, string baseUrl)
        {
            var result = new List<ApiLibraryFileDto>();
            var items = (await _lib.GetItems(watches.Where(w => w.ItemId != null).Select(w => w.ItemId!))).ToDictionary(i => i.Id);
            foreach (var w in watches)
            {
                var file = await _lib.GetFile(w.ChannelId, w.FileId) ?? await FileFromChannelAsync(w.ChannelId, w.FileId, w.FileName);
                if (file == null) continue;
                var item = file.ItemId != null ? items.GetValueOrDefault(file.ItemId) : null;
                // A user only gets what it may still see (a title may have changed, or the limit).
                if (_profile.Restricted && (item == null || !CanSee(item))) continue;
                result.Add(ApiLibraryFileDto.From(file, baseUrl, w, item == null ? null : ApiLibraryItemDto.From(item, baseUrl)));
            }
            return result;
        }

        public async Task<List<ApiLibraryItemDto>> RecentAsync(string? kind, int limit, string baseUrl, bool includeHidden)
        {
            var items = (await _lib.GetAllItems()).Where(CanSee).ToList();
            items = items.Where(i => LibraryKind.InSection(i, kind)).ToList();
            if (!WithHidden(includeHidden)) items = items.Where(i => !IsHidden(i)).ToList();
            items = items.OrderByDescending(i => i.CreatedAt).Take(limit).ToList();
            var watches = (await _lib.GetWatchByItems(Profile, items.Select(i => i.Id))).GroupBy(w => w.ItemId!).ToDictionary(g => g.Key, g => g.ToList());
            return items.Select(i => ApiLibraryItemDto.From(i, baseUrl, Summarize(i, watches.GetValueOrDefault(i.Id) ?? new()))).ToList();
        }

        public async Task<List<ApiLibraryGenreDto>> GenresAsync(string? kind)
        {
            var items = (await _lib.GetAllItems()).Where(CanSee).ToList();
            items = items.Where(i => LibraryKind.InSection(i, kind)).ToList();
            return items.SelectMany(i => i.Genres).GroupBy(g => g, StringComparer.OrdinalIgnoreCase)
                .Select(g => new ApiLibraryGenreDto { Name = g.Key, Count = g.Count() })
                .OrderBy(g => g.Name).ToList();
        }

        /// <summary>The files of a status (or all), matching the search: what the filters and the facets start from.</summary>
        private async Task<List<LibraryFile>> FilesForListAsync(string? status, long? channelId, string? search)
        {
            List<LibraryFile> files;
            if (channelId.HasValue) files = await _lib.GetFilesByChannel(channelId.Value);
            else if (!string.IsNullOrWhiteSpace(status)) files = await _lib.GetFilesByStatus(status);
            else files = await _lib.GetAllFiles();
            if (!string.IsNullOrWhiteSpace(status)) files = files.Where(f => f.Status == status).ToList();
            if (!string.IsNullOrWhiteSpace(search))
                files = files.Where(f => f.FileName.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || f.FolderPath.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || f.Parsed.Title.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
            return files;
        }

        /// <summary>How many files of the status (and search) there are of each kind, channel and folder rule.</summary>
        public async Task<ApiLibraryFileFacetsDto> FileFacetsAsync(string? status, string? search, string? kind = null, long? channelId = null, string? rule = null) =>
            LibraryFileFilter.Facets(await FilesForListAsync(status, null, search), Config, kind, channelId, rule);

        public async Task<List<ApiLibraryFileDto>> ListFilesAsync(string? status, long? channelId, string? search, string baseUrl, string? kind = null, string? rule = null) =>
            await DescribeFilesAsync(await FindFilesAsync(status, channelId, search, kind, rule), baseUrl);

        /// <summary>The files that pass the filters, by name. <see cref="DescribeFilesAsync"/> completes the ones to show.</summary>
        public async Task<List<LibraryFile>> FindFilesAsync(string? status, long? channelId, string? search, string? kind = null, string? rule = null) =>
            LibraryFileFilter.Apply(await FilesForListAsync(status, channelId, search), Config, kind, channelId, rule)
                .OrderBy(f => f.FileName).ToList();

        /// <summary>The files with their title and watch state.</summary>
        public async Task<List<ApiLibraryFileDto>> DescribeFilesAsync(List<LibraryFile> files, string baseUrl)
        {
            var items = (await _lib.GetItems(files.Where(f => f.ItemId != null).Select(f => f.ItemId!))).ToDictionary(i => i.Id);
            var watches = (await _lib.GetWatchMany(Profile, files.Select(f => f.Key))).ToDictionary(w => LibraryFile.KeyOf(w.ChannelId, w.FileId));
            return files.Select(f => ApiLibraryFileDto.From(f, baseUrl, watches.GetValueOrDefault(f.Key),
                f.ItemId != null && items.TryGetValue(f.ItemId, out var it) ? ApiLibraryItemDto.From(it, baseUrl) : null)).ToList();
        }

        public async Task<ApiLibraryFileDto?> GetFileAsync(long channelId, string fileId, string baseUrl)
        {
            var file = await _lib.GetFile(channelId, fileId);
            if (file == null) return null;
            var item = file.ItemId != null ? await _lib.GetItem(file.ItemId) : null;
            if (_profile.Restricted && (item == null || !CanSee(item))) return null;
            var watch = await _lib.GetWatch(Profile, channelId, fileId);
            return ApiLibraryFileDto.From(file, baseUrl, watch, item == null ? null : ApiLibraryItemDto.From(item, baseUrl));
        }

        public async Task<ApiLibraryStatsDto> StatsAsync()
        {
            var config = Config;
            var providers = MetadataProviderRegistry.EffectiveConfigs(config)
                .Select(c => ApiLibraryProviderDto.From(MetadataProviderRegistry.Describe(c.Id)!, c)).ToList();
            var stats = new ApiLibraryStatsDto
            {
                Enabled = config.LibraryEnabled,
                Language = config.LibraryLanguage,
                AutoScan = config.LibraryAutoScan,
                WatchedThreshold = config.LibraryWatchedThreshold,
                Providers = providers,
                Ready = config.LibraryEnabled && _providers.GetEnabled().Count > 0
            };
            if (_profile.Restricted)
            {
                // A user gets what it sees, nothing about providers, files or scans.
                stats.Providers = new();
                var mine = (await _lib.GetAllItems()).Where(CanSee).ToList();
                stats.Movies = mine.Count(i => LibraryKind.InSection(i, LibraryKind.Movie));
                stats.Series = mine.Count(i => LibraryKind.InSection(i, LibraryKind.Series));
                stats.Documentaries = mine.Count(i => i.IsDocumentary);
                stats.InProgress = (await _lib.GetWatchInProgress(Profile)).Count;
                return stats;
            }
            try
            {
                var items = await _lib.GetAllItems();
                stats.Movies = items.Count(i => LibraryKind.InSection(i, LibraryKind.Movie));
                stats.Series = items.Count(i => LibraryKind.InSection(i, LibraryKind.Series));
                stats.Documentaries = items.Count(i => i.IsDocumentary);
                stats.Files = await _lib.CountFilesByStatus();
                stats.InProgress = (await _lib.GetWatchInProgress(Profile)).Count;
                stats.Scan = ApiLibraryScanStateDto.From(await _scan.GetStateAsync());
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Library statistics are not available");
            }
            return stats;
        }

        private static bool IsHidden(LibraryItem item)
        {
            var hidden = Config.HiddenChannels;
            if (hidden == null || hidden.Count == 0 || item.ChannelIds.Count == 0) return false;
            return item.ChannelIds.All(hidden.Contains);
        }

        public static ApiWatchSummaryDto Summarize(LibraryItem item, List<WatchState> watches)
        {
            var summary = new ApiWatchSummaryDto();
            if (watches.Count == 0)
            {
                summary.EpisodesTotal = item.EpisodeCount;
                return summary;
            }
            var latest = watches.OrderByDescending(w => w.LastPlayedAt).First();
            var inProgress = watches.Where(w => w.InProgress).OrderByDescending(w => w.LastPlayedAt).FirstOrDefault();
            summary.LastPlayedAt = latest.LastPlayedAt;
            summary.InProgress = inProgress != null;
            if (inProgress != null)
            {
                summary.PositionMs = inProgress.PositionMs;
                summary.DurationMs = inProgress.DurationMs;
                summary.Progress = Math.Round(inProgress.Progress, 4);
            }
            if (item.Kind == LibraryKind.Movie)
            {
                summary.Completed = watches.Any(w => w.Completed);
            }
            else
            {
                summary.EpisodesTotal = item.EpisodeCount;
                summary.EpisodesWatched = watches.Where(w => w.Completed && w.Episode.HasValue)
                    .Select(w => (w.Season ?? 1, w.Episode!.Value)).Distinct().Count();
                summary.Completed = item.EpisodeCount > 0 && summary.EpisodesWatched >= item.EpisodeCount;
            }
            return summary;
        }

        #endregion

        #region Watch state

        public async Task<WatchState?> UpdateWatchAsync(long channelId, string fileId, LibraryWatchUpdateRequest request)
        {
            var known = request.PlayedAt.HasValue && await _lib.GetWatch(Profile, channelId, fileId) != null;
            var state = await GetOrCreateWatchAsync(channelId, fileId);
            if (state == null) return null;
            var now = DateTime.UtcNow;
            var playedAt = PlayedAtOf(request.PlayedAt, now);
            if (known && state.LastPlayedAt > playedAt)
            {
                // Progress saved offline that arrives after a newer one: the
                // position stays, but a file watched to the end still counts.
                if (request.Completed == true && !state.Completed)
                {
                    state.Completed = true;
                    state.PlayCount++;
                    await _lib.UpsertWatch(state);
                    await LeaveListsWhenWatchedAsync(state.ItemId);
                }
                return state;
            }
            if (!known && request.PlayedAt.HasValue) state.FirstPlayedAt = playedAt;
            var wasCompleted = state.Completed;
            state.PositionMs = Math.Max(0, request.PositionMs);
            if (request.DurationMs > 0) state.DurationMs = request.DurationMs;
            var threshold = Math.Clamp(Config.LibraryWatchedThreshold <= 0 ? 0.92 : Config.LibraryWatchedThreshold, 0.5, 1.0);
            var completed = request.Completed ?? (state.DurationMs > 0 && (double)state.PositionMs / state.DurationMs >= threshold);
            if (request.Completed == null && wasCompleted && !completed)
            {
                // A rewatch from the start: keep the watched flag until the client says otherwise
                completed = state.PositionMs < 30_000 || completed;
            }
            state.Completed = completed;
            if (completed && !wasCompleted) state.PlayCount++;
            state.LastPlayedAt = playedAt;
            await _lib.UpsertWatch(state);
            if (completed && !wasCompleted) await LeaveListsWhenWatchedAsync(state.ItemId);
            return state;
        }

        /// <summary>The time a client says it played a file: UTC, never in the future.</summary>
        public static DateTime PlayedAtOf(DateTime? playedAt, DateTime now)
        {
            if (playedAt == null) return now;
            var utc = playedAt.Value.Kind switch
            {
                DateTimeKind.Utc => playedAt.Value,
                DateTimeKind.Local => playedAt.Value.ToUniversalTime(),
                _ => DateTime.SpecifyKind(playedAt.Value, DateTimeKind.Utc)
            };
            return utc > now ? now : utc;
        }

        public async Task<WatchState?> SetWatchedAsync(long channelId, string fileId, bool watched)
        {
            var state = await GetOrCreateWatchAsync(channelId, fileId);
            if (state == null) return null;
            Apply(state, watched);
            await _lib.UpsertWatch(state);
            if (watched) await LeaveListsWhenWatchedAsync(state.ItemId);
            return state;
        }

        public async Task<int> SetItemWatchedAsync(LibraryItem item, int? season, bool watched)
        {
            var files = (await _lib.GetFilesByItem(item.Id)).Where(f => f.Status != LibraryFileStatus.Ignored);
            if (season.HasValue) files = files.Where(f => (f.Season ?? 1) == season.Value);
            int count = 0;
            foreach (var file in files)
            {
                var state = await _lib.GetWatch(Profile, file.ChannelId, file.FileId);
                if (state == null)
                {
                    if (!watched) continue;
                    state = NewWatch(file.ChannelId, file.FileId, file);
                }
                Apply(state, watched);
                await _lib.UpsertWatch(state);
                count++;
            }
            if (watched) await LeaveListsWhenWatchedAsync(item.Id);
            return count;
        }

        public Task DeleteWatchAsync(long channelId, string fileId) => _lib.DeleteWatch(Profile, channelId, fileId);

        private static void Apply(WatchState state, bool watched)
        {
            if (watched)
            {
                if (!state.Completed) state.PlayCount++;
                state.Completed = true;
                if (state.DurationMs > 0) state.PositionMs = state.DurationMs;
            }
            else
            {
                state.Completed = false;
                state.PositionMs = 0;
            }
            state.LastPlayedAt = DateTime.UtcNow;
        }

        private async Task<WatchState?> GetOrCreateWatchAsync(long channelId, string fileId)
        {
            var state = await _lib.GetWatch(Profile, channelId, fileId);
            if (state != null) return state;
            var file = await _lib.GetFile(channelId, fileId);
            if (file == null)
            {
                // Not (yet) in the library: still worth remembering, if the file exists
                var doc = await _lib.GetChannelFile(channelId.ToString(), fileId);
                if (doc == null) return null;
                return new WatchState { Id = WatchState.IdOf(Profile, channelId, fileId), Profile = Profile, ChannelId = channelId, FileId = fileId, FileName = doc.Name };
            }
            return NewWatch(channelId, fileId, file);
        }

        private WatchState NewWatch(long channelId, string fileId, LibraryFile file) => new()
        {
            Id = WatchState.IdOf(Profile, channelId, fileId),
            Profile = Profile,
            ChannelId = channelId,
            FileId = fileId,
            FileName = file.FileName,
            ItemId = file.ItemId,
            Season = file.Season,
            Episode = file.Episode
        };

        #endregion

        #region Manual identification

        public async Task<List<ApiProviderCandidateDto>> SearchProvidersAsync(string? q, string? kind, int? year, string? imdbId, string? providerId, string baseUrl, CancellationToken ct)
        {
            var providers = _providers.GetEnabled();
            if (!string.IsNullOrWhiteSpace(providerId))
                providers = providers.Where(p => p.Id.Equals(providerId, StringComparison.OrdinalIgnoreCase)).ToList();
            var result = new List<ApiProviderCandidateDto>();
            var kinds = LibraryKind.IsValid(kind) ? new[] { kind! } : new[] { LibraryKind.Movie, LibraryKind.Series };
            foreach (var provider in providers)
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(imdbId))
                    {
                        var hit = await provider.FindByImdbAsync(imdbId.Trim(), LibraryKind.IsValid(kind) ? kind : null, ct);
                        if (hit != null) result.Add(ApiProviderCandidateDto.From(hit, baseUrl));
                        continue;
                    }
                    foreach (var k in kinds)
                        foreach (var c in await provider.SearchAsync(k, q!, year, ct))
                            result.Add(ApiProviderCandidateDto.From(c, baseUrl));
                }
                catch (ProviderException ex)
                {
                    _logger.LogWarning("{Provider} search failed: {Message}", provider.Id, ex.Message);
                    if (providers.Count == 1) throw;
                }
            }
            return result;
        }

        public async Task<(LibraryFile? File, string? Error)> MatchFileAsync(long channelId, string fileId, LibraryMatchFileRequest request, CancellationToken ct)
        {
            if (!LibraryKind.IsValid(request.Kind)) return (null, "kind must be movie or series");
            if (request.Kind == LibraryKind.Series && (!request.Season.HasValue || !request.Episode.HasValue))
                return (null, "season and episode are required for a series file");
            var provider = _providers.Get(request.Provider);
            if (provider == null) return (null, $"Provider '{request.Provider}' is not enabled");

            var file = await _lib.GetFile(channelId, fileId) ?? await FileFromChannelAsync(channelId, fileId, null);
            if (file == null) return (null, "file not found");

            var item = await _scan.ResolveItemAsync(provider, request.Kind, LibraryScanService.CandidateFor(provider, request.Kind, request.ProviderId), ct);

            var oldItem = file.ItemId;
            file.ItemId = item.Id;
            file.Kind = request.Kind;
            file.Season = request.Kind == LibraryKind.Series ? request.Season : null;
            file.Episode = request.Kind == LibraryKind.Series ? request.Episode : null;
            file.Status = LibraryFileStatus.Matched;
            file.Confidence = 1;
            file.MatchSource = LibraryMatchSource.Manual;
            file.Locked = true;
            file.Error = null;
            file.ScannedAt = DateTime.UtcNow;
            await _lib.UpsertFile(file);
            await _scan.LinkWatchAsync(file);
            if (file.Season.HasValue && file.Episode.HasValue)
                await _scan.EnsureEpisodeAsync(item, file.Season.Value, file.Episode.Value, ct);

            var touched = new List<string> { item.Id };
            if (oldItem != null && oldItem != item.Id) touched.Add(oldItem);
            await _scan.RecountAsync(touched);
            return (file, null);
        }

        public async Task<LibraryFile?> UnmatchFileAsync(long channelId, string fileId)
        {
            var file = await _lib.GetFile(channelId, fileId);
            if (file == null) return null;
            var oldItem = file.ItemId;
            file.ItemId = null;
            file.Season = null;
            file.Episode = null;
            file.Status = LibraryFileStatus.Unmatched;
            file.Confidence = 0;
            file.MatchSource = LibraryMatchSource.Manual;
            file.Locked = true;
            await _lib.UpsertFile(file);
            await _scan.LinkWatchAsync(file);
            if (oldItem != null) await _scan.RecountAsync(new[] { oldItem });
            return file;
        }

        public async Task<LibraryFile?> SetIgnoredAsync(long channelId, string fileId, bool ignored)
        {
            var file = await _lib.GetFile(channelId, fileId) ?? await FileFromChannelAsync(channelId, fileId, null);
            if (file == null) return null;
            var oldItem = file.ItemId;
            if (ignored)
            {
                file.Status = LibraryFileStatus.Ignored;
                file.Locked = true;
                file.MatchSource = LibraryMatchSource.Manual;
            }
            else
            {
                file.Status = LibraryFileStatus.Unmatched;
                file.ItemId = null;
                file.Locked = false;
                file.MatchSource = LibraryMatchSource.Auto;
            }
            await _lib.UpsertFile(file);
            if (oldItem != null) await _scan.RecountAsync(new[] { oldItem });
            return file;
        }

        public async Task<(LibraryItem? Item, string? Error)> IdentifyItemAsync(string itemId, LibraryIdentifyItemRequest request, CancellationToken ct)
        {
            var item = await _lib.GetItem(itemId);
            if (item == null) return (null, "item not found");
            var provider = _providers.Get(request.Provider);
            if (provider == null) return (null, $"Provider '{request.Provider}' is not enabled");
            var kind = LibraryKind.IsValid(request.Kind) ? request.Kind! : item.Kind;

            var target = await _scan.ResolveItemAsync(provider, kind, LibraryScanService.CandidateFor(provider, kind, request.ProviderId), ct);

            var files = await _lib.GetFilesByItem(itemId);
            foreach (var file in files)
            {
                file.ItemId = target.Id;
                file.Kind = kind;
                if (kind == LibraryKind.Movie) { file.Season = null; file.Episode = null; }
                else { file.Season ??= file.Parsed.Season ?? 1; file.Episode ??= file.Parsed.Episode; }
                if (file.Status != LibraryFileStatus.Ignored)
                {
                    file.Status = LibraryFileStatus.Matched;
                    file.Confidence = 1;
                }
                file.MatchSource = LibraryMatchSource.Manual;
                file.Locked = true;
                file.Error = null;
                await _lib.UpsertFile(file);
                await _scan.LinkWatchAsync(file);
                if (file.Season.HasValue && file.Episode.HasValue)
                    await _scan.EnsureEpisodeAsync(target, file.Season.Value, file.Episode.Value, ct);
            }

            // New files of a folder assigned to the wrong title go to the right one too
            if (kind == LibraryKind.Series)
                await RetargetRulesAsync(item, target);

            target.Locked = true;
            await _lib.UpsertItem(target);
            await _scan.RecountAsync(target.Id == itemId ? new[] { itemId } : new[] { itemId, target.Id });
            return (await _lib.GetItem(target.Id), null);
        }

        /// <summary>What a folder of a channel holds for the library, and the title assigned to it.</summary>
        public async Task<ApiLibraryFolderDto> GetFolderAsync(long channelId, string path)
        {
            path = LibraryFolderRules.Normalize(path);
            var videos = (await _lib.GetChannelVideos(channelId.ToString(), LibraryScanService.VideoExtensions))
                .Count(d => d.IsFile && LibraryFolderRules.IsWithin(d.FilterPath, path));
            return new ApiLibraryFolderDto
            {
                ChannelId = channelId,
                Path = path,
                Videos = videos,
                Locked = (await LockedFilesAsync(channelId, path)).Count,
                Rule = LibraryFolderRules.Find(Config.LibraryFolderRules, channelId, path),
                EffectiveRule = LibraryFolderRules.ResolveRule(Config, channelId, path)
            };
        }

        /// <summary>
        /// Says that every video of a folder is an episode of one series: adds
        /// the folder rule and scans the folder. Files identified by hand are
        /// left alone unless <see cref="LibraryAssignFolderRequest.IncludeLocked"/> is set.
        /// </summary>
        public async Task<(ApiLibraryFolderDto? Folder, string? Error)> AssignFolderAsync(LibraryAssignFolderRequest request, CancellationToken ct)
        {
            var provider = _providers.Get(request.Provider);
            if (provider == null) return (null, $"Provider '{request.Provider}' is not enabled");
            var path = LibraryFolderRules.Normalize(request.Path);

            // Fails here, before anything is stored, when the provider does not know the id
            var item = await _scan.ResolveItemAsync(provider, LibraryKind.Series, LibraryScanService.CandidateFor(provider, LibraryKind.Series, request.ProviderId), ct);

            await ChangeRulesAsync(rules => LibraryFolderRules.With(rules, request.ChannelId, path, new LibraryFolderRule
            {
                ChannelId = request.ChannelId,
                Path = path,
                Kind = LibraryRuleKind.Series,
                Provider = provider.Id,
                ProviderId = request.ProviderId,
                Title = item.Title,
                Year = item.Year
            }));
            if (request.IncludeLocked)
                await UnlockAsync(request.ChannelId, path);

            var started = _scan.StartOrQueue(request.ChannelId.ToString(), path);
            var folder = await GetFolderAsync(request.ChannelId, path);
            folder.ItemId = item.Id;
            folder.ScanStarted = started;
            return (folder, null);
        }

        /// <summary>Removes the rule of a folder; its files are identified again, each by its name.</summary>
        public async Task<bool> UnassignFolderAsync(long channelId, string path)
        {
            path = LibraryFolderRules.Normalize(path);
            if (LibraryFolderRules.Find(Config.LibraryFolderRules, channelId, path) == null) return false;
            await ChangeRulesAsync(rules => LibraryFolderRules.With(rules, channelId, path, null));
            _scan.StartOrQueue(channelId.ToString(), path);
            return true;
        }

        private async Task<List<LibraryFile>> LockedFilesAsync(long channelId, string path) =>
            (await _lib.GetFilesByChannel(channelId))
                .Where(f => f.Locked && f.Status != LibraryFileStatus.Ignored && LibraryFolderRules.IsWithin(f.FolderPath, path)).ToList();

        private async Task UnlockAsync(long channelId, string path)
        {
            var files = await LockedFilesAsync(channelId, path);
            foreach (var file in files)
            {
                file.Locked = false;
                file.MatchSource = LibraryMatchSource.Auto;
                // Differs from any title, so the scan takes it
                file.RuleTitle = string.Empty;
            }
            if (files.Count > 0) await _lib.UpsertFiles(files);
        }

        private Task RetargetRulesAsync(LibraryItem from, LibraryItem to) => ChangeRulesAsync(rules => rules.Select(r =>
            r.TitleKey != null && IsTitle(from, r) && !IsTitle(to, r)
                ? new LibraryFolderRule { ChannelId = r.ChannelId, Path = r.Path, Kind = r.Kind, Provider = to.Provider, ProviderId = to.ProviderId, Title = to.Title, Year = to.Year }
                : r).ToList());

        private static bool IsTitle(LibraryItem item, LibraryFolderRule rule) =>
            item.Kind == LibraryKind.Series && (
                item.Provider.Equals(rule.Provider, StringComparison.OrdinalIgnoreCase) && item.ProviderId == rule.ProviderId
                || item.ExternalIds.TryGetValue(LibraryScanService.ExternalKeyFor(rule.Provider!), out var id) && id == rule.ProviderId);

        private async Task ChangeRulesAsync(Func<List<LibraryFolderRule>, List<LibraryFolderRule>> change)
        {
            await _rulesLock.WaitAsync();
            try
            {
                var config = Config;
                var before = config.LibraryFolderRules ?? new List<LibraryFolderRule>();
                var after = change(before);
                if (before.SequenceEqual(after)) return;
                // A new list: a scan may be reading the current one
                config.LibraryFolderRules = after;
                await SaveConfigAsync(config);
            }
            finally
            {
                _rulesLock.Release();
            }
        }

        protected virtual Task SaveConfigAsync(GeneralConfig config) => GeneralConfigStatic.SaveChanges(_config, config);

        public async Task<(LibraryItem? Item, string? Error)> RefreshItemAsync(string itemId, CancellationToken ct)
        {
            var item = await _lib.GetItem(itemId);
            if (item == null) return (null, "item not found");
            var source = _scan.ProviderFor(item);
            if (source == null) return (null, "No enabled provider knows this item");
            var (provider, providerId) = source.Value;
            var refreshed = await _scan.ResolveItemAsync(provider, item.Kind, new ProviderCandidate
            {
                Provider = provider.Id, ProviderId = providerId, Kind = item.Kind, ImdbId = item.ImdbId
            }, ct, refresh: true);
            if (refreshed.Kind == LibraryKind.Series)
            {
                var seasons = (await _lib.GetFilesByItem(refreshed.Id)).Select(f => f.Season ?? 1).Distinct();
                foreach (var season in seasons)
                    await _scan.GetSeasonEpisodesAsync(refreshed, season, ct);
            }
            await _scan.RecountAsync(new[] { refreshed.Id });
            return (await _lib.GetItem(refreshed.Id), null);
        }

        /// <summary>A library record for a channel file the scan has not visited yet (or that is not a video).</summary>
        private async Task<LibraryFile?> FileFromChannelAsync(long channelId, string fileId, string? knownName)
        {
            var doc = await _lib.GetChannelFile(channelId.ToString(), fileId);
            if (doc == null)
            {
                if (knownName == null) return null;
                return new LibraryFile { ChannelId = channelId, FileId = fileId, FileName = knownName, Parsed = MediaNameParser.Parse(knownName, cleaner: NameCleaner.For(Config)) };
            }
            return new LibraryFile
            {
                ChannelId = channelId,
                FileId = fileId,
                MessageId = doc.MessageId,
                IsSplit = doc.isSplit,
                FileName = doc.Name ?? knownName ?? string.Empty,
                Type = doc.Type ?? string.Empty,
                FolderPath = string.IsNullOrEmpty(doc.FilterPath) ? "/" : doc.FilterPath,
                Size = doc.Size,
                FileDate = doc.DateCreated,
                Parsed = MediaNameParser.Parse(doc.Name ?? string.Empty, doc.FilterPath, cleaner: NameCleaner.For(Config))
            };
        }

        #endregion
    }
}
