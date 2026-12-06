using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;
using TelegramDownloader.Services.Api;

namespace TelegramDownloader.Services.Archives
{
    /// <summary>What to do with an entry whose file already exists.</summary>
    public enum OverwriteMode
    {
        /// <summary>Keep both: the extracted one gets " (1)", " (2)"... before the extension.</summary>
        Rename,
        Skip,
        Overwrite
    }

    /// <summary>Options of <see cref="ArchiveExtractor.ExtractAsync"/>.</summary>
    public sealed class ExtractOptions
    {
        public string? Password { get; init; }
        public OverwriteMode Overwrite { get; init; } = OverwriteMode.Rename;

        /// <summary>Space left free on the disk (the extraction stops before eating it).</summary>
        public long ReserveBytes { get; init; } = 256L * 1024 * 1024;

        /// <summary>Free space of the destination disk; null reads it from the drive (tests override it).</summary>
        public long? FreeSpace { get; init; }
    }

    /// <summary>An entry of an archive, as listed without extracting.</summary>
    public sealed record ArchiveEntryInfo(string Path, bool IsDirectory, long Size, long CompressedSize, DateTime? Modified, bool IsEncrypted);

    /// <summary>What an archive contains.</summary>
    public sealed record ArchiveListing(
        string Format,
        int VolumeCount,
        bool IsEncrypted,
        bool IsSolid,
        int FileCount,
        int FolderCount,
        long TotalSize,
        IReadOnlyList<ArchiveEntryInfo> Entries,
        bool Truncated);

    /// <summary>
    /// Lists and extracts archives (zip, rar, 7z, tar, gz, bz2, xz, zst and
    /// their multi-volume sets) with SharpCompress, sequentially (the fast way
    /// for solid 7z/rar archives).
    ///
    /// Safety: every entry is written under the destination folder or not at
    /// all. Absolute paths, drive letters and <c>..</c> segments are refused,
    /// links (symlinks, hard links) are never created, and no entry is written
    /// through an existing link. The total written is bounded by the free
    /// space of the disk minus <see cref="ExtractOptions.ReserveBytes"/>, so a
    /// compression bomb or an archive that lies about its sizes stops with
    /// <see cref="ArchiveErrorCodes.NotEnoughSpace"/> instead of filling it.
    /// </summary>
    public static class ArchiveExtractor
    {
        /// <summary>
        /// An opened archive: random access (<see cref="Archive"/>: zip, rar, 7z,
        /// tar and their volumes) or a forward-only reader over one file
        /// (<see cref="Reader"/>: compressed tars and single .gz/.bz2/.xz/.zst,
        /// which SharpCompress only reads as a stream).
        /// </summary>
        private sealed class Source : IDisposable
        {
            public IArchive? Archive { get; init; }
            public IReader? Reader { get; init; }

            /// <summary>Reader mode: the file being read, to report progress by its position.</summary>
            public FileStream? Input { get; init; }

            public void Dispose()
            {
                Reader?.Dispose();
                Input?.Dispose();
                Archive?.Dispose();
            }
        }

        private static Source Open(IReadOnlyList<FileInfo> volumes, string? password)
        {
            if (volumes.Count == 0)
                throw new ArchiveOperationException(ArchiveErrorCodes.MissingVolume, "The first volume of the archive is missing");
            var options = new ReaderOptions { Password = string.IsNullOrEmpty(password) ? null : password, LeaveStreamOpen = false };
            try
            {
                return new Source
                {
                    Archive = volumes.Count == 1
                        ? ArchiveFactory.OpenArchive(volumes[0], options)
                        : ArchiveFactory.OpenArchive(volumes, options)
                };
            }
            catch (Exception ex) when (volumes.Count == 1 && StreamOnly(volumes[0].Name))
            {
                // Compressed tar / single compressed file: only readable as a stream
                FileStream? input = null;
                try
                {
                    input = new FileStream(volumes[0].FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
                    var reader = ReaderFactory.OpenReader(input, options with { LeaveStreamOpen = true });
                    return new Source { Reader = reader, Input = input };
                }
                catch (Exception readerError)
                {
                    input?.Dispose();
                    throw Translate(readerError, password, encrypted: false);
                }
            }
            catch (Exception ex)
            {
                // A password was given and the archive did not open: its names are encrypted with another one
                throw Translate(ex, password, encrypted: !string.IsNullOrEmpty(password));
            }
        }

        /// <summary>Formats SharpCompress reads only as a stream: compressed tars and single compressed files.</summary>
        private static bool StreamOnly(string name)
        {
            var lower = name.ToLowerInvariant();
            return new[] { ".tar.gz", ".tgz", ".tar.bz2", ".tbz2", ".tbz", ".tar.xz", ".txz", ".tar.zst", ".gz", ".bz2", ".xz", ".zst" }
                .Any(lower.EndsWith);
        }

        /// <summary>Lists the entries (at most <paramref name="maxEntries"/>) and the totals.</summary>
        public static ArchiveListing List(IReadOnlyList<FileInfo> volumes, string? password, int maxEntries = 5000)
        {
            using var source = Open(volumes, password);
            try
            {
                var entries = new List<ArchiveEntryInfo>();
                int files = 0, folders = 0;
                long total = 0;
                bool encrypted = false;
                foreach (var (e, _) in Sequence(source))
                {
                    encrypted |= e.IsEncrypted;
                    if (e.IsDirectory) folders++;
                    else
                    {
                        files++;
                        total += Math.Max(0, e.Size);
                    }
                    if (entries.Count < maxEntries)
                        entries.Add(new ArchiveEntryInfo(DisplayKey(e.Key, volumes[0].Name), e.IsDirectory, Math.Max(0, e.Size), Math.Max(0, e.CompressedSize), e.LastModifiedTime, e.IsEncrypted));
                }
                var type = source.Archive?.Type ?? source.Reader!.Type;
                return new ArchiveListing(FormatName(type, volumes[0].Name), volumes.Count, encrypted || source.Archive?.IsEncrypted == true,
                    source.Archive?.IsSolid ?? false, files, folders, total, entries, files + folders > entries.Count);
            }
            catch (ArchiveOperationException) { throw; }
            catch (Exception ex) { throw Translate(ex, password, encrypted: false); }
        }

        /// <summary>
        /// Extracts every entry into <paramref name="destination"/> (an absolute
        /// folder, created when missing), reporting into <paramref name="operation"/>.
        /// Entries that cannot be written are reported as failures and skipped;
        /// errors of the archive itself (password, damage, missing volume, no
        /// space) stop the extraction with an <see cref="ArchiveOperationException"/>.
        /// </summary>
        public static Task ExtractAsync(IReadOnlyList<FileInfo> volumes, string destination, ExtractOptions options, ArchiveOperation operation, CancellationToken ct) =>
            Task.Run(() => Extract(volumes, destination, options, operation, ct), ct);

        private static void Extract(IReadOnlyList<FileInfo> volumes, string destination, ExtractOptions options, ArchiveOperation operation, CancellationToken ct)
        {
            destination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
            using var source = Open(volumes, options.Password);
            bool encrypted = false;
            try
            {
                Directory.CreateDirectory(destination);
                long free = options.FreeSpace ?? FreeSpaceOf(destination);
                long budget = free - options.ReserveBytes;

                // Progress: by bytes written when the totals are known up front,
                // by the position in the file for a stream (sizes come as it is read)
                var streaming = source.Archive == null;
                long inputReported = 0;
                void ReportInput()
                {
                    var position = source.Input!.Position;
                    if (position > inputReported)
                    {
                        operation.AddProcessedBytes(position - inputReported);
                        inputReported = position;
                    }
                }

                if (!streaming)
                {
                    int files = 0;
                    long total = 0;
                    foreach (var e in source.Archive!.Entries)
                    {
                        encrypted |= e.IsEncrypted;
                        if (e.IsDirectory) continue;
                        files++;
                        total += Math.Max(0, e.Size);
                    }
                    encrypted |= source.Archive.IsEncrypted;
                    if (encrypted && string.IsNullOrEmpty(options.Password))
                        throw new ArchiveOperationException(ArchiveErrorCodes.PasswordRequired, "The archive is protected with a password");
                    if (total > budget)
                        throw new ArchiveOperationException(ArchiveErrorCodes.NotEnoughSpace,
                            $"Not enough free space: the archive needs {HelperService.SizeSuffix(total)} and {HelperService.SizeSuffix(Math.Max(0, budget))} are available");
                    operation.SetTotals(files, total);
                }
                else
                {
                    operation.SetTotals(0, source.Input!.Length);
                }

                long written = 0;
                foreach (var (entry, writeTo) in Sequence(source))
                {
                    ct.ThrowIfCancellationRequested();
                    var key = DisplayKey(entry.Key, volumes[0].Name);
                    if (!string.IsNullOrEmpty(entry.LinkTarget))
                    {
                        operation.AddFailure(key, "Links are not extracted");
                        continue;
                    }
                    if (!TryTargetPath(destination, key, out var target, out var reason))
                    {
                        operation.AddFailure(key, reason!);
                        continue;
                    }
                    if (entry.IsDirectory)
                    {
                        if (ThroughLink(destination, target, includeLast: true)) operation.AddFailure(key, "The path goes through a link");
                        else Directory.CreateDirectory(target);
                        continue;
                    }
                    if (ThroughLink(destination, target, includeLast: false))
                    {
                        operation.AddFailure(key, "The path goes through a link");
                        continue;
                    }

                    operation.SetCurrent(key);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    if (File.Exists(target) || Directory.Exists(target))
                    {
                        if (options.Overwrite == OverwriteMode.Skip || Directory.Exists(target) || IsLink(target))
                        {
                            if (!streaming) operation.AddProcessedBytes(Math.Max(0, entry.Size));
                            operation.AddProcessedFile();
                            continue;
                        }
                        if (options.Overwrite == OverwriteMode.Rename) target = FreeName(target);
                    }

                    try
                    {
                        using (var file = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
                        using (var counter = new CountingStream(file, delta =>
                        {
                            written += delta;
                            if (written > budget)
                                throw new ArchiveOperationException(ArchiveErrorCodes.NotEnoughSpace, "The disk is running out of space: the extraction was stopped");
                            if (streaming) ReportInput();
                            else operation.AddProcessedBytes(delta);
                        }, ct))
                        {
                            writeTo(counter);
                        }
                        if (entry.LastModifiedTime is { } modified)
                        {
                            try { File.SetLastWriteTime(target, modified); } catch { /* not important */ }
                        }
                        operation.AddProcessedFile();
                        if (streaming) ReportInput();
                    }
                    catch (Exception ex)
                    {
                        TryDelete(target);
                        if (ex is OperationCanceledException or ArchiveOperationException) throw;
                        // Damage / password errors of the archive stop everything; disk errors of one file do not
                        if (ex is SharpCompressException or InvalidDataException) throw Translate(ex, options.Password, encrypted || entry.IsEncrypted);
                        operation.AddFailure(key, ex.Message);
                    }
                }
            }
            catch (ArchiveOperationException) { throw; }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { throw Translate(ex, options.Password, encrypted); }
        }

        /// <summary>
        /// The entries in archive order with a way to write each one: solid
        /// archives and 7z are read sequentially (random access would decode
        /// the solid block again for every entry), the others entry by entry.
        /// </summary>
        private static IEnumerable<(IEntry Entry, Action<Stream> WriteTo)> Sequence(Source source)
        {
            if (source.Reader is { } streamReader)
            {
                while (streamReader.MoveToNextEntry())
                    yield return (streamReader.Entry, stream => streamReader.WriteEntryTo(stream));
                yield break;
            }
            var archive = source.Archive!;
            if (archive.Type == ArchiveType.SevenZip || archive.IsSolid)
            {
                using var reader = archive.ExtractAllEntries();
                while (reader.MoveToNextEntry())
                    yield return (reader.Entry, stream => reader.WriteEntryTo(stream));
            }
            else
            {
                foreach (var entry in archive.Entries)
                {
                    yield return (entry, stream =>
                    {
                        using var input = entry.OpenEntryStream();
                        input.CopyTo(stream);
                    });
                }
            }
        }

        /// <summary>
        /// The absolute path an entry is written to, or why it is refused:
        /// absolute, drive-qualified, <c>..</c> segments, or empty.
        /// Characters Windows cannot store are replaced with <c>_</c>.
        /// </summary>
        public static bool TryTargetPath(string destination, string? key, out string target, out string? reason)
        {
            target = string.Empty;
            reason = null;
            var normalized = (key ?? string.Empty).Replace('\\', '/');
            if (normalized.StartsWith('/') || (normalized.Length > 1 && normalized[1] == ':'))
            {
                reason = "Absolute paths are not extracted";
                return false;
            }
            var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(s => s != ".").ToList();
            if (segments.Count == 0)
            {
                reason = "The entry has no name";
                return false;
            }
            if (segments.Any(s => s == ".." || s.Trim() == ".."))
            {
                reason = "Paths that leave the destination are not extracted";
                return false;
            }
            var invalid = Path.GetInvalidFileNameChars();
            var safe = segments.Select(s => new string(s.Select(c => invalid.Contains(c) ? '_' : c).ToArray())).ToArray();
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(new[] { destination }.Concat(safe).ToArray())));
            if (!LocalPathGuard.IsSameOrInside(destination, full) || string.Equals(full, destination, StringComparison.OrdinalIgnoreCase))
            {
                reason = "Paths that leave the destination are not extracted";
                return false;
            }
            target = full;
            return true;
        }

        /// <summary>True when a folder between <paramref name="root"/> and <paramref name="target"/> (and the target itself with <paramref name="includeLast"/>) is a link.</summary>
        public static bool ThroughLink(string root, string target, bool includeLast)
        {
            var relative = Path.GetRelativePath(root, target);
            var segments = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var current = root;
            var count = includeLast ? segments.Length : segments.Length - 1;
            for (int i = 0; i < count; i++)
            {
                current = Path.Combine(current, segments[i]);
                if (IsLink(current)) return true;
                if (!Directory.Exists(current) && !File.Exists(current)) return false;
            }
            return false;
        }

        private static bool IsLink(string path)
        {
            try
            {
                FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
                return info.Exists && (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.LinkTarget != null);
            }
            catch
            {
                return false;
            }
        }

        /// <summary><c>a.txt</c> → <c>a (1).txt</c>, <c>a (2).txt</c>... (the first name not taken).</summary>
        public static string FreeName(string path)
        {
            var dir = Path.GetDirectoryName(path)!;
            var name = Path.GetFileNameWithoutExtension(path);
            var ext = Path.GetExtension(path);
            for (int i = 1; ; i++)
            {
                var candidate = Path.Combine(dir, $"{name} ({i}){ext}");
                if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
            }
        }

        private static long FreeSpaceOf(string folder)
        {
            try
            {
                return new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace;
            }
            catch
            {
                return long.MaxValue / 2; // unknown (some container mounts): only the reserve is enforced
            }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        /// <summary>The entry name; a single-file .gz/.bz2/.xz without one is named after the archive.</summary>
        private static string DisplayKey(string? key, string archiveName)
        {
            if (!string.IsNullOrWhiteSpace(key)) return key.Replace('\\', '/');
            var set = ArchiveNames.SetOf(archiveName);
            return set?.BaseName ?? Path.GetFileNameWithoutExtension(archiveName);
        }

        private static string FormatName(ArchiveType type, string firstVolume)
        {
            var lower = firstVolume.ToLowerInvariant();
            if (type == ArchiveType.Tar)
            {
                if (lower.EndsWith(".gz") || lower.EndsWith(".tgz")) return "tar.gz";
                if (lower.EndsWith(".bz2") || lower.EndsWith(".tbz2") || lower.EndsWith(".tbz")) return "tar.bz2";
                if (lower.EndsWith(".xz") || lower.EndsWith(".txz")) return "tar.xz";
                if (lower.EndsWith(".zst")) return "tar.zst";
            }
            return type switch
            {
                ArchiveType.SevenZip => "7z",
                ArchiveType.GZip => "gz",
                _ => type.ToString().ToLowerInvariant()
            };
        }

        /// <summary>Maps the exceptions of SharpCompress to the codes the clients understand.</summary>
        public static ArchiveOperationException Translate(Exception ex, string? password, bool encrypted)
        {
            if (ex is ArchiveOperationException own) return own;
            var hasPassword = !string.IsNullOrEmpty(password);
            switch (ex)
            {
                case SharpCompress.Common.CryptographicException:
                    return hasPassword
                        ? new ArchiveOperationException(ArchiveErrorCodes.WrongPassword, "The password is not correct", ex)
                        : new ArchiveOperationException(ArchiveErrorCodes.PasswordRequired, "The archive is protected with a password", ex);
                case MultiVolumeExtractionException:
                case MultipartStreamRequiredException:
                case IncompleteArchiveException:
                    return new ArchiveOperationException(ArchiveErrorCodes.MissingVolume, "A volume of the archive is missing or incomplete", ex);
                case NotSupportedException:
                    return new ArchiveOperationException(ArchiveErrorCodes.Unsupported, "This archive format or compression method is not supported", ex);
            }
            if (encrypted && hasPassword && ex is SharpCompressException or InvalidDataException or InvalidOperationException)
                return new ArchiveOperationException(ArchiveErrorCodes.WrongPassword, "The password is not correct", ex);
            if (ex.Message.Contains("Cannot determine", StringComparison.OrdinalIgnoreCase))
                return new ArchiveOperationException(ArchiveErrorCodes.Unsupported, "Not an archive, or a format that is not supported", ex);
            if (ex is SharpCompressException or InvalidDataException or EndOfStreamException or InvalidOperationException)
                return new ArchiveOperationException(ArchiveErrorCodes.Corrupt, "The archive is damaged or incomplete", ex);
            return new ArchiveOperationException(ArchiveErrorCodes.Corrupt, ex.Message, ex);
        }
    }

    /// <summary>
    /// A write-only wrapper that reports the bytes written (in batches of about
    /// 1 MB, the rest on dispose) and honours cancellation.
    /// </summary>
    internal sealed class CountingStream : Stream
    {
        private readonly Stream _inner;
        private readonly Action<long> _report;
        private readonly CancellationToken _ct;
        private long _pending;

        public CountingStream(Stream inner, Action<long> report, CancellationToken ct)
        {
            _inner = inner;
            _report = report;
            _ct = ct;
        }

        private void Count(int bytes)
        {
            _ct.ThrowIfCancellationRequested();
            _pending += bytes;
            if (_pending >= 1024 * 1024) Flush(true);
        }

        private void Flush(bool report)
        {
            if (!report || _pending == 0) return;
            var delta = _pending;
            _pending = 0;
            _report(delta);
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            _inner.Write(buffer, offset, count);
            Count(count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            _inner.Write(buffer);
            Count(buffer.Length);
        }

        public override void WriteByte(byte value)
        {
            _inner.WriteByte(value);
            Count(1);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { Flush(true); }
                finally { _inner.Dispose(); }
            }
            base.Dispose(disposing);
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _inner.Length;
        public override long Position { get => _inner.Position; set => throw new NotSupportedException(); }
        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
