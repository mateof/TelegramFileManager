using System.Text.RegularExpressions;
using TelegramDownloader.Models;
using TelegramDownloader.Services.Transfers;

namespace TelegramDownloader.Services.Upload
{
    /// <summary>What the upload does with one local file.</summary>
    public enum UploadFileAction
    {
        /// <summary>Not in the destination folder: uploaded and indexed.</summary>
        New,
        /// <summary>An older copy is indexed at the same path: uploaded, then the old entry is deleted.</summary>
        Replace,
        /// <summary>Empty file: never sent (Telegram cannot store it).</summary>
        SkipEmpty,
        /// <summary>The indexed copy is newer than the local file: kept, nothing sent.</summary>
        SkipNewerInChannel,
        /// <summary>The name is in use: uploaded with a number, both are kept.</summary>
        KeepBoth,
        /// <summary>Already in the channel and the upload was asked not to touch it (or this task sent it before a restart).</summary>
        SkipExisting,
        /// <summary>Already in the channel with the same size, and the upload was asked to skip those.</summary>
        SkipSameSize
    }

    /// <summary>
    /// What an upload does with the files already in the channel.
    /// <paramref name="ResumedSince"/> is set when the task continues after a
    /// restart: its creation date, to recognise the files it had already sent
    /// (otherwise "overwrite" and "keep both" would send them again).
    /// </summary>
    public readonly record struct UploadExistingRule(ExistingFileAction Action, DateTime? ResumedSince = null);

    /// <summary>Decision for one local file: what to do, at which index path, and the entry found there.</summary>
    public readonly record struct UploadFilePlan(UploadFileAction Action, string Name, string TargetPath, BsonFileManagerModel? Existing);

    /// <summary>Number and total size of the files a folder upload will send.</summary>
    public readonly record struct UploadTotals(int Count, long Size);

    /// <summary>
    /// Pure helpers behind "upload a server folder to a channel". They hold the
    /// rules the upload pipeline applies, so the bulk paths (one directory walk,
    /// one index query per destination folder) give the same answer as the old
    /// per-file checks.
    /// </summary>
    public static class FolderUploadPlanning
    {
        /// <summary>
        /// Walks <paramref name="directory"/> once and counts the files the
        /// upload task reports in its totals: not hidden, not under a Synology
        /// <c>@eaDir</c> folder and not empty. Same filters as before, but the
        /// tree is streamed and read a single time instead of being listed and
        /// then enumerated twice (once for the count, once for the size).
        /// </summary>
        public static UploadTotals CountUploadableFiles(string directory)
        {
            int count = 0;
            long size = 0;
            foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*.*", SearchOption.AllDirectories))
            {
                if (!IsCountedFile(file.FullName, file.Attributes, file.Length))
                    continue;
                count++;
                size += file.Length;
            }
            return new UploadTotals(count, size);
        }

        /// <summary>Filter used by <see cref="CountUploadableFiles"/>.</summary>
        public static bool IsCountedFile(string fullName, FileAttributes attributes, long length)
            => !attributes.HasFlag(FileAttributes.Hidden)
               && !attributes.HasFlag(FileAttributes.Directory)
               && !fullName.Contains("@eaDir")
               && !DownloadWorkingFile.IsWorkingFile(fullName)
               && length > 0;

        /// <summary>
        /// Whether a local file is skipped instead of uploaded: empty files are
        /// never sent, and a file already in the channel index with a newer
        /// modification date than the local copy is kept as is.
        /// </summary>
        public static bool ShouldSkipFile(long localSize, DateTime localModified, BsonFileManagerModel? existing)
            => IsSkip(DecideFile(localSize, localModified, existing));

        /// <summary>
        /// The single decision rule for a local file, shared by the real upload
        /// and the preview: empty files are skipped, a file indexed with a
        /// newer modification date is kept, an older indexed copy is replaced,
        /// anything else is new.
        /// </summary>
        public static UploadFileAction DecideFile(long localSize, DateTime localModified, BsonFileManagerModel? existing)
        {
            if (localSize == 0)
                return UploadFileAction.SkipEmpty;
            if (existing == null)
                return UploadFileAction.New;
            // The index dates come back in UTC and the file system ones are local.
            return existing.DateModified.ToUniversalTime() > localModified.ToUniversalTime()
                ? UploadFileAction.SkipNewerInChannel
                : UploadFileAction.Replace;
        }

        /// <summary>
        /// Decides about one local file going to <paramref name="currentPath"/>
        /// with the option the user chose. Shared by the upload and the preview.
        /// </summary>
        /// <param name="lookup">Indexed entry at a path, or null.</param>
        public static UploadFilePlan PlanFile(string currentPath, string name, long localSize, DateTime localModified,
            Func<string, BsonFileManagerModel?> lookup, UploadExistingRule rule)
        {
            string path = EntryPath(currentPath, name);
            var existing = lookup(path);
            UploadFilePlan At(UploadFileAction action) => new(action, name, path, existing);

            if (localSize == 0 || existing == null || rule.Action == ExistingFileAction.Auto)
                return At(DecideFile(localSize, localModified, existing));
            if (SentByTask(existing, localSize, rule))
                return At(UploadFileAction.SkipExisting);
            if (rule.Action == ExistingFileAction.Rename)
            {
                for (int i = 2; ; i++)
                {
                    string numbered = ExistingFileActions.NumberedName(name, i);
                    string numberedPath = EntryPath(currentPath, numbered);
                    var taken = lookup(numberedPath);
                    if (taken == null)
                        return new(UploadFileAction.KeepBoth, numbered, numberedPath, null);
                    if (SentByTask(taken, localSize, rule))
                        return new(UploadFileAction.SkipExisting, numbered, numberedPath, taken);
                }
            }
            // A folder with that name: replacing it would delete all it holds.
            if (!existing.IsFile)
                return At(UploadFileAction.SkipExisting);
            return rule.Action switch
            {
                ExistingFileAction.Skip => At(UploadFileAction.SkipExisting),
                ExistingFileAction.SkipSameSize when existing.Size == localSize => At(UploadFileAction.SkipSameSize),
                _ => At(UploadFileAction.Replace)
            };
        }

        private static bool SentByTask(BsonFileManagerModel existing, long localSize, UploadExistingRule rule)
            => rule.ResumedSince is DateTime since
               && existing.IsFile
               && existing.Size == localSize
               && existing.DateModified.ToUniversalTime() >= since.ToUniversalTime();

        /// <summary>True for the actions that send nothing.</summary>
        public static bool IsSkip(UploadFileAction action)
            => action is UploadFileAction.SkipEmpty or UploadFileAction.SkipNewerInChannel
                or UploadFileAction.SkipExisting or UploadFileAction.SkipSameSize;

        /// <summary>A folder entry is created only when the path is not indexed yet.</summary>
        public static bool FolderNeedsCreate(BsonFileManagerModel? existing) => existing == null;

        /// <summary>
        /// Index path (<c>FilePath</c>) of a child of the destination folder
        /// <paramref name="currentPath"/>; the key every existence check uses.
        /// </summary>
        public static string EntryPath(string currentPath, string name) => Path.Combine(currentPath, name);

        /// <summary>Destination folder path used for the contents of a child folder.</summary>
        public static string ChildFolderPath(string currentPath, string name) => EntryPath(currentPath, name) + "/";

        /// <summary>
        /// Path of a local item relative to the server local root, with forward
        /// slashes; folders end with a slash.
        /// </summary>
        public static string LocalRelativePath(string? filterPath, string name, bool isFile)
        {
            var fp = (filterPath ?? string.Empty).Replace("\\", "/");
            return isFile ? fp + name : fp + name + "/";
        }

        /// <summary>
        /// Prefix shared by the index paths of the direct children of
        /// <paramref name="currentPath"/>. It is derived from
        /// <see cref="Path.Combine(string, string)"/> because that is how the
        /// upload builds each child's <c>FilePath</c>, so lookups by key match
        /// the stored values byte for byte (trailing slash or not).
        /// </summary>
        public static string ChildPathPrefix(string currentPath)
        {
            string probe = Path.Combine(currentPath, "x");
            return probe.Substring(0, probe.Length - 1);
        }

        /// <summary>
        /// Anchored MongoDB regex selecting the direct children of a folder by
        /// <c>FilePath</c>. The literal prefix lets MongoDB use the unique
        /// <c>FilePath</c> index as a range scan.
        /// </summary>
        public static string DirectChildrenRegex(string currentPath)
            => "^" + Regex.Escape(ChildPathPrefix(currentPath)) + "[^/]*$";
    }

    /// <summary>
    /// In-memory view of the destination index for one folder-upload run.
    /// Each destination folder is read once (all its direct children in one
    /// query) and kept up to date with the entries the run itself creates or
    /// deletes, replacing one MongoDB lookup per file.
    /// </summary>
    public sealed class UploadDestinationCache
    {
        private readonly Dictionary<string, BsonFileManagerModel> _byPath = new(StringComparer.Ordinal);
        private readonly HashSet<string> _loadedFolders = new(StringComparer.Ordinal);
        private readonly Dictionary<string, BsonFileManagerModel> _parents = new(StringComparer.Ordinal);

        public bool IsFolderLoaded(string currentPath) => _loadedFolders.Contains(currentPath);

        /// <summary>Records the existing children of <paramref name="currentPath"/>.</summary>
        public void LoadFolder(string currentPath, IEnumerable<BsonFileManagerModel> children)
        {
            foreach (var child in children)
            {
                if (child?.FilePath == null) continue;
                // FilePath is unique in the index, keep the first if the data says otherwise.
                _byPath.TryAdd(child.FilePath, child);
            }
            _loadedFolders.Add(currentPath);
        }

        /// <summary>
        /// Existing entry at <paramref name="path"/>. Only meaningful for paths
        /// inside a loaded folder; unknown paths return null.
        /// </summary>
        public BsonFileManagerModel? Get(string path)
            => _byPath.TryGetValue(path, out var entry) ? entry : null;

        public void Set(string path, BsonFileManagerModel entry) => _byPath[path] = entry;

        public void Remove(string path) => _byPath.Remove(path);

        public BsonFileManagerModel? GetParent(string currentPath)
            => _parents.TryGetValue(currentPath, out var parent) ? parent : null;

        public void SetParent(string currentPath, BsonFileManagerModel parent) => _parents[currentPath] = parent;

        public void InvalidateParent(string currentPath) => _parents.Remove(currentPath);
    }
}
