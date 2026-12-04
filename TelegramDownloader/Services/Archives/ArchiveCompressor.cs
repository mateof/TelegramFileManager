using System.Formats.Tar;
using System.IO.Compression;

namespace TelegramDownloader.Services.Archives
{
    /// <summary>Archive formats the server can create.</summary>
    public static class CompressFormats
    {
        public const string Zip = "zip";
        public const string TarGz = "tar.gz";
        public const string SevenZip = "7z";

        /// <summary>The formats this server can create (7z only with 7-Zip installed).</summary>
        public static IReadOnlyList<string> Available => SevenZipTool.Available ? new[] { Zip, SevenZip, TarGz } : new[] { Zip, TarGz };

        public static bool IsKnown(string? format) => format is Zip or TarGz or SevenZip;

        public static string Extension(string format) => format switch
        {
            TarGz => ".tar.gz",
            SevenZip => ".7z",
            _ => ".zip"
        };
    }

    /// <summary>Compression levels of <see cref="ArchiveCompressor"/>.</summary>
    public static class CompressLevels
    {
        public const string Fastest = "fastest";
        public const string Normal = "normal";
        public const string Maximum = "maximum";

        public static bool IsKnown(string? level) => level is Fastest or Normal or Maximum;
    }

    /// <summary>A file to add: its absolute path and its name inside the archive.</summary>
    public sealed record CompressItem(string AbsolutePath, string EntryName, long Size, DateTime Modified);

    /// <summary>
    /// Creates zip (System.IO.Compression), tar.gz (System.Formats.Tar) and 7z
    /// (7-Zip command line) archives. The archive is written next to its final
    /// name as <c>.partial</c> and renamed when complete, so a failed or
    /// cancelled run never leaves a half archive with the real name.
    /// </summary>
    public static class ArchiveCompressor
    {
        /// <summary>
        /// The files under <paramref name="sources"/> (absolute files or folders,
        /// all inside <paramref name="baseFolder"/>), named relative to it.
        /// Links are skipped (reported in <paramref name="skipped"/>), never followed.
        /// Empty folders are returned in <paramref name="emptyFolders"/>.
        /// </summary>
        public static List<CompressItem> Collect(string baseFolder, IEnumerable<string> sources, List<string> skipped, List<string> emptyFolders, CancellationToken ct)
        {
            var items = new List<CompressItem>();
            string Name(string path) => System.IO.Path.GetRelativePath(baseFolder, path).Replace('\\', '/');

            void Walk(DirectoryInfo dir)
            {
                ct.ThrowIfCancellationRequested();
                var any = false;
                foreach (var info in dir.EnumerateFileSystemInfos())
                {
                    any = true;
                    if (IsLink(info))
                    {
                        skipped.Add(Name(info.FullName));
                        continue;
                    }
                    if (info is DirectoryInfo sub) Walk(sub);
                    else if (info is FileInfo f) items.Add(new CompressItem(f.FullName, Name(f.FullName), f.Length, f.LastWriteTime));
                }
                if (!any) emptyFolders.Add(Name(dir.FullName));
            }

            foreach (var source in sources)
            {
                if (Directory.Exists(source))
                {
                    var dir = new DirectoryInfo(source);
                    if (IsLink(dir)) skipped.Add(Name(source));
                    else Walk(dir);
                }
                else if (File.Exists(source))
                {
                    var file = new FileInfo(source);
                    if (IsLink(file)) skipped.Add(Name(source));
                    else items.Add(new CompressItem(file.FullName, Name(file.FullName), file.Length, file.LastWriteTime));
                }
            }
            return items;
        }

        private static bool IsLink(FileSystemInfo info) => info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.LinkTarget != null;

        /// <summary>Writes the archive to <paramref name="output"/> (which must not exist yet).</summary>
        public static async Task CreateAsync(string format, string level, string baseFolder, IReadOnlyList<CompressItem> items,
            IReadOnlyList<string> emptyFolders, string output, ArchiveOperation operation, CancellationToken ct)
        {
            var partial = output + ".partial";
            operation.SetTotals(items.Count, items.Sum(i => i.Size));
            try
            {
                switch (format)
                {
                    case CompressFormats.SevenZip:
                        long total = items.Sum(i => i.Size), reported = 0;
                        await SevenZipTool.CreateAsync(baseFolder, items.Select(i => i.EntryName).ToList(), partial,
                            level switch { CompressLevels.Fastest => 1, CompressLevels.Maximum => 9, _ => 5 },
                            percent =>
                            {
                                var now = total * percent / 100;
                                if (now > reported)
                                {
                                    operation.AddProcessedBytes(now - reported);
                                    reported = now;
                                }
                            }, ct);
                        if (total > reported) operation.AddProcessedBytes(total - reported);
                        foreach (var _ in items) operation.AddProcessedFile();
                        break;
                    case CompressFormats.TarGz:
                        await Task.Run(() => WriteTarGz(level, items, emptyFolders, partial, operation, ct), ct);
                        break;
                    default:
                        await Task.Run(() => WriteZip(level, items, emptyFolders, partial, operation, ct), ct);
                        break;
                }
                File.Move(partial, output);
            }
            catch
            {
                try { if (File.Exists(partial)) File.Delete(partial); } catch { }
                throw;
            }
        }

        private static CompressionLevel ZipLevel(string level) => level switch
        {
            CompressLevels.Fastest => CompressionLevel.Fastest,
            CompressLevels.Maximum => CompressionLevel.SmallestSize,
            _ => CompressionLevel.Optimal
        };

        private static void WriteZip(string level, IReadOnlyList<CompressItem> items, IReadOnlyList<string> emptyFolders, string path, ArchiveOperation operation, CancellationToken ct)
        {
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            using var zip = new ZipArchive(file, ZipArchiveMode.Create);
            foreach (var folder in emptyFolders) zip.CreateEntry(folder.TrimEnd('/') + "/");
            foreach (var item in items)
            {
                ct.ThrowIfCancellationRequested();
                operation.SetCurrent(item.EntryName);
                try
                {
                    var entry = zip.CreateEntry(item.EntryName, ZipLevel(level));
                    entry.LastWriteTime = item.Modified;
                    using var input = new FileStream(item.AbsolutePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    using var output = new CountingStream(entry.Open(), operation.AddProcessedBytes, ct);
                    input.CopyTo(output);
                    operation.AddProcessedFile();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // An empty entry stays for the unreadable file: the zip itself is still valid
                    operation.AddFailure(item.EntryName, ex.Message);
                }
            }
        }

        private static void WriteTarGz(string level, IReadOnlyList<CompressItem> items, IReadOnlyList<string> emptyFolders, string path, ArchiveOperation operation, CancellationToken ct)
        {
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var gzip = new GZipStream(file, ZipLevel(level));
            using var tar = new TarWriter(gzip, TarEntryFormat.Pax, leaveOpen: false);
            foreach (var folder in emptyFolders)
                tar.WriteEntry(new PaxTarEntry(TarEntryType.Directory, folder.TrimEnd('/') + "/"));
            foreach (var item in items)
            {
                ct.ThrowIfCancellationRequested();
                operation.SetCurrent(item.EntryName);
                FileStream input;
                try
                {
                    input = new FileStream(item.AbsolutePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    operation.AddFailure(item.EntryName, ex.Message);
                    continue;
                }
                using (input)
                {
                    var entry = new PaxTarEntry(TarEntryType.RegularFile, item.EntryName)
                    {
                        ModificationTime = item.Modified,
                        DataStream = new ReadCountingStream(input, operation.AddProcessedBytes, ct)
                    };
                    tar.WriteEntry(entry);
                }
                operation.AddProcessedFile();
            }
        }

        /// <summary>The name the archive gets: the wanted one, or " (1)", " (2)"... when taken.</summary>
        public static string FreeArchivePath(string folder, string baseName, string format)
        {
            var ext = CompressFormats.Extension(format);
            var candidate = System.IO.Path.Combine(folder, baseName + ext);
            for (int i = 1; File.Exists(candidate) || Directory.Exists(candidate) || File.Exists(candidate + ".partial"); i++)
                candidate = System.IO.Path.Combine(folder, $"{baseName} ({i}){ext}");
            return candidate;
        }
    }

    /// <summary>A read-only wrapper that reports the bytes read (batched) and honours cancellation.</summary>
    internal sealed class ReadCountingStream : Stream
    {
        private readonly Stream _inner;
        private readonly Action<long> _report;
        private readonly CancellationToken _ct;
        private long _pending;

        public ReadCountingStream(Stream inner, Action<long> report, CancellationToken ct)
        {
            _inner = inner;
            _report = report;
            _ct = ct;
        }

        private int Count(int read)
        {
            _ct.ThrowIfCancellationRequested();
            _pending += read;
            if (_pending >= 1024 * 1024 || (read == 0 && _pending > 0))
            {
                _report(_pending);
                _pending = 0;
            }
            return read;
        }

        public override int Read(byte[] buffer, int offset, int count) => Count(_inner.Read(buffer, offset, count));
        public override int Read(Span<byte> buffer) => Count(_inner.Read(buffer));

        public override bool CanRead => true;
        public override bool CanSeek => _inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => _inner.Length;
        public override long Position { get => _inner.Position; set => _inner.Position = value; }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
