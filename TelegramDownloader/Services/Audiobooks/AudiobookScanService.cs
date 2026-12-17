using System.Collections.Concurrent;
using TelegramDownloader.Data;
using TelegramDownloader.Data.db;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Audiobooks;
using TelegramDownloader.Models.Library;
using TelegramDownloader.Services.Audio;
using TelegramDownloader.Services.Library;

namespace TelegramDownloader.Services.Audiobooks
{
    /// <summary>
    /// Finds the audiobooks of the channel indexes (see <see cref="AudiobookGrouper"/>),
    /// reads what Telegram knows of their files (durations, titles, embedded chapters)
    /// and identifies them with the enabled book providers. One scan at a time;
    /// incremental unless forced; books identified by hand are never re-identified.
    /// </summary>
    public class AudiobookScanService : IHostedService
    {
        /// <summary>Books processed at the same time.</summary>
        public const int BookParallelism = 3;
        /// <summary>Files of a book whose embedded chapters are read; more files means one chapter per file.</summary>
        public const int MaxFilesWithChapters = 12;
        /// <summary>Most 512 KB blocks read from one file to find its chapters.</summary>
        public const int ChapterReadBudget = 40;
        private static readonly TimeSpan SaveStateInterval = TimeSpan.FromSeconds(2);

        private readonly ILibraryDbService _lib;
        private readonly IAudiobookDbService _db;
        private readonly IBookProviderSource _providers;
        private readonly AudnexusClient _audnexus;
        private readonly ITelegramService _telegram;
        private readonly ILogger<AudiobookScanService> _logger;
        private readonly object _sync = new();
        private readonly ConcurrentQueue<string> _pending = new();
        private CancellationTokenSource? _cts;

        public AudiobookScanService(ILibraryDbService lib, IAudiobookDbService db, IBookProviderSource providers, AudnexusClient audnexus,
            ITelegramService telegram, ILogger<AudiobookScanService> logger)
        {
            _lib = lib;
            _db = db;
            _providers = providers;
            _audnexus = audnexus;
            _telegram = telegram;
            _logger = logger;
        }

        public AudiobookScanState? Current { get; private set; }
        public bool IsRunning => Current?.Running == true;

        #region Hosted service

        public async Task StartAsync(CancellationToken cancellationToken)
        {
            try
            {
                await _db.EnsureIndexes();
                var state = await _db.GetScanState();
                if (state is { Running: true })
                {
                    state.Running = false;
                    state.FinishedAt = DateTime.UtcNow;
                    state.Error ??= "Interrupted by a server restart";
                    await _db.SaveScanState(state);
                }
                Current = state;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Audiobook storage is not available yet");
            }
            FileService.ChannelRefreshed += OnChannelRefreshed;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            FileService.ChannelRefreshed -= OnChannelRefreshed;
            Cancel();
            return Task.CompletedTask;
        }

        private void OnChannelRefreshed(string channelId)
        {
            var config = GeneralConfigStatic.config;
            if (!config.AudiobooksEnabled || !config.AudiobookAutoScan) return;
            if (!LibraryScanService.IsChannelSelected(config, channelId)) return;
            lock (_sync)
            {
                if (Start(channelId, false, out _)) return;
                if (IsRunning && !_pending.Contains(channelId)) _pending.Enqueue(channelId);
            }
        }

        #endregion

        #region Start / cancel

        public bool Start(string? channelId, bool force, out string? error)
        {
            error = null;
            lock (_sync)
            {
                if (IsRunning)
                {
                    error = "An audiobook scan is already running";
                    return false;
                }
                var state = new AudiobookScanState
                {
                    Running = true,
                    StartedAt = DateTime.UtcNow,
                    Scope = string.IsNullOrWhiteSpace(channelId) ? "all" : channelId.Trim(),
                    Force = force
                };
                Current = state;
                _cts = new CancellationTokenSource();
                var ct = _cts.Token;
                _ = Task.Run(() => RunAsync(state, ct), CancellationToken.None);
                return true;
            }
        }

        public void Cancel()
        {
            lock (_sync) _cts?.Cancel();
        }

        public async Task<AudiobookScanState?> GetStateAsync() => Current ?? await _db.GetScanState();

        private async Task RunAsync(AudiobookScanState state, CancellationToken ct)
        {
            try
            {
                var config = GeneralConfigStatic.config;
                var all = state.Scope == "all";
                var channels = all
                    ? LibraryScanService.SelectChannels(config, await _lib.GetChannelDatabaseNames())
                    : new List<string> { state.Scope };
                await ScanAsync(state, channels, ct, forgetOthers: all);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Audiobook scan failed");
                state.Error ??= ex.Message;
                state.Running = false;
                state.FinishedAt = DateTime.UtcNow;
                try { await _db.SaveScanState(state); } catch { }
            }
            finally
            {
                lock (_sync)
                {
                    _cts?.Dispose();
                    _cts = null;
                }
                if (_pending.TryDequeue(out var next))
                    lock (_sync) Start(next, false, out _);
            }
        }

        #endregion

        #region Scan

        private sealed class Work
        {
            public required Audiobook Book { get; init; }
            public required ParsedBook Parsed { get; init; }
            public bool IsNew { get; init; }
            public bool ReadDetails { get; init; }
            public bool Identify { get; init; }
        }

        private sealed class ScanRun
        {
            public required AudiobookScanState State { get; init; }
            public object Gate { get; } = new();
            public ConcurrentDictionary<string, string> Excluded { get; } = new(StringComparer.OrdinalIgnoreCase);
            public DateTime LastSave { get; set; } = DateTime.UtcNow;
            public void Update(Action<AudiobookScanState> change)
            {
                lock (Gate) change(State);
            }
        }

        /// <param name="forgetOthers">
        /// Whether <paramref name="channels"/> are all the channels of the library:
        /// the books of any other channel (deleted, left, its index dropped or
        /// no longer chosen) are forgotten.
        /// </param>
        public async Task ScanAsync(AudiobookScanState state, List<string> channels, CancellationToken ct, bool forgetOthers = false)
        {
            var run = new ScanRun { State = state };
            state.ChannelsTotal = channels.Count;
            await _db.SaveScanState(state);
            try
            {
                if (forgetOthers)
                {
                    var keep = channels.Select(c => long.TryParse(c, out var id) ? id : 0).ToHashSet();
                    foreach (var channelId in (await _db.GetBookChannelIds()).Where(c => !keep.Contains(c)))
                    {
                        var removed = await ForgetChannelAsync(channelId);
                        run.Update(st => st.BooksRemoved += removed);
                    }
                }
                var work = new List<Work>();
                foreach (var channel in channels)
                {
                    ct.ThrowIfCancellationRequested();
                    run.Update(st => st.CurrentChannel = channel);
                    try
                    {
                        work.AddRange(await FindChangesAsync(channel, state.Force, run));
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogError(ex, "Audiobook scan of channel {Channel} failed", channel);
                        run.Update(st => st.Failed++);
                    }
                    run.Update(st => st.ChannelsScanned++);
                }
                run.Update(st => st.BooksToProcess = work.Count);
                await Parallel.ForEachAsync(work, new ParallelOptions { MaxDegreeOfParallelism = BookParallelism, CancellationToken = ct }, async (item, token) =>
                {
                    try
                    {
                        await ProcessAsync(item, run, token);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogWarning(ex, "Could not process the audiobook '{Title}'", item.Book.ParsedTitle);
                        run.Update(st => st.Failed++);
                    }
                    run.Update(st => st.BooksProcessed++);
                    await SaveProgressAsync(run);
                });
                if (!run.Excluded.IsEmpty)
                    state.Error = string.Join(" ", run.Excluded.Values);
            }
            catch (OperationCanceledException)
            {
                state.Cancelled = true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Audiobook scan failed");
                state.Error = ex.Message;
            }
            finally
            {
                state.Running = false;
                state.CurrentChannel = null;
                state.FinishedAt = DateTime.UtcNow;
                await _db.SaveScanState(state);
                _logger.LogInformation("Audiobook scan finished: {Found} books, {Matched} matched, {Review} to review, {Unmatched} unmatched, {Failed} failed",
                    state.BooksFound, state.Matched, state.Review, state.Unmatched, state.Failed);
            }
        }

        private async Task SaveProgressAsync(ScanRun run)
        {
            AudiobookScanState? copy = null;
            lock (run.Gate)
            {
                if (DateTime.UtcNow - run.LastSave < SaveStateInterval) return;
                run.LastSave = DateTime.UtcNow;
                copy = run.State.Clone();
            }
            try { await _db.SaveScanState(copy); } catch (Exception ex) { _logger.LogDebug(ex, "Could not save the audiobook scan progress"); }
        }

        /// <summary>
        /// Forgets the books of a channel that is gone (deleted, left or its
        /// index dropped), with their listening progress. Returns the books removed.
        /// </summary>
        public async Task<int> ForgetChannelAsync(long channelId)
        {
            var books = await _db.GetBooksByChannel(channelId);
            if (books.Count == 0) return 0;
            await _db.DeleteBooks(books.Select(b => b.Id));
            foreach (var book in books) await _db.DeleteProgress(book.Id);
            _logger.LogInformation("Audiobooks: forgot {Count} books of channel {Channel}, which is no longer in the library", books.Count, channelId);
            return books.Count;
        }

        /// <summary>Groups the audio files of a channel in books, drops the books that are gone and returns what has to be read or identified.</summary>
        private async Task<List<Work>> FindChangesAsync(string channelId, bool force, ScanRun run)
        {
            var result = new List<Work>();
            if (!long.TryParse(channelId, out var chId)) return result;
            var config = GeneralConfigStatic.config;
            var docs = (await _lib.GetChannelVideos(channelId, AudiobookNames.AudioExtensions))
                .Where(d => d.IsFile && AudiobookNames.IsAudio(d.Type) && LibraryScanService.IsTopicSelected(config, chId, d.TopicId))
                .ToList();
            var groups = AudiobookGrouper.Group(config, chId, docs);
            var existing = (await _db.GetBooksByChannel(chId)).GroupBy(b => b.GroupKey, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            run.Update(st => st.BooksFound += groups.Count);

            var present = groups.Select(g => g.GroupKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var gone = existing.Values.Where(b => !present.Contains(b.GroupKey)).ToList();
            if (gone.Count > 0)
            {
                await _db.DeleteBooks(gone.Select(b => b.Id));
                foreach (var book in gone) await _db.DeleteProgress(book.Id);
                run.Update(st => st.BooksRemoved += gone.Count);
            }

            foreach (var group in groups)
            {
                existing.TryGetValue(group.GroupKey, out var old);
                var book = old ?? new Audiobook { ChannelId = chId, GroupKey = group.GroupKey, CreatedAt = DateTime.UtcNow };
                var tracksChanged = SetTracks(book, group);
                var parsed = AudiobookNames.Parse(group.Name, group.Context);
                var nameChanged = book.ParsedTitle != parsed.Title || book.ParsedAuthor != (parsed.Author ?? parsed.Context);
                book.FolderPath = group.FolderPath;
                book.ParsedTitle = parsed.Title;
                book.ParsedAuthor = parsed.Author ?? parsed.Context;
                book.ParsedNarrator = parsed.Narrator;
                book.ParsedSeries = parsed.Series;
                book.ParsedSequence = parsed.Sequence;
                book.ParsedYear = parsed.Year;
                if (old == null)
                    AudiobookMatcher.Clear(book);

                var readDetails = old == null || tracksChanged || !book.DetailsRead || force;
                var identify = !book.Locked && (old == null || force || nameChanged || book.Status == LibraryFileStatus.Unmatched);
                if (!readDetails && !identify)
                {
                    if (old != null && (tracksChanged || nameChanged)) await _db.UpsertBook(book);
                    continue;
                }
                result.Add(new Work { Book = book, Parsed = parsed, IsNew = old == null, ReadDetails = readDetails, Identify = identify });
            }
            return result;
        }

        /// <summary>Puts the files of the group as the tracks of the book, keeping what was read of them. True when they changed.</summary>
        public static bool SetTracks(Audiobook book, BookGroup group)
        {
            var old = book.Tracks.ToDictionary(t => t.FileId);
            var tracks = group.Files.Select(f =>
            {
                old.TryGetValue(f.Id, out var known);
                var same = known != null && known.Size == f.Size;
                return new AudiobookTrack
                {
                    FileId = f.Id,
                    MessageId = f.MessageId,
                    IsSplit = f.isSplit,
                    FileName = f.Name ?? string.Empty,
                    Type = f.Type ?? Path.GetExtension(f.Name ?? string.Empty),
                    FolderPath = LibraryFolderRules.Normalize(f.FilterPath),
                    Size = f.Size,
                    DurationMs = same ? known!.DurationMs : 0,
                    Title = same ? known!.Title : null,
                    HasCover = same && known!.HasCover
                };
            }).ToList();
            var changed = tracks.Count != book.Tracks.Count
                          || tracks.Zip(book.Tracks).Any(p => p.First.FileId != p.Second.FileId || p.First.Size != p.Second.Size || p.First.FileName != p.Second.FileName);
            book.Tracks = tracks;
            book.Size = tracks.Sum(t => t.Size);
            book.FileDate = group.Files.Count > 0 ? group.Files.Max(f => f.DateCreated) : book.FileDate;
            book.DurationMs = tracks.Sum(t => t.DurationMs);
            return changed;
        }

        private async Task ProcessAsync(Work work, ScanRun run, CancellationToken ct)
        {
            var book = work.Book;
            book.ScannedAt = DateTime.UtcNow;
            if (work.ReadDetails)
                await ReadDetailsAsync(book, ct);

            if (work.Identify)
            {
                book.Error = null;
                try
                {
                    await IdentifyAsync(book, work.Parsed, run, ct);
                }
                catch (ProviderException ex)
                {
                    book.Error = ex.Message;
                    run.Update(st => st.Failed++);
                }
            }

            if (book.Asin != null && (book.ChapterSource == ChapterSource.None || (book.ChapterSource == ChapterSource.Files && book.Tracks.Count == 1)))
                await TryAudnexusAsync(book, ct);

            if (book.Chapters.Count == 0 && book.DurationMs > 0)
                book.Chapters = new List<AudiobookChapter> { new() { Title = book.Title, StartMs = 0, EndMs = book.DurationMs } };
            book.SortTitle = MediaNameParser.SortTitle(book.Title);
            await _db.UpsertBook(book);
            run.Update(st =>
            {
                if (work.IsNew) st.BooksNew++;
                if (!work.Identify) return;
                if (book.Status == LibraryFileStatus.Matched) st.Matched++;
                else if (book.Status == LibraryFileStatus.Review) st.Review++;
                else if (book.Status == LibraryFileStatus.Unmatched) st.Unmatched++;
            });
        }

        #endregion

        #region File details

        /// <summary>
        /// Durations, titles and covers of the tracks from Telegram, and the chapters:
        /// those stored in the files, else one per file. Nothing is downloaded but
        /// the pieces of the files the chapters are in.
        /// </summary>
        public async Task ReadDetailsAsync(Audiobook book, CancellationToken ct)
        {
            if (!_telegram.checkUserLogin())
            {
                // Without a session nothing can be read: the next scan tries again
                book.DetailsRead = false;
                book.Chapters = FileChapters(book);
                book.ChapterSource = book.Tracks.Count > 1 ? ChapterSource.Files : ChapterSource.None;
                return;
            }

            var messages = new Dictionary<int, TL.Message>();
            var ids = book.Tracks.Where(t => t.MessageId is > 0).Select(t => t.MessageId!.Value).Distinct().ToList();
            foreach (var chunk in ids.Chunk(100))
            {
                try
                {
                    foreach (var m in await _telegram.getMessagesById(book.ChannelId, chunk))
                        messages[m.id] = m;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogDebug(ex, "Could not read the messages of '{Title}'", book.ParsedTitle);
                }
            }

            var embedded = new Dictionary<string, List<AudiobookChapter>>();
            var readChapters = book.Tracks.Count <= MaxFilesWithChapters;
            foreach (var track in book.Tracks)
            {
                ct.ThrowIfCancellationRequested();
                if (track.MessageId is not int id || !messages.TryGetValue(id, out var message)) continue;
                var attributes = AudioAttributes.From(message);
                if (attributes.Duration is int seconds && !track.IsSplit) track.DurationMs = seconds * 1000L;
                track.Title = attributes.Title;
                track.HasCover = attributes.HasCover;

                if (!readChapters || track.IsSplit || !ChapterReader.CanRead(track.Type)) continue;
                try
                {
                    var reader = new RangeReader(track.Size, (offset, count, token) => _telegram.DownloadFileStream(message, offset, count)) { Budget = ChapterReadBudget };
                    var found = await ChapterReader.ReadAsync(reader, track.Type, ct);
                    if (found == null) continue;
                    if (track.DurationMs <= 0 && found.DurationMs > 0) track.DurationMs = found.DurationMs;
                    if (found.Chapters.Count > 0) embedded[track.FileId] = found.Chapters;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogDebug(ex, "Could not read the chapters of {File}", track.FileName);
                }
            }

            book.DurationMs = book.Tracks.Sum(t => t.DurationMs);
            var useful = embedded.Values.Any(c => c.Count > 1) || (embedded.Count > 0 && book.Tracks.Count > 1);
            if (useful)
            {
                book.Chapters = Combine(book, embedded);
                book.ChapterSource = ChapterSource.Embedded;
            }
            else
            {
                book.Chapters = FileChapters(book);
                book.ChapterSource = book.Tracks.Count > 1 ? ChapterSource.Files : ChapterSource.None;
            }
            book.DetailsRead = true;
        }

        /// <summary>One chapter per file, on the book timeline.</summary>
        public static List<AudiobookChapter> FileChapters(Audiobook book)
        {
            if (book.Tracks.Count <= 1) return new List<AudiobookChapter>();
            var result = new List<AudiobookChapter>();
            long start = 0;
            for (int i = 0; i < book.Tracks.Count; i++)
            {
                var t = book.Tracks[i];
                var title = !string.IsNullOrWhiteSpace(t.Title) && !book.Tracks.All(x => x.Title == t.Title) ? t.Title! : AudiobookNames.ChapterTitleFromFile(t.FileName, i);
                result.Add(new AudiobookChapter { Title = title, StartMs = start, EndMs = start + t.DurationMs });
                start += t.DurationMs;
            }
            return result;
        }

        /// <summary>The chapters of every file one after the other; a file without chapters is one chapter.</summary>
        public static List<AudiobookChapter> Combine(Audiobook book, IReadOnlyDictionary<string, List<AudiobookChapter>> embedded)
        {
            var result = new List<AudiobookChapter>();
            long offset = 0;
            for (int i = 0; i < book.Tracks.Count; i++)
            {
                var t = book.Tracks[i];
                if (embedded.TryGetValue(t.FileId, out var chapters) && chapters.Count > 0)
                {
                    foreach (var c in chapters)
                        result.Add(new AudiobookChapter { Title = c.Title, StartMs = offset + c.StartMs, EndMs = offset + Math.Max(c.EndMs, c.StartMs) });
                }
                else
                {
                    result.Add(new AudiobookChapter { Title = AudiobookNames.ChapterTitleFromFile(t.FileName, i), StartMs = offset, EndMs = offset + t.DurationMs });
                }
                offset += t.DurationMs;
            }
            return result;
        }

        /// <summary>The Audible edition chapters, when its runtime is the one of the files.</summary>
        private async Task TryAudnexusAsync(Audiobook book, CancellationToken ct)
        {
            try
            {
                var found = await _audnexus.GetChaptersAsync(book.Asin!, AudibleProvider.NormalizeRegion(GeneralConfigStatic.config.AudibleRegion), ct);
                if (found == null || found.Value.Chapters.Count < 2) return;
                var runtime = found.Value.RuntimeMs;
                if (book.DurationMs <= 0 || Math.Abs(runtime - book.DurationMs) > Math.Max(60_000, book.DurationMs * 0.02)) return;
                book.Chapters = found.Value.Chapters;
                ChapterReader.Close(book.Chapters, book.DurationMs);
                book.ChapterSource = ChapterSource.Audnexus;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Audnexus has no chapters for {Asin}", book.Asin);
            }
        }

        #endregion

        #region Identification

        private static bool IsRefusal(Exception ex) => ex is ProviderException { StatusCode: 401 or 403 or 429 };

        /// <summary>Asks every enabled provider; the best match sets the book, the other good ones fill its gaps.</summary>
        private async Task IdentifyAsync(Audiobook book, ParsedBook parsed, ScanRun run, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(parsed.Title))
            {
                book.Status = LibraryFileStatus.Unmatched;
                return;
            }
            var matches = new List<(IBookProvider Provider, BookMatch Match)>();
            foreach (var provider in _providers.GetEnabled())
            {
                if (run.Excluded.ContainsKey(provider.Id)) continue;
                try
                {
                    var match = await FindAsync(provider, parsed, ct);
                    if (match != null) matches.Add((provider, match));
                }
                catch (ProviderException ex) when (IsRefusal(ex) || ex.StatusCode == null)
                {
                    // A provider that refuses or is down is left out of the rest of the scan
                    if (run.Excluded.TryAdd(provider.Id, $"{ex.Message}. The scan went on without {provider.Descriptor.Name}."))
                        _logger.LogWarning("Audiobook scan: {Provider} is left out: {Error}", provider.Id, ex.Message);
                }
            }
            await ApplyMatchesAsync(book, matches, ct);
        }

        public static async Task<BookMatch?> FindAsync(IBookProvider provider, ParsedBook parsed, CancellationToken ct)
        {
            var author = parsed.Author ?? parsed.Context;
            var candidates = await provider.SearchAsync(parsed.Title, author, ct);
            var best = AudiobookMatcher.Best(parsed, candidates);
            if ((best == null || best.Score < LibraryMatcher.MatchedThreshold) && author != null)
            {
                // The folder above may be a series and not the author, or the parts may go the other way round
                var loose = AudiobookMatcher.Best(parsed, await provider.SearchAsync(parsed.Title, null, ct));
                if (loose != null && (best == null || loose.Score > best.Score)) best = loose;
                if (parsed.Author != null && (best == null || best.Score < LibraryMatcher.MatchedThreshold))
                {
                    var swapped = AudiobookMatcher.Best(parsed, await provider.SearchAsync(parsed.Author, parsed.Title, ct));
                    if (swapped != null && (best == null || swapped.Score > best.Score)) best = swapped;
                }
            }
            return best;
        }

        /// <summary>Sets the book from the matches found, or back to its names when none is good enough.</summary>
        public async Task ApplyMatchesAsync(Audiobook book, List<(IBookProvider Provider, BookMatch Match)> matches, CancellationToken ct)
        {
            var best = matches.OrderByDescending(m => m.Match.Score).FirstOrDefault();
            AudiobookMatcher.Clear(book);
            if (best.Match == null || best.Match.Score < LibraryMatcher.ReviewThreshold)
            {
                book.Status = LibraryFileStatus.Unmatched;
                book.MatchSource = LibraryMatchSource.Auto;
                return;
            }
            var primary = await DetailedAsync(best.Provider, best.Match.Candidate, ct);
            AudiobookMatcher.Apply(book, primary, true);
            foreach (var (provider, match) in matches.Where(m => m.Provider != best.Provider && m.Match.Score >= 0.75).OrderByDescending(m => m.Match.Score))
                AudiobookMatcher.Apply(book, match.Candidate, false);
            if (book.Description == null)
                foreach (var (provider, match) in matches.Where(m => m.Provider != best.Provider && m.Match.Score >= 0.75))
                {
                    var detailed = await DetailedAsync(provider, match.Candidate, ct);
                    AudiobookMatcher.Apply(book, detailed, false);
                    if (book.Description != null) break;
                }
            if (book.Narrators.Count == 0 && book.ParsedNarrator != null) book.Narrators.Add(book.ParsedNarrator);
            if (book.Series.Count == 0 && book.ParsedSeries != null)
                book.Series.Add(new AudiobookSeriesRef { Name = book.ParsedSeries, Sequence = book.ParsedSequence });
            book.Status = best.Match.Status;
            book.Confidence = best.Match.Score;
            book.MatchSource = LibraryMatchSource.Auto;
            book.MetadataFetchedAt = DateTime.UtcNow;
        }

        /// <summary>The candidate with the details only its own page has (Open Library descriptions).</summary>
        public async Task<BookCandidate> DetailedAsync(IBookProvider provider, BookCandidate candidate, CancellationToken ct)
        {
            if (candidate.Description != null) return candidate;
            try
            {
                var full = await provider.GetAsync(candidate.ProviderId, ct);
                if (full == null) return candidate;
                full.Description ??= candidate.Description;
                full.CoverUrl ??= candidate.CoverUrl;
                if (full.Authors.Count == 0) full.Authors = candidate.Authors;
                return full;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "{Provider} has no details for {Id}", provider.Id, candidate.ProviderId);
                return candidate;
            }
        }

        #endregion
    }
}
