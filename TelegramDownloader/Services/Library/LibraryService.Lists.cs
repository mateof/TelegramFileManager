using TelegramDownloader.Models.Api;
using TelegramDownloader.Models.Library;

namespace TelegramDownloader.Services.Library
{
    /// <summary>
    /// The lists of the user of the request: "Mi lista" (made the first time it
    /// is asked for), lists of its own and smart lists. Every list is of one
    /// user, and only shows the titles that user may see.
    /// </summary>
    public partial class LibraryService
    {
        public const int MaxLists = 50;
        public const int MaxListItems = 1000;
        public const int MaxListName = 60;
        private const int ListPosters = 4;

        /// <summary>The "watch later" list of the user, made the first time.</summary>
        public async Task<LibraryList> WatchlistAsync()
        {
            var id = LibraryList.WatchlistId(Profile);
            var list = await _lib.GetList(id);
            if (list != null) return list;
            list = new LibraryList
            {
                Id = id,
                Profile = Profile,
                Name = "Mi lista",
                IsWatchlist = true,
                RemoveWatched = true,
                Order = -1
            };
            await _lib.UpsertList(list);
            return list;
        }

        /// <summary>The lists of the user, "Mi lista" first, with how many titles they have and a few posters.</summary>
        public async Task<List<ApiLibraryListDto>> ListsAsync(string baseUrl)
        {
            await WatchlistAsync();
            var result = new List<ApiLibraryListDto>();
            foreach (var list in await _lib.GetLists(Profile))
            {
                var items = await ItemsOfAsync(list, baseUrl);
                var dto = ApiLibraryListDto.From(list);
                dto.Count = items.Count;
                dto.Posters = items.Select(i => i.PosterUrl).OfType<string>().Take(ListPosters).ToList();
                result.Add(dto);
            }
            return result;
        }

        /// <summary>A list of the user with its titles; null when it is not one of its lists.</summary>
        public async Task<ApiLibraryListDto?> ListAsync(string id, string baseUrl)
        {
            var list = await OwnListAsync(id);
            if (list == null) return null;
            var dto = ApiLibraryListDto.From(list);
            dto.Items = await ItemsOfAsync(list, baseUrl);
            dto.Count = dto.Items.Count;
            dto.Posters = dto.Items.Select(i => i.PosterUrl).OfType<string>().Take(ListPosters).ToList();
            return dto;
        }

        /// <summary>The ids of the manual lists of the user that have the title.</summary>
        public async Task<List<string>> ListsWithItemAsync(string itemId) =>
            (await _lib.GetLists(Profile))
                .Where(l => l.Kind == LibraryListKind.Manual && l.Items.Any(e => e.ItemId == itemId))
                .Select(l => l.Id).ToList();

        public async Task<(LibraryList? List, string? Error)> CreateListAsync(LibraryListCreateRequest request)
        {
            var kind = request.Kind ?? LibraryListKind.Manual;
            if (!LibraryListKind.IsValid(kind)) return (null, "kind must be manual or smart");
            var name = request.Name?.Trim() ?? string.Empty;
            if (name.Length == 0 || name.Length > MaxListName) return (null, $"The name must have between 1 and {MaxListName} characters");
            if (kind == LibraryListKind.Smart && ValidateFilter(request.Filter) is string error) return (null, error);

            var lists = await _lib.GetLists(Profile);
            if (lists.Count >= MaxLists) return (null, $"At most {MaxLists} lists");
            var list = new LibraryList
            {
                Profile = Profile,
                Name = name,
                Kind = kind,
                RemoveWatched = request.RemoveWatched ?? false,
                Filter = kind == LibraryListKind.Smart ? request.Filter ?? new LibraryListFilter() : null,
                Order = lists.Count == 0 ? 0 : lists.Max(l => l.Order) + 1
            };
            await _lib.UpsertList(list);
            return (list, null);
        }

        public async Task<(LibraryList? List, string? Error)> UpdateListAsync(string id, LibraryListUpdateRequest request)
        {
            var list = await OwnListAsync(id);
            if (list == null) return (null, null);
            if (request.Name != null)
            {
                if (list.IsWatchlist) return (null, "Mi lista cannot be renamed");
                var name = request.Name.Trim();
                if (name.Length == 0 || name.Length > MaxListName) return (null, $"The name must have between 1 and {MaxListName} characters");
                list.Name = name;
            }
            if (request.Filter != null)
            {
                if (list.Kind != LibraryListKind.Smart) return (null, "Only smart lists have a filter");
                if (ValidateFilter(request.Filter) is string error) return (null, error);
                list.Filter = request.Filter;
            }
            if (request.RemoveWatched.HasValue) list.RemoveWatched = request.RemoveWatched.Value;
            list.UpdatedAt = DateTime.UtcNow;
            await _lib.UpsertList(list);
            return (list, null);
        }

        /// <summary>Deletes a list of the user; "Mi lista" stays. Null when done, else the error.</summary>
        public async Task<string?> DeleteListAsync(string id)
        {
            var list = await OwnListAsync(id);
            if (list == null) return "not found";
            if (list.IsWatchlist) return "Mi lista cannot be deleted";
            await _lib.DeleteList(id);
            return null;
        }

        /// <summary>Adds a title (one the user may see) to a manual list, at the end. Null when done, else the error.</summary>
        public async Task<string?> AddToListAsync(string id, string itemId)
        {
            var list = await OwnListAsync(id);
            if (list == null) return "not found";
            if (list.Kind != LibraryListKind.Manual) return "Smart lists choose their titles by themselves";
            var item = await _lib.GetItem(itemId);
            if (item == null || !CanSee(item)) return "not found";
            if (list.Items.Any(e => e.ItemId == itemId)) return null;
            if (list.Items.Count >= MaxListItems) return $"At most {MaxListItems} titles in a list";
            list.Items.Add(new LibraryListEntry { ItemId = itemId });
            list.UpdatedAt = DateTime.UtcNow;
            await _lib.UpsertList(list);
            return null;
        }

        public async Task<string?> RemoveFromListAsync(string id, string itemId)
        {
            var list = await OwnListAsync(id);
            if (list == null) return "not found";
            if (list.Items.RemoveAll(e => e.ItemId == itemId) == 0) return null;
            list.UpdatedAt = DateTime.UtcNow;
            await _lib.UpsertList(list);
            return null;
        }

        /// <summary>Puts the titles of a manual list in the given order; the ones not named keep their place after them.</summary>
        public async Task<string?> ReorderListAsync(string id, List<string> itemIds)
        {
            var list = await OwnListAsync(id);
            if (list == null) return "not found";
            if (list.Kind != LibraryListKind.Manual) return "Only manual lists have an order";
            var position = itemIds.Select((itemId, i) => (itemId, i)).GroupBy(x => x.itemId).ToDictionary(g => g.Key, g => g.First().i);
            list.Items = list.Items.OrderBy(e => position.GetValueOrDefault(e.ItemId, int.MaxValue)).ToList();
            list.UpdatedAt = DateTime.UtcNow;
            await _lib.UpsertList(list);
            return null;
        }

        /// <summary>Puts the lists of the user in the given order ("Mi lista" always first).</summary>
        public async Task ReorderListsAsync(List<string> listIds)
        {
            var lists = await _lib.GetLists(Profile);
            var position = listIds.Select((listId, i) => (listId, i)).GroupBy(x => x.listId).ToDictionary(g => g.Key, g => g.First().i);
            var order = 0;
            foreach (var list in lists.OrderBy(l => l.IsWatchlist ? -1 : position.GetValueOrDefault(l.Id, int.MaxValue)).ThenBy(l => l.Order))
            {
                var next = list.IsWatchlist ? -1 : order++;
                if (list.Order == next) continue;
                list.Order = next;
                await _lib.UpsertList(list);
            }
        }

        /// <summary>A movie watched to the end leaves the lists of the user that ask for it.</summary>
        private async Task LeaveListsWhenWatchedAsync(string? itemId)
        {
            if (itemId == null) return;
            try
            {
                var item = await _lib.GetItem(itemId);
                if (item?.Kind != LibraryKind.Movie) return;
                foreach (var list in await _lib.GetLists(Profile))
                {
                    if (!list.RemoveWatched || list.Kind != LibraryListKind.Manual) continue;
                    if (list.Items.RemoveAll(e => e.ItemId == itemId) == 0) continue;
                    list.UpdatedAt = DateTime.UtcNow;
                    await _lib.UpsertList(list);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not take the watched title {ItemId} out of the lists", itemId);
            }
        }

        private async Task<LibraryList?> OwnListAsync(string id)
        {
            if (id == LibraryList.WatchlistId(Profile) || id == "watchlist") return await WatchlistAsync();
            var list = await _lib.GetList(id);
            return list?.Profile == Profile ? list : null;
        }

        /// <summary>The titles of a list the user may see: in its order, or those that pass its filter.</summary>
        private async Task<List<ApiLibraryItemDto>> ItemsOfAsync(LibraryList list, string baseUrl)
        {
            if (list.Kind == LibraryListKind.Smart)
            {
                var f = list.Filter ?? new LibraryListFilter();
                var items = await ListItemsAsync(new LibraryItemsFilter
                {
                    Kind = f.Kind,
                    Genre = f.Genre,
                    Search = f.Search,
                    MinYear = f.MinYear,
                    MaxYear = f.MaxYear,
                    MinRating = f.MinRating,
                    MaxRuntime = f.MaxRuntime,
                    Watch = f.Watch,
                    Duplicates = f.Duplicates
                }, f.SortBy, f.SortDescending, baseUrl);
                return f.Limit is int limit and > 0 ? items.Take(limit).ToList() : items;
            }

            var ids = list.Items.Select(e => e.ItemId).ToList();
            if (ids.Count == 0) return new List<ApiLibraryItemDto>();
            var byId = (await _lib.GetItems(ids)).Where(i => CanSee(i) && (WithHidden(false) || !IsHidden(i))).ToDictionary(i => i.Id);
            var watches = (await _lib.GetWatchByItems(Profile, byId.Keys)).GroupBy(w => w.ItemId!).ToDictionary(g => g.Key, g => g.ToList());
            return ids.Where(byId.ContainsKey)
                .Select(id => ApiLibraryItemDto.From(byId[id], baseUrl, Summarize(byId[id], watches.GetValueOrDefault(id) ?? new())))
                .ToList();
        }

        private static string? ValidateFilter(LibraryListFilter? f)
        {
            if (f == null) return null;
            if (f.Kind != null && !LibraryKind.IsSection(f.Kind)) return "kind must be movie, series or documentary";
            // Case does not matter, like in the catalogue (the web sends inProgress and lastPlayed)
            if (f.Watch != null && f.Watch.ToLowerInvariant() is not (LibraryWatchFilter.Unwatched or LibraryWatchFilter.InProgress or LibraryWatchFilter.Watched))
                return "watch must be unwatched, inprogress or watched";
            if (f.SortBy != null && f.SortBy.ToLowerInvariant() is not ("title" or "year" or "added" or "rating" or "lastplayed"))
                return "sortBy must be title, year, added, rating or lastplayed";
            if (f.Limit is < 1 or > MaxListItems) return $"limit must be between 1 and {MaxListItems}";
            if (f.MinRating is < 0 or > 10) return "minRating must be between 0 and 10";
            return null;
        }
    }
}
