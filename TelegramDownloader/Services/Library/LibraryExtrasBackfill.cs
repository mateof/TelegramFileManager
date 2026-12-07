using TelegramDownloader.Data.db;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Library;

namespace TelegramDownloader.Services.Library
{
    /// <summary>
    /// Gets the extras (cast and crew, trailers, collection, recommendations,
    /// age ratings) of the items identified before they existed, or with an
    /// older <see cref="LibraryExtras.Version"/>: one TMDB request per item, a
    /// few per second, while no scan runs. New items get them from the scan.
    /// Needs TMDB enabled; items TMDB does not know are marked so they are not
    /// asked again.
    /// </summary>
    public class LibraryExtrasBackfill : BackgroundService
    {
        public const int BatchSize = 50;
        private static readonly TimeSpan StartDelay = TimeSpan.FromMinutes(1);
        private static readonly TimeSpan IdleDelay = TimeSpan.FromMinutes(30);
        private static readonly TimeSpan Gap = TimeSpan.FromMilliseconds(250);

        private readonly ILibraryDbService _lib;
        private readonly IMetadataProviderSource _providers;
        private readonly LibraryScanService _scan;
        private readonly ILogger<LibraryExtrasBackfill> _logger;
        private readonly SemaphoreSlim _wake = new(0, 1);
        // Items that failed in this run of the server: tried again after a restart
        private readonly HashSet<string> _failed = new();

        public LibraryExtrasBackfill(ILibraryDbService lib, IMetadataProviderSource providers, LibraryScanService scan, ILogger<LibraryExtrasBackfill> logger)
        {
            _lib = lib;
            _providers = providers;
            _scan = scan;
            _logger = logger;
        }

        public override Task StartAsync(CancellationToken cancellationToken)
        {
            _scan.ScanFinished += OnScanFinished;
            return base.StartAsync(cancellationToken);
        }

        public override Task StopAsync(CancellationToken cancellationToken)
        {
            _scan.ScanFinished -= OnScanFinished;
            return base.StopAsync(cancellationToken);
        }

        private void OnScanFinished(IReadOnlyCollection<string> _) => Wake();

        /// <summary>Starts a pass now instead of at the next interval.</summary>
        public void Wake()
        {
            if (_wake.CurrentCount == 0)
            {
                try { _wake.Release(); } catch (SemaphoreFullException) { }
            }
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                await Task.Delay(StartDelay, stoppingToken);
                while (!stoppingToken.IsCancellationRequested)
                {
                    try
                    {
                        await RunPassAsync(stoppingToken);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogWarning(ex, "Library extras: the pass stopped");
                    }
                    await _wake.WaitAsync(IdleDelay, stoppingToken);
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        /// <summary>Fills every item that needs it. Returns how many were updated.</summary>
        public async Task<int> RunPassAsync(CancellationToken ct)
        {
            int updated = 0;
            while (!ct.IsCancellationRequested)
            {
                if (!GeneralConfigStatic.config.LibraryEnabled || _scan.IsRunning)
                    return updated;
                var tmdb = _providers.Get(TmdbProvider.ProviderId);
                if (tmdb == null)
                    return updated;

                var batch = (await _lib.GetItemsNeedingExtras(LibraryExtras.Version, BatchSize + _failed.Count))
                    .Where(i => !_failed.Contains(i.Id)).Take(BatchSize).ToList();
                if (batch.Count == 0)
                    return updated;
                if (updated == 0)
                    _logger.LogInformation("Library extras: getting the cast, trailers and collections of the titles that do not have them");

                foreach (var item in batch)
                {
                    if (ct.IsCancellationRequested || _scan.IsRunning)
                        return updated;
                    try
                    {
                        if (await FillAsync(tmdb, item, ct))
                            updated++;
                    }
                    catch (ProviderException ex) when (ex.StatusCode is 401 or 403)
                    {
                        _logger.LogWarning("Library extras: TMDB rejected the key; stopping");
                        return updated;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _failed.Add(item.Id);
                        _logger.LogDebug(ex, "Library extras: '{Title}' failed", item.Title);
                    }
                    await Task.Delay(Gap, ct);
                }
                _logger.LogInformation("Library extras: {Count} titles updated", updated);
            }
            return updated;
        }

        /// <summary>Gets the extras of one item. False when TMDB does not know it (it is marked as done).</summary>
        public async Task<bool> FillAsync(IMetadataProvider tmdb, LibraryItem item, CancellationToken ct)
        {
            var tmdbId = item.TmdbId;
            if (tmdbId == null && item.ImdbId is string imdb)
                tmdbId = (await tmdb.FindByImdbAsync(imdb, item.Kind, ct))?.ProviderId;
            var full = tmdbId == null ? null : await tmdb.GetItemAsync(item.Kind, tmdbId, ct);
            if (full == null)
            {
                // Nothing to get: do not ask again until the extras change version
                item.ExtrasVersion = LibraryExtras.Version;
                await _lib.UpdateItemExtras(item);
                return false;
            }
            TmdbProvider.CopyExtras(full, item);
            // Done even when TMDB has nothing more to say about it
            item.ExtrasVersion = LibraryExtras.Version;
            item.ExternalIds["tmdb"] = tmdbId!;
            await _lib.UpdateItemExtras(item);
            return true;
        }
    }
}
