namespace TelegramDownloader.Services.Storage
{
    /// <summary>One part of the server temporary folder, with what it holds.</summary>
    public sealed class TempFolderSection
    {
        /// <summary><c>cache</c>, <c>transcoded</c>, <c>strm</c> or <c>other</c>.</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Path relative to the local root (for the local files API), e.g. <c>temp/_temp</c>.</summary>
        public string? Path { get; set; }

        public long Bytes { get; set; }
        public int Files { get; set; }
    }

    /// <summary>What the server temporary folder (<c>local/temp</c>) holds.</summary>
    public sealed class TempFolderSummaryDto
    {
        /// <summary>Path of the folder relative to the local root: <c>temp</c>.</summary>
        public string Path { get; set; } = "temp";
        public long TotalBytes { get; set; }
        public int TotalFiles { get; set; }

        /// <summary>
        /// <c>cache</c>: files played or preloaded (<c>_temp</c>, emptied by
        /// <c>POST /api/v1/local/cache/clear</c>); <c>transcoded</c>: audio
        /// converted with FFmpeg (<c>_temp/transcoded</c>, also emptied by it);
        /// <c>strm</c>: exported STRM files; <c>other</c>: everything else
        /// (uploads from the browser in progress, imports...).
        /// </summary>
        public List<TempFolderSection> Sections { get; set; } = new();
    }

    /// <summary>Adds up the temporary folder by section. Unreadable entries are skipped.</summary>
    public static class TempFolderSummary
    {
        public static TempFolderSummaryDto Compute(string tempDir)
        {
            var cache = new TempFolderSection { Id = "cache", Path = "temp/_temp" };
            var transcoded = new TempFolderSection { Id = "transcoded", Path = "temp/_temp/transcoded" };
            var strm = new TempFolderSection { Id = "strm", Path = "temp/Strm" };
            var other = new TempFolderSection { Id = "other", Path = "temp" };
            var result = new TempFolderSummaryDto { Sections = { cache, transcoded, strm, other } };
            if (!Directory.Exists(tempDir))
                return result;

            string cacheDir = System.IO.Path.Combine(tempDir, "_temp") + System.IO.Path.DirectorySeparatorChar;
            string transcodedDir = System.IO.Path.Combine(tempDir, "_temp", "transcoded") + System.IO.Path.DirectorySeparatorChar;
            string strmDir = System.IO.Path.Combine(tempDir, "Strm") + System.IO.Path.DirectorySeparatorChar;
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var file in new DirectoryInfo(tempDir).EnumerateFiles("*", options))
            {
                long length;
                try { length = file.Length; }
                catch (IOException) { continue; }
                string full = file.FullName;
                var section = full.StartsWith(transcodedDir, StringComparison.OrdinalIgnoreCase) ? transcoded
                    : full.StartsWith(cacheDir, StringComparison.OrdinalIgnoreCase) ? cache
                    : full.StartsWith(strmDir, StringComparison.OrdinalIgnoreCase) ? strm
                    : other;
                section.Bytes += length;
                section.Files++;
                result.TotalBytes += length;
                result.TotalFiles++;
            }
            return result;
        }
    }
}
