using TelegramDownloader.Models;
using TelegramDownloader.Services.Api;

namespace TelegramDownloader.Services.Archives
{
    /// <summary>Options of an extraction.</summary>
    public sealed class ExtractRequestOptions
    {
        /// <summary>Folder to extract into, relative to the local root; null = the folder of the archive.</summary>
        public string? Destination { get; init; }

        /// <summary>Extract into a new folder named after the archive (inside the destination).</summary>
        public bool IntoFolder { get; init; } = true;

        public OverwriteMode Overwrite { get; init; } = OverwriteMode.Rename;
        public string? Password { get; init; }

        /// <summary>Delete the archive (every volume) when everything was extracted without failures.</summary>
        public bool DeleteArchive { get; init; }
    }

    /// <summary>Options of a compression.</summary>
    public sealed class CompressRequestOptions
    {
        /// <summary>Folder the archive is written to, relative to the local root; null = the folder of the selection.</summary>
        public string? Destination { get; init; }

        /// <summary>Archive name without extension; null = named after the selection.</summary>
        public string? Name { get; init; }

        public string Format { get; init; } = CompressFormats.Zip;
        public string Level { get; init; } = CompressLevels.Normal;
    }

    /// <summary>
    /// Starts extractions and compressions of local files on the
    /// <see cref="ArchiveOperationRegistry"/> and announces how they ended as
    /// a notification. Paths are relative to the local root.
    /// </summary>
    public sealed class ArchiveOperationService
    {
        private readonly ArchiveOperationRegistry _registry;
        private readonly ILogger<ArchiveOperationService> _logger;

        public ArchiveOperationService(ArchiveOperationRegistry registry, ILogger<ArchiveOperationService> logger)
        {
            _registry = registry;
            _logger = logger;
            _registry.Finished += Announce;
        }

        public ArchiveOperationRegistry Registry => _registry;

        private static string Relative(string root, string absolute)
        {
            var relative = System.IO.Path.GetRelativePath(root, absolute).Replace('\\', '/');
            return relative == "." ? string.Empty : relative;
        }

        /// <summary>
        /// Resolves a folder of the local root that may be written to: inside the
        /// root and not reached through a link that leaves it.
        /// </summary>
        public static bool TryResolveFolder(string root, string? path, out string absolute, out string? error)
        {
            root = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(root));
            if (!LocalPathGuard.TryResolve(root, path, out absolute, out _, out error)) return false;
            if (ArchiveExtractor.ThroughLink(root, absolute, includeLast: true))
            {
                error = "The path goes through a link";
                return false;
            }
            return true;
        }

        /// <summary>Extracts the archive at <paramref name="archivePath"/> (any volume of a set) in the background.</summary>
        public ArchiveOperation StartExtract(string root, string archivePath, ExtractRequestOptions options, bool automatic = false)
        {
            root = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(root));
            var source = (archivePath ?? string.Empty).Replace('\\', '/').TrimStart('/');
            return _registry.Start(ArchiveKinds.Extract, source, null, automatic, async (operation, ct) =>
            {
                if (!TryResolveFolder(root, source, out var archiveAbsolute, out var error) || !File.Exists(archiveAbsolute))
                    throw new ArchiveOperationException(ArchiveErrorCodes.NotFound, error ?? "The archive does not exist");
                var set = ArchiveNames.SetOf(archiveAbsolute)
                    ?? throw new ArchiveOperationException(ArchiveErrorCodes.Unsupported, "Not an archive, or a format that is not supported");
                var folder = System.IO.Path.GetDirectoryName(archiveAbsolute)!;
                var volumes = ArchiveNames.VolumesIn(folder, set);
                if (volumes.Count == 0)
                    throw new ArchiveOperationException(ArchiveErrorCodes.MissingVolume, $"The first volume ({set.FirstVolume}) is not in the folder");

                string destination;
                if (options.Destination != null)
                {
                    if (!TryResolveFolder(root, options.Destination, out destination, out error))
                        throw new ArchiveOperationException(ArchiveErrorCodes.NotFound, error ?? "Invalid destination");
                }
                else destination = folder;
                if (options.IntoFolder)
                {
                    var named = System.IO.Path.Combine(destination, Sanitize(set.BaseName));
                    // A file with the folder's name: pick a free name rather than failing
                    destination = File.Exists(named) ? ArchiveExtractor.FreeName(named) : named;
                }
                if (ArchiveExtractor.ThroughLink(root, destination, includeLast: true))
                    throw new ArchiveOperationException(ArchiveErrorCodes.NotFound, "The destination goes through a link");
                operation.SetDestination(Relative(root, destination));

                await ArchiveExtractor.ExtractAsync(volumes, destination,
                    new ExtractOptions { Password = options.Password, Overwrite = options.Overwrite }, operation, ct);

                if (options.DeleteArchive && operation.FailedCount == 0)
                {
                    var failed = false;
                    foreach (var volume in volumes)
                    {
                        try { volume.Delete(); }
                        catch (Exception ex)
                        {
                            failed = true;
                            operation.AddFailure(Relative(root, volume.FullName), "Could not delete the archive: " + ex.Message);
                        }
                    }
                    if (!failed) operation.SetArchivesDeleted();
                }
            });
        }

        /// <summary>
        /// Compresses <paramref name="paths"/> (files and folders of one folder)
        /// into one archive in the background.
        /// </summary>
        public ArchiveOperation StartCompress(string root, IReadOnlyList<string> paths, CompressRequestOptions options)
        {
            root = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(root));
            var list = paths.Select(p => p.Replace('\\', '/').Trim('/')).Distinct(StringComparer.Ordinal).ToList();
            var source = list.Count == 1 ? list[0] : $"{list.Count} items";
            return _registry.Start(ArchiveKinds.Compress, source, null, false, async (operation, ct) =>
            {
                var absolutes = new List<string>();
                foreach (var path in list)
                {
                    if (!TryResolveFolder(root, path, out var absolute, out var error) || (!File.Exists(absolute) && !Directory.Exists(absolute)))
                        throw new ArchiveOperationException(ArchiveErrorCodes.NotFound, $"{path}: {error ?? "not found"}");
                    if (string.Equals(absolute, root, StringComparison.OrdinalIgnoreCase))
                        throw new ArchiveOperationException(ArchiveErrorCodes.NotFound, "The local root cannot be compressed");
                    absolutes.Add(absolute);
                }
                var baseFolder = System.IO.Path.GetDirectoryName(absolutes[0])!;

                string destination = baseFolder;
                if (options.Destination != null && !TryResolveFolder(root, options.Destination, out destination, out var destError))
                    throw new ArchiveOperationException(ArchiveErrorCodes.NotFound, destError ?? "Invalid destination");
                Directory.CreateDirectory(destination);

                var name = Sanitize(string.IsNullOrWhiteSpace(options.Name)
                    ? (absolutes.Count == 1 ? StripArchiveExtension(System.IO.Path.GetFileName(absolutes[0])) : System.IO.Path.GetFileName(baseFolder))
                    : options.Name.Trim());
                if (string.IsNullOrEmpty(name)) name = "archive";
                var output = ArchiveCompressor.FreeArchivePath(destination, name, options.Format);
                operation.SetDestination(Relative(root, output));

                var skipped = new List<string>();
                var emptyFolders = new List<string>();
                var items = ArchiveCompressor.Collect(baseFolder, absolutes, skipped, emptyFolders, ct);
                foreach (var link in skipped) operation.AddFailure(link, "Links are not added");
                // Never put the archive inside itself
                items.RemoveAll(i => string.Equals(i.AbsolutePath, output, StringComparison.OrdinalIgnoreCase));
                if (options.Format == CompressFormats.SevenZip && !SevenZipTool.Available)
                    throw new ArchiveOperationException(ArchiveErrorCodes.ToolMissing, "7-Zip is not installed on the server");

                await ArchiveCompressor.CreateAsync(options.Format, options.Level, baseFolder, items, emptyFolders, output, operation, ct);
            });
        }

        /// <summary><c>Fotos.zip</c> → <c>Fotos</c>, <c>backup.tar.gz</c> → <c>backup</c>, <c>notas.txt</c> → <c>notas</c>.</summary>
        private static string StripArchiveExtension(string name)
        {
            var set = ArchiveNames.SetOf(name);
            if (set != null) return set.BaseName;
            var dot = name.LastIndexOf('.');
            return dot > 0 ? name[..dot] : name;
        }

        private static string Sanitize(string name)
        {
            var invalid = System.IO.Path.GetInvalidFileNameChars();
            var clean = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
            return clean is "." or ".." ? "_" : clean;
        }

        /// <summary>One notification when an operation ends.</summary>
        private void Announce(ArchiveOperation operation)
        {
            try
            {
                var s = operation.Snapshot();
                var name = System.IO.Path.GetFileName(s.Source.TrimEnd('/'));
                var extract = s.Kind == ArchiveKinds.Extract;
                var nm = new NotificationModel();
                switch (s.Phase)
                {
                    case ArchivePhases.Done when s.FailedCount == 0:
                        nm.sendEvent(new Notification(extract ? $"{name} extracted to /{s.Destination}" : $"{s.Destination} created",
                            extract ? "Extraction completed" : "Compression completed", NotificationTypes.Success));
                        break;
                    case ArchivePhases.Done:
                        nm.sendEvent(new Notification($"{name}: {s.FailedCount} entries could not be processed",
                            extract ? "Extraction completed with errors" : "Compression completed with errors", NotificationTypes.Warn));
                        break;
                    case ArchivePhases.Failed:
                        nm.sendEvent(new Notification($"{name}: {s.Error}", extract ? "Extraction failed" : "Compression failed", NotificationTypes.Error));
                        break;
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not announce archive operation {Id}", operation.Id);
            }
        }
    }
}
