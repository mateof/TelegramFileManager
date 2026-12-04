using TelegramDownloader.Data;
using TelegramDownloader.Models;
using TelegramDownloader.Services.Api;

namespace TelegramDownloader.Services.Archives
{
    /// <summary>
    /// Connects the download pipeline (<see cref="AutoExtractSignals"/>) with
    /// the extractions: archives downloaded with "extract when finished" are
    /// extracted into a folder named after them, next to them, and deleted
    /// afterwards when the request asked for it and nothing failed.
    /// </summary>
    public sealed class AutoExtractService : IHostedService
    {
        private readonly ArchiveOperationService _archives;
        private readonly ILogger<AutoExtractService> _logger;
        private readonly AutoExtractCoordinator _coordinator;

        public AutoExtractService(ArchiveOperationService archives, ILogger<AutoExtractService> logger)
        {
            _archives = archives;
            _logger = logger;
            _coordinator = new AutoExtractCoordinator(Start);
        }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            AutoExtractSignals.Expected += OnExpected;
            AutoExtractSignals.Ready += OnReady;
            AutoExtractSignals.Abandoned += OnAbandoned;
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            AutoExtractSignals.Expected -= OnExpected;
            AutoExtractSignals.Ready -= OnReady;
            AutoExtractSignals.Abandoned -= OnAbandoned;
            return Task.CompletedTask;
        }

        private void OnExpected(string path, AutoExtractTag tag) => Safe(() => _coordinator.Expected(path, tag));
        private void OnReady(string path, AutoExtractTag tag) => Safe(() => _coordinator.Ready(path, tag));
        private void OnAbandoned(string path, AutoExtractTag tag) => Safe(() => _coordinator.Abandoned(path, tag));

        private void Safe(Action action)
        {
            try { action(); }
            catch (Exception ex) { _logger.LogWarning(ex, "Auto-extract bookkeeping failed"); }
        }

        private void Start(string archivePath, AutoExtractTag tag)
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(FileService.LOCALDIR));
            var absolute = Path.GetFullPath(archivePath);
            if (!LocalPathGuard.IsSameOrInside(root, absolute))
            {
                _logger.LogWarning("Not extracting {Path}: it is outside the local files", archivePath);
                new NotificationModel().sendEvent(new Notification($"{Path.GetFileName(archivePath)} is outside the local files", "Extraction skipped", NotificationTypes.Warn));
                return;
            }
            var relative = Path.GetRelativePath(root, absolute).Replace('\\', '/');
            _logger.LogInformation("Extracting downloaded archive {Path}", relative);
            _archives.StartExtract(root, relative, new ExtractRequestOptions
            {
                IntoFolder = true,
                Overwrite = OverwriteMode.Rename,
                Password = tag.Password,
                DeleteArchive = tag.DeleteArchives
            }, automatic: true);
        }
    }
}
