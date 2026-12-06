using TelegramDownloader.Data.db;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Api;
using TelegramDownloader.Models.Audiobooks;
using TelegramDownloader.Models.Library;
using TelegramDownloader.Services.Api;
using TelegramDownloader.Services.Library;

namespace TelegramDownloader.Services.Audiobooks
{
    /// <summary>The audiobook catalogue, listening progress, bookmarks and manual identification.</summary>
    public class AudiobookService
    {
        /// <summary>Closer than this to the end counts as finished.</summary>
        public const long FinishedMarginMs = 30_000;

        /// <summary>Formats browsers do not play: their tracks are served transcoded.</summary>
        private static readonly HashSet<string> TranscodedTypes = new(StringComparer.OrdinalIgnoreCase) { ".wma", ".amr", ".ra", ".aiff", ".alac", ".mp2" };

        private readonly IAudiobookDbService _db;
        private readonly IBookProviderSource _providers;
        private readonly AudiobookScanService _scan;

        public AudiobookService(IAudiobookDbService db, IBookProviderSource providers, AudiobookScanService scan)
        {
            _db = db;
            _providers = providers;
            _scan = scan;
        }

        private static GeneralConfig Config => GeneralConfigStatic.config;

        private static List<long> HiddenChannels(bool includeHidden) =>
            includeHidden || Config.ShowHiddenChannels ? new List<long>() : Config.HiddenChannels ?? new List<long>();

        #region Catalogue

        /// <param name="status">Default: every book but the ignored ones. Else <c>identified</c> (matched or review), <c>matched</c>, <c>review</c>, <c>unmatched</c>, <c>ignored</c>, <c>all</c>.</param>
        /// <param name="progress"><c>inProgress</c>, <c>finished</c>, <c>notStarted</c>.</param>
        public async Task<List<ApiAudiobookDto>> ListAsync(string? search, string? author, string? series, string? narrator, string? status, string? progress,
            bool includeHidden, string? sortBy, bool sortDescending, string baseUrl)
        {
            var books = await VisibleAsync(includeHidden, status);
            var progressById = (await _db.GetAllProgress()).ToDictionary(p => p.Id);
            if (!string.IsNullOrWhiteSpace(author))
                books = books.Where(b => b.Authors.Any(a => Same(a, author))).ToList();
            if (!string.IsNullOrWhiteSpace(narrator))
                books = books.Where(b => b.Narrators.Any(a => Same(a, narrator))).ToList();
            if (!string.IsNullOrWhiteSpace(series))
                books = books.Where(b => b.Series.Any(s => Same(s.Name, series))).ToList();
            if (!string.IsNullOrWhiteSpace(search))
            {
                var q = MediaNameParser.NormalizeForMatch(search);
                books = books.Where(b => MediaNameParser.NormalizeForMatch(string.Join(' ', new[] { b.Title, b.Subtitle, b.ParsedTitle }
                    .Concat(b.Authors).Concat(b.Narrators).Concat(b.Series.Select(s => s.Name)))).Contains(q)).ToList();
            }
            if (!string.IsNullOrWhiteSpace(progress))
            {
                books = progress.Trim().ToLowerInvariant() switch
                {
                    "inprogress" => books.Where(b => progressById.TryGetValue(b.Id, out var p) && !p.Finished && p.PositionMs > 0).ToList(),
                    "finished" => books.Where(b => progressById.TryGetValue(b.Id, out var p) && p.Finished).ToList(),
                    "notstarted" => books.Where(b => !progressById.TryGetValue(b.Id, out var p) || (!p.Finished && p.PositionMs == 0)).ToList(),
                    _ => books
                };
            }

            IEnumerable<Audiobook> sorted = (sortBy ?? "title").Trim().ToLowerInvariant() switch
            {
                "author" => books.OrderBy(b => b.PrimaryAuthor ?? "~", StringComparer.OrdinalIgnoreCase).ThenBy(b => SeriesKey(b)).ThenBy(b => b.SortTitle),
                "added" => books.OrderByDescending(b => b.CreatedAt),
                "duration" => books.OrderBy(b => b.DurationMs),
                "year" => books.OrderBy(b => b.Year ?? 0),
                "series" => books.OrderBy(b => SeriesKey(b)),
                "lastplayed" => books.OrderByDescending(b => progressById.TryGetValue(b.Id, out var p) ? p.LastPlayedAt : DateTime.MinValue),
                _ => books.OrderBy(b => b.SortTitle, StringComparer.OrdinalIgnoreCase)
            };
            var list = sorted.ToList();
            // "added" and "lastPlayed" are newest first already: descending turns them round
            if (sortDescending) list.Reverse();
            return list.Select(b => ToDto(b, progressById.GetValueOrDefault(b.Id), baseUrl)).ToList();
        }

        private static string SeriesKey(Audiobook b)
        {
            var s = b.Series.FirstOrDefault();
            if (s == null) return "~" + b.SortTitle;
            var seq = double.TryParse(s.Sequence, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 9999;
            return $"{s.Name.ToLowerInvariant()}|{seq:00000.00}";
        }

        private static bool Same(string a, string b) =>
            MediaNameParser.NormalizeForMatch(a) == MediaNameParser.NormalizeForMatch(b);

        private async Task<List<Audiobook>> VisibleAsync(bool includeHidden, string? status = null)
        {
            var hidden = HiddenChannels(includeHidden);
            var books = (await _db.GetAllBooks()).Where(b => !hidden.Contains(b.ChannelId));
            var wanted = string.IsNullOrWhiteSpace(status) ? "active" : status.Trim().ToLowerInvariant();
            return books.Where(b => wanted switch
            {
                "all" => true,
                "active" => b.Status != LibraryFileStatus.Ignored,
                "identified" => b.Status is LibraryFileStatus.Matched or LibraryFileStatus.Review,
                _ => b.Status == wanted
            }).ToList();
        }

        public async Task<List<ApiAudiobookDto>> ContinueAsync(int limit, bool includeHidden, string baseUrl)
        {
            var progress = (await _db.GetAllProgress()).Where(p => !p.Finished && p.PositionMs > 0).OrderByDescending(p => p.LastPlayedAt).Take(limit * 2).ToList();
            var books = (await _db.GetBooks(progress.Select(p => p.Id))).ToDictionary(b => b.Id);
            var hidden = HiddenChannels(includeHidden);
            return progress.Where(p => books.TryGetValue(p.Id, out var b) && !hidden.Contains(b.ChannelId) && b.Status != LibraryFileStatus.Ignored)
                .Take(limit).Select(p => ToDto(books[p.Id], p, baseUrl)).ToList();
        }

        public async Task<List<ApiAudiobookDto>> RecentAsync(int limit, bool includeHidden, string baseUrl)
        {
            var books = (await VisibleAsync(includeHidden)).OrderByDescending(b => b.CreatedAt).Take(limit).ToList();
            var progress = (await _db.GetAllProgress()).ToDictionary(p => p.Id);
            return books.Select(b => ToDto(b, progress.GetValueOrDefault(b.Id), baseUrl)).ToList();
        }

        public async Task<List<ApiAudiobookGroupDto>> AuthorsAsync(bool includeHidden, string baseUrl)
        {
            var books = await VisibleAsync(includeHidden);
            return books.SelectMany(b => b.Authors.Select(a => (Author: a.Trim(), Book: b)))
                .GroupBy(x => MediaNameParser.NormalizeForMatch(x.Author))
                .Where(g => g.Key.Length > 0)
                .Select(g => new ApiAudiobookGroupDto
                {
                    Name = g.GroupBy(x => x.Author).OrderByDescending(n => n.Count()).First().Key,
                    Count = g.Select(x => x.Book.Id).Distinct().Count(),
                    CoverUrl = g.Select(x => CoverOf(x.Book, baseUrl)).FirstOrDefault(c => c != null),
                    BookIds = g.Select(x => x.Book).OrderBy(SeriesKey).Select(b => b.Id).Distinct().ToList()
                })
                .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public async Task<List<ApiAudiobookGroupDto>> SeriesAsync(bool includeHidden, string baseUrl)
        {
            var books = await VisibleAsync(includeHidden);
            return books.SelectMany(b => b.Series.Select(s => (Series: s, Book: b)))
                .GroupBy(x => MediaNameParser.NormalizeForMatch(x.Series.Name))
                .Where(g => g.Key.Length > 0)
                .Select(g =>
                {
                    var ordered = g.OrderBy(x => double.TryParse(x.Series.Sequence, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 9999)
                        .ThenBy(x => x.Book.SortTitle).Select(x => x.Book).ToList();
                    return new ApiAudiobookGroupDto
                    {
                        Name = g.GroupBy(x => x.Series.Name).OrderByDescending(n => n.Count()).First().Key,
                        Count = ordered.Select(b => b.Id).Distinct().Count(),
                        CoverUrl = ordered.Select(b => CoverOf(b, baseUrl)).FirstOrDefault(c => c != null),
                        BookIds = ordered.Select(b => b.Id).Distinct().ToList()
                    };
                })
                .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public async Task<ApiAudiobookDetailDto?> GetAsync(string id, string baseUrl)
        {
            var book = await _db.GetBook(id);
            if (book == null) return null;
            return ToDetail(book, await _db.GetProgress(id), baseUrl);
        }

        #endregion

        #region DTOs

        public static string? CoverOf(Audiobook book, string baseUrl)
        {
            if (!string.IsNullOrWhiteSpace(book.CoverUrl) && LibraryImageService.IsAllowed(book.CoverUrl))
                return LibraryImageService.ProxyUrl(baseUrl, book.CoverUrl, "original");
            var withCover = book.Tracks.FirstOrDefault(t => t.HasCover && t.MessageId.HasValue && !t.IsSplit);
            return withCover == null ? null : MediaUrlBuilder.Thumbnail(baseUrl, book.ChannelId.ToString(), withCover.MessageId!.Value);
        }

        private static T Fill<T>(T dto, Audiobook b, AudiobookProgress? p, string baseUrl) where T : ApiAudiobookDto
        {
            dto.Id = b.Id;
            dto.Title = string.IsNullOrWhiteSpace(b.Title) ? b.ParsedTitle : b.Title;
            dto.Subtitle = b.Subtitle;
            dto.Authors = b.Authors.Count > 0 ? b.Authors : b.ParsedAuthor != null ? new List<string> { b.ParsedAuthor } : new List<string>();
            dto.Narrators = b.Narrators;
            dto.Series = b.Series;
            dto.Year = b.Year;
            dto.Language = b.Language;
            dto.CoverUrl = CoverOf(b, baseUrl);
            dto.DurationMs = b.DurationMs;
            dto.Size = b.Size;
            dto.TrackCount = b.Tracks.Count;
            dto.ChapterCount = b.Chapters.Count;
            dto.Status = b.Status;
            dto.Confidence = Math.Round(b.Confidence, 3);
            dto.Locked = b.Locked;
            dto.Provider = b.Provider;
            dto.ChannelId = b.ChannelId;
            dto.FolderPath = b.FolderPath;
            dto.CreatedAt = b.CreatedAt;
            dto.Progress = ApiAudiobookProgressDto.From(p);
            return dto;
        }

        public static ApiAudiobookDto ToDto(Audiobook b, AudiobookProgress? p, string baseUrl) => Fill(new ApiAudiobookDto(), b, p, baseUrl);

        public static ApiAudiobookDetailDto ToDetail(Audiobook b, AudiobookProgress? p, string baseUrl)
        {
            var dto = Fill(new ApiAudiobookDetailDto(), b, p, baseUrl);
            dto.Description = b.Description;
            dto.Publisher = b.Publisher;
            dto.Genres = b.Genres;
            dto.Rating = b.Rating;
            dto.ProviderId = b.ProviderId;
            dto.ExternalIds = b.ExternalIds;
            dto.MatchSource = b.MatchSource;
            dto.ChapterSource = b.ChapterSource;
            dto.Error = b.Error;
            dto.Parsed = new ApiAudiobookParsedDto
            {
                Title = b.ParsedTitle,
                Author = b.ParsedAuthor,
                Narrator = b.ParsedNarrator,
                Series = b.ParsedSeries,
                Sequence = b.ParsedSequence,
                Year = b.ParsedYear
            };
            var channel = b.ChannelId.ToString();
            long start = 0;
            dto.Tracks = b.Tracks.Select((t, i) =>
            {
                var content = MediaUrlBuilder.Content(baseUrl, channel, t.FileId);
                var track = new ApiAudiobookTrackDto
                {
                    Index = i,
                    FileId = t.FileId,
                    FileName = t.FileName,
                    Title = t.Title,
                    Size = t.Size,
                    DurationMs = t.DurationMs,
                    StartMs = start,
                    IsSplit = t.IsSplit,
                    MessageId = t.MessageId,
                    ContentUrl = content,
                    PlaybackUrl = TranscodedTypes.Contains(t.Type) && !t.IsSplit
                        ? $"{baseUrl}/api/v1/channels/{Uri.EscapeDataString(channel)}/files/{Uri.EscapeDataString(t.FileId)}/transcoded?format=mp3&bitrate=96"
                        : content
                };
                start += t.DurationMs;
                return track;
            }).ToList();
            dto.Chapters = b.Chapters.Select((c, i) => new ApiAudiobookChapterDto { Index = i, Title = c.Title, StartMs = c.StartMs, EndMs = c.EndMs }).ToList();
            dto.Bookmarks = (p?.Bookmarks ?? new List<AudiobookBookmark>()).OrderBy(x => x.PositionMs)
                .Select(x => new ApiAudiobookBookmarkDto { Id = x.Id, PositionMs = x.PositionMs, Note = x.Note, CreatedAt = x.CreatedAt }).ToList();
            return dto;
        }

        public static ApiBookCandidateDto ToCandidate(BookCandidate c, string baseUrl, double? score = null) => new()
        {
            Provider = c.Provider,
            ProviderName = BookProviderRegistry.Describe(c.Provider)?.Name ?? c.Provider,
            ProviderId = c.ProviderId,
            Title = c.Title,
            Subtitle = c.Subtitle,
            Authors = c.Authors,
            Narrators = c.Narrators,
            Series = c.Series,
            Year = c.Year,
            Language = c.Language,
            CoverUrl = c.CoverUrl != null && LibraryImageService.IsAllowed(c.CoverUrl) ? LibraryImageService.ProxyUrl(baseUrl, c.CoverUrl, "original") : null,
            DurationMs = c.DurationMs,
            Link = c.Link,
            Score = score == null ? null : Math.Round(score.Value, 3)
        };

        #endregion

        #region Progress and bookmarks

        public async Task<AudiobookProgress?> SetProgressAsync(string id, AudiobookProgressRequest request)
        {
            var book = await _db.GetBook(id);
            if (book == null) return null;
            var p = await _db.GetProgress(id) ?? new AudiobookProgress { Id = id, StartedAt = DateTime.UtcNow };
            var duration = request.DurationMs is > 0 ? request.DurationMs.Value : book.DurationMs > 0 ? book.DurationMs : p.DurationMs;
            p.DurationMs = duration;
            p.PositionMs = Math.Max(0, duration > 0 ? Math.Min(request.PositionMs, duration) : request.PositionMs);
            var finished = request.Finished ?? (duration > 0 && duration - p.PositionMs <= FinishedMarginMs);
            if (finished && !p.Finished) p.FinishedAt = DateTime.UtcNow;
            // Listening again from the start keeps the book finished until the client says otherwise
            if (!finished && p.Finished && request.Finished == null && p.PositionMs < 60_000) finished = true;
            p.Finished = finished;
            if (!finished) p.FinishedAt = null;
            if (request.Speed is > 0) p.Speed = Math.Clamp(request.Speed.Value, 0.5, 3.5);
            p.LastPlayedAt = DateTime.UtcNow;
            await _db.UpsertProgress(p);
            return p;
        }

        public async Task<AudiobookProgress?> SetFinishedAsync(string id, bool finished)
        {
            var book = await _db.GetBook(id);
            if (book == null) return null;
            var p = await _db.GetProgress(id) ?? new AudiobookProgress { Id = id, StartedAt = DateTime.UtcNow };
            p.DurationMs = book.DurationMs > 0 ? book.DurationMs : p.DurationMs;
            p.Finished = finished;
            p.FinishedAt = finished ? DateTime.UtcNow : null;
            p.PositionMs = finished ? p.DurationMs : 0;
            p.LastPlayedAt = DateTime.UtcNow;
            await _db.UpsertProgress(p);
            return p;
        }

        /// <summary>Forgets the position (bookmarks stay).</summary>
        public async Task<bool> ResetProgressAsync(string id)
        {
            var p = await _db.GetProgress(id);
            if (p == null) return await _db.GetBook(id) != null;
            p.PositionMs = 0;
            p.Finished = false;
            p.FinishedAt = null;
            await _db.UpsertProgress(p);
            return true;
        }

        public async Task<AudiobookBookmark?> AddBookmarkAsync(string id, AudiobookBookmarkRequest request)
        {
            var book = await _db.GetBook(id);
            if (book == null) return null;
            var p = await _db.GetProgress(id) ?? new AudiobookProgress { Id = id, DurationMs = book.DurationMs, StartedAt = DateTime.UtcNow, LastPlayedAt = DateTime.UtcNow };
            var bookmark = new AudiobookBookmark { PositionMs = Math.Max(0, request.PositionMs), Note = Blank(request.Note) };
            p.Bookmarks.Add(bookmark);
            await _db.UpsertProgress(p);
            return bookmark;
        }

        public async Task<AudiobookBookmark?> UpdateBookmarkAsync(string id, string bookmarkId, string? note)
        {
            var p = await _db.GetProgress(id);
            var bookmark = p?.Bookmarks.FirstOrDefault(b => b.Id == bookmarkId);
            if (bookmark == null) return null;
            bookmark.Note = Blank(note);
            await _db.UpsertProgress(p!);
            return bookmark;
        }

        public async Task<bool> DeleteBookmarkAsync(string id, string bookmarkId)
        {
            var p = await _db.GetProgress(id);
            if (p == null || p.Bookmarks.RemoveAll(b => b.Id == bookmarkId) == 0) return false;
            await _db.UpsertProgress(p);
            return true;
        }

        private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim()[..Math.Min(s.Trim().Length, 500)];

        #endregion

        #region Identification

        /// <summary>Searches the enabled providers. With a book, candidates are scored against its names.</summary>
        public async Task<List<ApiBookCandidateDto>> SearchAsync(string? query, string? author, string? provider, string? bookId, string baseUrl, CancellationToken ct)
        {
            Audiobook? book = bookId == null ? null : await _db.GetBook(bookId);
            var title = string.IsNullOrWhiteSpace(query) ? book?.ParsedTitle : query.Trim();
            if (string.IsNullOrWhiteSpace(title)) return new List<ApiBookCandidateDto>();
            author = string.IsNullOrWhiteSpace(author) ? (string.IsNullOrWhiteSpace(query) ? book?.ParsedAuthor : null) : author.Trim();
            var parsed = new ParsedBook { Title = title, Author = author };

            var providers = _providers.GetEnabled().Where(p => provider == null || p.Id.Equals(provider, StringComparison.OrdinalIgnoreCase)).ToList();
            var tasks = providers.Select(async p =>
            {
                try
                {
                    var found = (await p.SearchAsync(title, author, ct)).ToList();
                    if (found.Count == 0 && author != null) found = (await p.SearchAsync(title, null, ct)).ToList();
                    return found;
                }
                catch (ProviderException)
                {
                    return new List<BookCandidate>();
                }
            }).ToList();
            var results = await Task.WhenAll(tasks);
            return results.SelectMany(r => r.Take(10))
                .Select(c => (Candidate: c, Score: AudiobookMatcher.Score(parsed, c)))
                .OrderByDescending(x => x.Score)
                .Select(x => ToCandidate(x.Candidate, baseUrl, x.Score))
                .ToList();
        }

        /// <summary>Sets the book to a provider entry chosen by hand; scans never change it again.</summary>
        public async Task<Audiobook?> IdentifyAsync(string id, string providerId, string itemId, CancellationToken ct)
        {
            var book = await _db.GetBook(id);
            if (book == null) return null;
            var provider = _providers.Get(providerId) ?? throw new ProviderException($"Provider '{providerId}' is not enabled");
            var candidate = await provider.GetAsync(itemId, ct) ?? throw new ProviderException($"{provider.Descriptor.Name} has no book with id {itemId}");
            AudiobookMatcher.Clear(book);
            AudiobookMatcher.Apply(book, candidate, true);
            if (book.Narrators.Count == 0 && book.ParsedNarrator != null) book.Narrators.Add(book.ParsedNarrator);
            book.Status = LibraryFileStatus.Matched;
            book.Confidence = 1;
            book.MatchSource = LibraryMatchSource.Manual;
            book.Locked = true;
            book.Error = null;
            book.MetadataFetchedAt = DateTime.UtcNow;
            book.SortTitle = MediaNameParser.SortTitle(book.Title);
            await _db.UpsertBook(book);
            return book;
        }

        /// <summary>Back to the names and to automatic identification on the next scan.</summary>
        public async Task<Audiobook?> UnidentifyAsync(string id)
        {
            var book = await _db.GetBook(id);
            if (book == null) return null;
            AudiobookMatcher.Clear(book);
            book.Status = LibraryFileStatus.Unmatched;
            book.MatchSource = LibraryMatchSource.Auto;
            book.Locked = false;
            await _db.UpsertBook(book);
            return book;
        }

        public async Task<Audiobook?> SetIgnoredAsync(string id, bool ignored)
        {
            var book = await _db.GetBook(id);
            if (book == null) return null;
            if (ignored)
            {
                book.Status = LibraryFileStatus.Ignored;
                book.Locked = true;
                book.MatchSource = LibraryMatchSource.Manual;
            }
            else
            {
                book.Locked = false;
                book.MatchSource = LibraryMatchSource.Auto;
                book.Status = book.Provider != null ? LibraryFileStatus.Review : LibraryFileStatus.Unmatched;
            }
            await _db.UpsertBook(book);
            return book;
        }

        /// <summary>
        /// Reads the files again (durations, chapters) and the metadata: from the same
        /// provider entry when the book is identified, else with a new search.
        /// </summary>
        public async Task<Audiobook?> RefreshAsync(string id, CancellationToken ct)
        {
            var book = await _db.GetBook(id);
            if (book == null) return null;
            await _scan.ReadDetailsAsync(book, ct);
            if (book.Status == LibraryFileStatus.Ignored)
            {
                // Nothing to identify
            }
            else if (book.Provider != null && book.ProviderId != null && _providers.Get(book.Provider) is { } provider)
            {
                var candidate = await provider.GetAsync(book.ProviderId, ct);
                if (candidate != null)
                {
                    var (status, confidence, source, locked) = (book.Status, book.Confidence, book.MatchSource, book.Locked);
                    AudiobookMatcher.Clear(book);
                    AudiobookMatcher.Apply(book, candidate, true);
                    (book.Status, book.Confidence, book.MatchSource, book.Locked) = (status, confidence, source, locked);
                    book.MetadataFetchedAt = DateTime.UtcNow;
                }
            }
            else if (!book.Locked)
            {
                var parsed = new ParsedBook { Title = book.ParsedTitle, Author = book.ParsedAuthor, Narrator = book.ParsedNarrator, Series = book.ParsedSeries, Sequence = book.ParsedSequence, Year = book.ParsedYear };
                var matches = new List<(IBookProvider, BookMatch)>();
                foreach (var p in _providers.GetEnabled())
                {
                    try
                    {
                        if (await AudiobookScanService.FindAsync(p, parsed, ct) is { } m) matches.Add((p, m));
                    }
                    catch (ProviderException)
                    {
                        // The others may know it
                    }
                }
                await _scan.ApplyMatchesAsync(book, matches, ct);
            }
            if (book.Chapters.Count == 0 && book.DurationMs > 0)
                book.Chapters = new List<AudiobookChapter> { new() { Title = book.Title, StartMs = 0, EndMs = book.DurationMs } };
            book.SortTitle = MediaNameParser.SortTitle(book.Title);
            await _db.UpsertBook(book);
            return book;
        }

        #endregion
    }
}
