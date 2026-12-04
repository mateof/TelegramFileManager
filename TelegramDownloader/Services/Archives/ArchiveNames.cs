using System.Text.RegularExpressions;

namespace TelegramDownloader.Services.Archives
{
    /// <summary>
    /// The volumes of one archive: a single file, or the parts of a multi-volume
    /// archive (<c>x.part1.rar</c>, <c>x.part2.rar</c>; <c>x.rar</c>, <c>x.r00</c>;
    /// <c>x.7z.001</c>, <c>x.7z.002</c>; <c>x.zip</c>, <c>x.z01</c>).
    /// </summary>
    /// <param name="Key">Identifies the set inside its folder (lower case base name + kind).</param>
    /// <param name="BaseName">Name without the archive and volume extensions (<c>x</c>), used for the extraction folder.</param>
    /// <param name="FirstVolume">Name of the volume extraction starts from.</param>
    /// <param name="IsMultiVolume">Named like a volume of a set (it may still have one volume only).</param>
    public sealed record ArchiveSet(string Key, string BaseName, string FirstVolume, bool IsMultiVolume)
    {
        /// <summary>True when <paramref name="fileName"/> is a volume of this set.</summary>
        public bool Contains(string fileName) => ArchiveNames.SetOf(fileName) is { } other && other.Key == Key;
    }

    /// <summary>Recognises archives and multi-volume sets by file name.</summary>
    public static class ArchiveNames
    {
        // name.part1.rar / name.part01.rar
        private static readonly Regex RarPart = new(@"^(?<base>.+)\.part(?<n>\d+)\.rar$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // name.r00, name.r01... (old RAR volumes; the first one is name.rar)
        private static readonly Regex RarOld = new(@"^(?<base>.+)\.r(?<n>\d{2,3})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // name.7z.001, name.zip.001, name.rar.001...
        private static readonly Regex Numbered = new(@"^(?<base>.+)\.(?<ext>7z|zip|rar|tar)\.(?<n>\d{3})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // name.z01, name.z02... (split zip; the last one is name.zip)
        private static readonly Regex ZipPart = new(@"^(?<base>.+)\.z(?<n>\d{2})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Single-file archive extensions, longest first (".tar.gz" before ".gz").</summary>
        private static readonly string[] Extensions =
        {
            ".tar.gz", ".tar.bz2", ".tar.xz", ".tar.zst", ".tgz", ".tbz2", ".tbz", ".txz",
            ".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz", ".zst", ".cbz", ".cbr", ".cb7"
        };

        /// <summary>Formats that can be extracted (shown by the capabilities endpoint).</summary>
        public static IReadOnlyList<string> ExtractFormats { get; } = new[] { "zip", "rar", "7z", "tar", "tar.gz", "tar.bz2", "tar.xz", "gz", "bz2", "xz", "zst" };

        /// <summary>The archive set a file belongs to, or null when it is not an archive.</summary>
        public static ArchiveSet? SetOf(string? fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return null;
            var name = Path.GetFileName(fileName.Replace('\\', '/'));

            var m = RarPart.Match(name);
            if (m.Success)
            {
                var digits = m.Groups["n"].Value.Length;
                var b = m.Groups["base"].Value;
                return new ArchiveSet(b.ToLowerInvariant() + "|rarpart", b, $"{b}.part{1.ToString().PadLeft(digits, '0')}.rar", true);
            }

            m = Numbered.Match(name);
            if (m.Success)
            {
                var b = m.Groups["base"].Value;
                var ext = m.Groups["ext"].Value;
                return new ArchiveSet($"{b.ToLowerInvariant()}|{ext.ToLowerInvariant()}.nnn", b, $"{b}.{ext}.001", true);
            }

            m = RarOld.Match(name);
            if (m.Success)
            {
                var b = m.Groups["base"].Value;
                return new ArchiveSet(b.ToLowerInvariant() + "|rarold", b, b + ".rar", true);
            }

            m = ZipPart.Match(name);
            if (m.Success)
            {
                var b = m.Groups["base"].Value;
                return new ArchiveSet(b.ToLowerInvariant() + "|zipsplit", b, b + ".zip", true);
            }

            foreach (var ext in Extensions)
            {
                if (!name.EndsWith(ext, StringComparison.OrdinalIgnoreCase) || name.Length == ext.Length) continue;
                var b = name[..^ext.Length];
                // name.rar may be the first volume of an old-style set (name.r00...);
                // name.zip may be the last one of a split zip (name.z01...). The set key
                // is shared so the siblings are found; FirstVolume is this file.
                var key = ext.ToLowerInvariant() switch
                {
                    ".rar" => b.ToLowerInvariant() + "|rarold",
                    ".zip" => b.ToLowerInvariant() + "|zipsplit",
                    _ => b.ToLowerInvariant() + "|" + ext.ToLowerInvariant()
                };
                return new ArchiveSet(key, b, name, false);
            }
            return null;
        }

        /// <summary>True when the file name is an archive or a volume of one.</summary>
        public static bool IsArchive(string? fileName) => SetOf(fileName) != null;

        /// <summary>
        /// The volumes of <paramref name="set"/> present in <paramref name="folder"/>,
        /// in reading order (the first volume first). Empty when the first volume is missing.
        /// </summary>
        public static IReadOnlyList<FileInfo> VolumesIn(string folder, ArchiveSet set)
        {
            var dir = new DirectoryInfo(folder);
            if (!dir.Exists) return Array.Empty<FileInfo>();
            var files = dir.EnumerateFiles()
                .Where(f => !f.Attributes.HasFlag(FileAttributes.ReparsePoint) && set.Contains(f.Name))
                .ToList();
            if (files.Count == 0) return Array.Empty<FileInfo>();
            var kind = set.Key[(set.Key.IndexOf('|') + 1)..];
            if (kind == "rarpart" || kind.EndsWith(".nnn", StringComparison.Ordinal))
            {
                // part1 / .001 first, whatever the zero padding of the names
                var ordered = files.OrderBy(f => VolumeNumber(f.Name)).ToList();
                return VolumeNumber(ordered[0].Name) == 1 ? ordered : Array.Empty<FileInfo>();
            }
            var first = files.FirstOrDefault(f => string.Equals(f.Name, set.FirstVolume, StringComparison.OrdinalIgnoreCase));
            if (first == null) return Array.Empty<FileInfo>();
            if (kind == "zipsplit")
            {
                // Split zip: name.z01, name.z02 ... then name.zip last
                return files.Where(f => f != first).OrderBy(f => VolumeNumber(f.Name)).Append(first).ToList();
            }
            return files.OrderBy(f => f == first ? -1 : VolumeNumber(f.Name)).ToList();
        }

        /// <summary>Number of a volume (1 for part1 / .001, 0 for .r00 / .z00...); -1 for the plain name.</summary>
        public static int VolumeNumber(string fileName)
        {
            var name = Path.GetFileName(fileName);
            foreach (var regex in new[] { RarPart, Numbered, RarOld, ZipPart })
            {
                var m = regex.Match(name);
                if (m.Success && int.TryParse(m.Groups["n"].Value, out var n)) return n;
            }
            return -1;
        }
    }
}
