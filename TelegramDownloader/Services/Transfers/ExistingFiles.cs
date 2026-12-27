namespace TelegramDownloader.Services.Transfers
{
    /// <summary>What a transfer does with a file whose name is already in the destination.</summary>
    public enum ExistingFileAction
    {
        /// <summary>Uploads only: replace it when the local file is newer, else skip it (the default of the uploads).</summary>
        Auto,
        /// <summary>Always replace it (the default of the downloads).</summary>
        Overwrite,
        /// <summary>Never touch it.</summary>
        Skip,
        /// <summary>Skip it when it has the same size, else replace it.</summary>
        SkipSameSize,
        /// <summary>Keep both: the new one gets a number, <c>name (2).ext</c>.</summary>
        Rename
    }

    /// <summary>The <c>existingFiles</c> values of the API.</summary>
    public static class ExistingFileActions
    {
        public const string AllowedForDownloads = "overwrite, skip, skip-same-size or rename";
        public const string AllowedForUploads = "auto, " + AllowedForDownloads;

        /// <summary>Reads a value; empty is <paramref name="fallback"/>. False when it is not one of the allowed ones.</summary>
        public static bool TryParse(string? value, ExistingFileAction fallback, bool allowAuto, out ExistingFileAction action)
        {
            action = fallback;
            switch (value?.Trim().ToLowerInvariant())
            {
                case null or "": return true;
                case "auto" when allowAuto: action = ExistingFileAction.Auto; return true;
                case "overwrite": action = ExistingFileAction.Overwrite; return true;
                case "skip": action = ExistingFileAction.Skip; return true;
                case "skip-same-size": action = ExistingFileAction.SkipSameSize; return true;
                case "rename": action = ExistingFileAction.Rename; return true;
                default: return false;
            }
        }

        /// <summary>The name <paramref name="name"/> gets as copy number <paramref name="number"/>: <c>video (2).mp4</c>.</summary>
        public static string NumberedName(string name, int number)
            => $"{Path.GetFileNameWithoutExtension(name)} ({number}){Path.GetExtension(name)}";
    }

    /// <summary>
    /// A download that replaces a file is written next to it under a working
    /// name and takes its place only when it is complete, so a download that
    /// fails or is cancelled leaves the previous file as it was.
    /// </summary>
    public static class DownloadWorkingFile
    {
        public const string Extension = ".tfmpart";

        public static string NewPath(string destination)
            => $"{destination}.{Guid.NewGuid().ToString("N")[..8]}{Extension}";

        public static bool IsWorkingFile(string? path)
            => path != null && path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Puts the finished <paramref name="working"/> file in its place. The old
        /// one may be open for a moment (a player, an indexer): tried a few times.
        /// </summary>
        public static async Task ReplaceAsync(string working, string destination, int attempts = 5, int delayMs = 500)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    File.Move(working, destination, overwrite: true);
                    return;
                }
                catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) && attempt < attempts && File.Exists(working))
                {
                    await Task.Delay(delayMs);
                }
            }
        }

        /// <summary>Deletes a working file that is no longer needed; anything else is left alone.</summary>
        public static void Delete(string? path)
        {
            if (!IsWorkingFile(path)) return;
            try { File.Delete(path!); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }
    }

    /// <summary>What the destination of a download holds.</summary>
    public enum DownloadTargetState
    {
        /// <summary>Nothing with that name.</summary>
        Free,
        /// <summary>A file with the size of the channel file.</summary>
        SameSize,
        /// <summary>A file with another size.</summary>
        DifferentSize,
        /// <summary>What an interrupted or failed download left: not a finished file, whatever its size.</summary>
        Partial,
        /// <summary>Another download, queued or running, writes it.</summary>
        Busy
    }

    /// <summary>Where a download goes. <see cref="Path"/> is null when the file is skipped.</summary>
    public readonly record struct DownloadTarget(string? Path, bool KeepOldUntilDone)
    {
        public bool Skipped => Path == null;
    }

    /// <summary>
    /// Applies an <see cref="ExistingFileAction"/> to the files of one download
    /// request. One instance per request: it remembers the destinations it gave,
    /// so two files of the request with the same name do not write into one.
    /// </summary>
    public sealed class DownloadTargetPlanner
    {
        private readonly HashSet<string> _given = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _partial;
        private readonly Func<string, bool> _isBusy;

        /// <param name="action">What to do with the existing files.</param>
        /// <param name="partialFiles">Files left by unfinished downloads that are not running.</param>
        /// <param name="isBusy">Whether a queued or running download writes a path.</param>
        public DownloadTargetPlanner(ExistingFileAction action, IEnumerable<string>? partialFiles = null, Func<string, bool>? isBusy = null)
        {
            Action = action;
            _partial = new HashSet<string>((partialFiles ?? Enumerable.Empty<string>()).Select(Normalize), StringComparer.OrdinalIgnoreCase);
            _isBusy = isBusy ?? (_ => false);
        }

        public ExistingFileAction Action { get; }

        public DownloadTargetState StateOf(string path, long size)
        {
            if (_given.Contains(Normalize(path)) || _isBusy(path)) return DownloadTargetState.Busy;
            var info = new FileInfo(path);
            if (!info.Exists) return DownloadTargetState.Free;
            if (_partial.Contains(Normalize(path))) return DownloadTargetState.Partial;
            return info.Length == size ? DownloadTargetState.SameSize : DownloadTargetState.DifferentSize;
        }

        /// <summary>Decides where a file of <paramref name="size"/> bytes goes, and takes that place.</summary>
        public DownloadTarget Take(string folder, string name, long size)
        {
            string path = Path.Combine(folder, name);
            var state = StateOf(path, size);
            bool inUse = state is DownloadTargetState.SameSize or DownloadTargetState.DifferentSize or DownloadTargetState.Busy;
            if (Action == ExistingFileAction.Skip && inUse)
                return new DownloadTarget(null, false);
            if (Action == ExistingFileAction.SkipSameSize && state is (DownloadTargetState.SameSize or DownloadTargetState.Busy))
                return new DownloadTarget(null, false);

            bool keepOld = inUse;
            if (Action == ExistingFileAction.Rename)
            {
                keepOld = false;
                for (int i = 2; Directory.Exists(path) || StateOf(path, size) != DownloadTargetState.Free; i++)
                    path = Path.Combine(folder, ExistingFileActions.NumberedName(name, i));
            }
            _given.Add(Normalize(path));
            return new DownloadTarget(path, keepOld);
        }

        private static string Normalize(string path) => Path.GetFullPath(path);
    }

    /// <summary>One file of a download request whose name is already in the destination.</summary>
    public sealed class DownloadPreviewItem
    {
        /// <summary>Destination, relative to the server local root.</summary>
        public string Path { get; set; } = string.Empty;
        /// <summary>Size of the channel file.</summary>
        public long Size { get; set; }
        /// <summary>Size of the file in the destination.</summary>
        public long ExistingSize { get; set; }
        /// <summary><c>same-size</c>, <c>different-size</c>, <c>partial</c> (left by an unfinished download) or <c>downloading</c>.</summary>
        public string State { get; set; } = string.Empty;
    }

    /// <summary>What the destination of a download already holds; nothing is queued.</summary>
    public sealed class DownloadPreviewResult
    {
        /// <summary>Default cap of <see cref="Items"/>.</summary>
        public const int MaxItems = 200;

        /// <summary>Files the request downloads (folders expanded).</summary>
        public int Files { get; set; }
        /// <summary>Their bytes.</summary>
        public long Bytes { get; set; }
        /// <summary>Files that are not in the destination.</summary>
        public int NewFiles { get; set; }
        /// <summary>Already there with the same size.</summary>
        public int SameSize { get; set; }
        /// <summary>Already there with another size.</summary>
        public int DifferentSize { get; set; }
        /// <summary>Left there by a download that did not finish.</summary>
        public int Partial { get; set; }
        /// <summary>Being downloaded, or queued, right now.</summary>
        public int Downloading { get; set; }
        /// <summary>The ones already there, capped.</summary>
        public List<DownloadPreviewItem> Items { get; set; } = new();
        /// <summary>True when <see cref="Items"/> was cut.</summary>
        public bool ItemsTruncated { get; set; }

        public void Add(string relativePath, long size, DownloadTargetState state, long existingSize)
        {
            Files++;
            Bytes += size;
            string label;
            switch (state)
            {
                case DownloadTargetState.Free: NewFiles++; return;
                case DownloadTargetState.SameSize: SameSize++; label = "same-size"; break;
                case DownloadTargetState.DifferentSize: DifferentSize++; label = "different-size"; break;
                case DownloadTargetState.Partial: Partial++; label = "partial"; break;
                default: Downloading++; label = "downloading"; break;
            }
            if (Items.Count < MaxItems)
                Items.Add(new DownloadPreviewItem { Path = relativePath, Size = size, ExistingSize = existingSize, State = label });
            else
                ItemsTruncated = true;
        }
    }
}
