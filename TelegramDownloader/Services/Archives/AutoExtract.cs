using TelegramDownloader.Models;

namespace TelegramDownloader.Services.Archives
{
    /// <summary>
    /// "Extract when the download finishes" for one download request: every
    /// file the request downloads carries it. Files of the same request share
    /// <see cref="GroupId"/>, which is how the volumes of a multi-volume archive
    /// are known to belong together. The password lives in memory only.
    /// </summary>
    public sealed class AutoExtractTag
    {
        public AutoExtractTag(string groupId, bool deleteArchives, string? password = null)
        {
            GroupId = groupId;
            DeleteArchives = deleteArchives;
            Password = string.IsNullOrEmpty(password) ? null : password;
        }

        public string GroupId { get; }

        /// <summary>Delete the archive (all its volumes) after a complete extraction.</summary>
        public bool DeleteArchives { get; }

        /// <summary>Not persisted: after a restart a protected archive fails with <c>password_required</c> and is kept.</summary>
        public string? Password { get; }

        public static AutoExtractTag New(bool deleteArchives, string? password) =>
            new(Guid.NewGuid().ToString("N"), deleteArchives, password);
    }

    /// <summary>
    /// The <see cref="AutoExtractTag"/> of the download request being queued,
    /// flowing through the async calls of the download pipeline (which creates
    /// the transfers deep inside), so its signature does not change.
    /// </summary>
    public static class AutoExtractScope
    {
        private static readonly AsyncLocal<AutoExtractTag?> _current = new();

        public static AutoExtractTag? Current => _current.Value;

        public static IDisposable Begin(AutoExtractTag? tag)
        {
            var previous = _current.Value;
            _current.Value = tag;
            return new Restore(previous);
        }

        private sealed class Restore : IDisposable
        {
            private readonly AutoExtractTag? _previous;
            public Restore(AutoExtractTag? previous) => _previous = previous;
            public void Dispose() => _current.Value = _previous;
        }
    }

    /// <summary>
    /// What the download pipeline tells about tagged files: queued
    /// (<see cref="Expected"/>), written completely (<see cref="Ready"/>) or
    /// given up (<see cref="Abandoned"/>: error or cancelled). Paths are absolute.
    /// </summary>
    public static class AutoExtractSignals
    {
        public static event Action<string, AutoExtractTag>? Expected;
        public static event Action<string, AutoExtractTag>? Ready;
        public static event Action<string, AutoExtractTag>? Abandoned;

        public static void RaiseExpected(string path, AutoExtractTag? tag) { if (tag != null) Expected?.Invoke(path, tag); }
        public static void RaiseReady(string path, AutoExtractTag? tag) { if (tag != null) Ready?.Invoke(path, tag); }
        public static void RaiseAbandoned(string path, AutoExtractTag? tag) { if (tag != null) Abandoned?.Invoke(path, tag); }
    }

    /// <summary>
    /// Decides when a downloaded archive can be extracted: a single archive as
    /// soon as it is written; a multi-volume set once no volume of it is still
    /// downloading in the same request (and the first volume is on disk).
    /// Each set is extracted once per request. Pure logic: the extraction
    /// itself is the <c>start</c> callback.
    /// </summary>
    public sealed class AutoExtractCoordinator
    {
        private enum State { Pending, Ready, Abandoned }

        private sealed class Group
        {
            public Group(AutoExtractTag tag) => Tag = tag;
            public AutoExtractTag Tag { get; set; }
            public Dictionary<string, State> Files { get; } = new(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> Started { get; } = new(StringComparer.OrdinalIgnoreCase);
            public DateTime Touched { get; set; }
        }

        private static readonly TimeSpan GroupLifetime = TimeSpan.FromDays(7);

        private readonly object _lock = new();
        private readonly Dictionary<string, Group> _groups = new(StringComparer.Ordinal);
        private readonly Action<string, AutoExtractTag> _start;
        private readonly Func<string, ArchiveSet, bool> _firstVolumeExists;
        private readonly Func<DateTime> _clock;

        /// <param name="start">Extracts the archive that has the given absolute path among its volumes.</param>
        /// <param name="firstVolumeExists">Whether the first volume of a set is in the folder (null: checks the disk).</param>
        public AutoExtractCoordinator(Action<string, AutoExtractTag> start, Func<string, ArchiveSet, bool>? firstVolumeExists = null, Func<DateTime>? clock = null)
        {
            _start = start;
            _firstVolumeExists = firstVolumeExists ?? ((folder, set) => ArchiveNames.VolumesIn(folder, set).Count > 0);
            _clock = clock ?? (() => DateTime.UtcNow);
        }

        private Group GroupOf(AutoExtractTag tag)
        {
            if (!_groups.TryGetValue(tag.GroupId, out var group))
            {
                group = new Group(tag);
                _groups[tag.GroupId] = group;
            }
            // A resumed download brings a tag without the password: keep the one we had
            if (group.Tag.Password == null && tag.Password != null) group.Tag = tag;
            group.Touched = _clock();
            return group;
        }

        public void Expected(string path, AutoExtractTag tag)
        {
            if (!ArchiveNames.IsArchive(path)) return;
            lock (_lock)
            {
                Prune();
                GroupOf(tag).Files[Normalize(path)] = State.Pending;
            }
        }

        public void Abandoned(string path, AutoExtractTag tag)
        {
            if (!ArchiveNames.IsArchive(path)) return;
            lock (_lock) GroupOf(tag).Files[Normalize(path)] = State.Abandoned;
        }

        public void Ready(string path, AutoExtractTag tag)
        {
            var set = ArchiveNames.SetOf(path);
            if (set == null) return;
            path = Normalize(path);
            var folder = Path.GetDirectoryName(path)!;
            var setId = folder + "|" + set.Key;
            string? first = null;
            AutoExtractTag? startTag = null;
            lock (_lock)
            {
                Prune();
                var group = GroupOf(tag);
                group.Files[path] = State.Ready;
                if (group.Started.Contains(setId)) return;

                // Another volume of the set is still on its way (or failed): wait for it
                var siblings = group.Files.Where(f => string.Equals(Path.GetDirectoryName(f.Key), folder, StringComparison.OrdinalIgnoreCase)
                                                    && set.Contains(Path.GetFileName(f.Key)));
                if (siblings.Any(f => f.Value != State.Ready)) return;
                if (!_firstVolumeExists(folder, set)) return;

                group.Started.Add(setId);
                first = path; // any volume: the extraction finds the first one
                startTag = group.Tag;
            }
            _start(first!, startTag!);
        }

        private static string Normalize(string path) => Path.GetFullPath(path);

        private void Prune()
        {
            var limit = _clock() - GroupLifetime;
            foreach (var id in _groups.Where(g => g.Value.Touched < limit).Select(g => g.Key).ToList())
                _groups.Remove(id);
        }
    }

    /// <summary>Connects a single-file download with the auto-extraction.</summary>
    public static class AutoExtractDownloads
    {
        /// <summary>
        /// Marks <paramref name="model"/> with <paramref name="tag"/> and tells
        /// the auto-extraction about it: expected now, ready once its run ended
        /// completed (the file is closed), abandoned when it fails or is
        /// canceled. A retry that later completes still makes it ready.
        /// Nothing happens without a tag.
        /// </summary>
        public static void Attach(DownloadModel model, string destPath, AutoExtractTag? tag)
        {
            if (tag == null) return;
            model.AutoExtract = tag;
            AutoExtractSignals.RaiseExpected(destPath, tag);
            model.RunFinished += (s, e) =>
            {
                if (model.state == StateTask.Completed) AutoExtractSignals.RaiseReady(destPath, tag);
                else if (model.state == StateTask.Error || model.state == StateTask.Canceled) AutoExtractSignals.RaiseAbandoned(destPath, tag);
            };
            // Canceled while still queued: it never runs
            model.EventStatechanged += (s, e) =>
            {
                if (model.state == StateTask.Canceled && !model.IsRunning) AutoExtractSignals.RaiseAbandoned(destPath, tag);
            };
        }
    }
}
