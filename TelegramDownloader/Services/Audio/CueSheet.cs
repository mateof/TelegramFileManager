using System.Globalization;
using System.Text;

namespace TelegramDownloader.Services.Audio
{
    /// <summary>One track of a cue sheet.</summary>
    public sealed class CueTrack
    {
        public int Number { get; init; }
        public string? Title { get; set; }
        public string? Performer { get; set; }
        /// <summary>Where the track starts in its file (<c>INDEX 01</c>), in seconds.</summary>
        public double Start { get; set; }
        /// <summary>The <c>FILE</c> line the track belongs to.</summary>
        public string File { get; init; } = string.Empty;
    }

    /// <summary>
    /// A cue sheet: the text file that splits one long audio file (an album
    /// ripped to a single FLAC, APE, WAV or MP3) into tracks.
    /// </summary>
    public sealed class CueSheet
    {
        public string? Title { get; set; }
        public string? Performer { get; set; }
        public string? Date { get; set; }
        public string? Genre { get; set; }
        /// <summary>The audio files named by <c>FILE</c> lines, in order.</summary>
        public List<string> Files { get; } = new();
        public List<CueTrack> Tracks { get; } = new();

        /// <summary>Cue sheets are small; anything bigger is not one.</summary>
        public const long MaxBytes = 512 * 1024;

        static CueSheet()
        {
            // Windows-1252, the usual encoding of cue sheets written by EAC and foobar2000.
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }

        /// <summary>
        /// Text of a cue sheet: UTF-8 (with or without BOM) when the bytes are
        /// valid UTF-8, UTF-16 with a BOM, Windows-1252 otherwise.
        /// </summary>
        public static string Decode(byte[] bytes)
        {
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            try
            {
                return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                return Encoding.GetEncoding(1252).GetString(bytes);
            }
        }

        public static CueSheet Parse(byte[] bytes) => Parse(Decode(bytes));

        /// <summary>
        /// Reads the commands the players need (<c>FILE</c>, <c>TRACK</c>,
        /// <c>TITLE</c>, <c>PERFORMER</c>, <c>INDEX</c>, <c>REM DATE</c> and
        /// <c>REM GENRE</c>) and ignores the rest. Only audio tracks are kept.
        /// A track starts at <c>INDEX 01</c>, or <c>INDEX 00</c> when it has
        /// no 01.
        /// </summary>
        public static CueSheet Parse(string text)
        {
            var sheet = new CueSheet();
            string? file = null;
            CueTrack? track = null;
            bool trackIsAudio = false;
            double? index00 = null;
            bool hasIndex01 = false;

            void Close()
            {
                if (track != null && trackIsAudio && (hasIndex01 || index00 != null))
                {
                    if (!hasIndex01) track.Start = index00!.Value;
                    sheet.Tracks.Add(track);
                }
                track = null;
                index00 = null;
                hasIndex01 = false;
            }

            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim().TrimEnd('\r');
                if (line.Length == 0) continue;
                var (command, rest) = SplitCommand(line);

                switch (command)
                {
                    case "FILE":
                        Close();
                        file = FileName(rest);
                        if (!string.IsNullOrEmpty(file)) sheet.Files.Add(file);
                        break;
                    case "TRACK":
                    {
                        Close();
                        var parts = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (file == null || parts.Length == 0 || !int.TryParse(parts[0], out var number)) break;
                        trackIsAudio = parts.Length < 2 || parts[1].Equals("AUDIO", StringComparison.OrdinalIgnoreCase);
                        track = new CueTrack { Number = number, File = file };
                        break;
                    }
                    case "TITLE":
                        if (track != null) track.Title = Value(rest);
                        else sheet.Title = Value(rest);
                        break;
                    case "PERFORMER":
                        if (track != null) track.Performer = Value(rest);
                        else sheet.Performer = Value(rest);
                        break;
                    case "INDEX":
                    {
                        if (track == null) break;
                        var parts = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length < 2 || !int.TryParse(parts[0], out var which)) break;
                        var at = ParseTime(parts[1]);
                        if (at == null) break;
                        if (which == 1) { track.Start = at.Value; hasIndex01 = true; }
                        else if (which == 0) index00 = at.Value;
                        break;
                    }
                    case "REM":
                    {
                        if (track != null) break;
                        var (key, value) = SplitCommand(rest);
                        if (key == "DATE") sheet.Date = Value(value);
                        else if (key == "GENRE") sheet.Genre = Value(value);
                        break;
                    }
                }
            }
            Close();

            // Inherit the album performer, like players do.
            foreach (var t in sheet.Tracks)
                t.Performer ??= sheet.Performer;
            return sheet;
        }

        /// <summary><c>mm:ss:ff</c> (75 frames a second) in seconds.</summary>
        public static double? ParseTime(string value)
        {
            var parts = value.Split(':');
            if (parts.Length != 3) return null;
            if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var m) ||
                !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var s) ||
                !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var f))
                return null;
            return Math.Round(m * 60 + s + f / 75.0, 3);
        }

        private static (string Command, string Remainder) SplitCommand(string line)
        {
            var space = line.IndexOf(' ');
            if (space < 0) return (line.ToUpperInvariant(), string.Empty);
            return (line[..space].ToUpperInvariant(), line[(space + 1)..].Trim());
        }

        /// <summary>A quoted or bare value; empty values become null.</summary>
        private static string? Value(string rest)
        {
            var v = rest.Trim();
            if (v.Length >= 2 && v[0] == '"')
            {
                var end = v.LastIndexOf('"');
                v = end > 0 ? v[1..end] : v[1..];
            }
            v = v.Trim();
            return v.Length == 0 ? null : v;
        }

        /// <summary><c>FILE "name.flac" WAVE</c>: the name, without the file type.</summary>
        private static string? FileName(string rest)
        {
            var v = rest.Trim();
            if (v.StartsWith('"'))
            {
                var end = v.IndexOf('"', 1);
                return end > 0 ? v[1..end] : v[1..];
            }
            var lastSpace = v.LastIndexOf(' ');
            return lastSpace > 0 ? v[..lastSpace] : v;
        }

        /// <summary>
        /// Finds the audio file each <c>FILE</c> line names among the files
        /// next to the cue sheet.
        /// </summary>
        /// <remarks>
        /// In order: the exact name (ignoring case); the same name with any
        /// audio extension, because rippers often write <c>album.wav</c> and
        /// the file was converted to FLAC later; for a sheet with one file,
        /// the audio file named like the sheet, and then the only audio file
        /// in the folder.
        /// </remarks>
        /// <param name="cueName">File name of the cue sheet.</param>
        /// <param name="siblings">Names of the files in the same folder.</param>
        /// <param name="isAudio">Whether a file name is an audio file.</param>
        /// <returns>The sibling for each <c>FILE</c> name that was found.</returns>
        public Dictionary<string, string> MatchFiles(string cueName, IReadOnlyCollection<string> siblings, Func<string, bool> isAudio)
        {
            var audio = siblings.Where(isAudio).ToList();
            var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in Files.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var bare = Path.GetFileName(name.Replace('\\', '/'));
                var exact = siblings.FirstOrDefault(s => s.Equals(bare, StringComparison.OrdinalIgnoreCase));
                var sameBase = audio.FirstOrDefault(s =>
                    Path.GetFileNameWithoutExtension(s).Equals(Path.GetFileNameWithoutExtension(bare), StringComparison.OrdinalIgnoreCase));
                var match = exact ?? sameBase;
                if (match == null && Files.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1)
                {
                    match = audio.FirstOrDefault(s =>
                        Path.GetFileNameWithoutExtension(s).Equals(Path.GetFileNameWithoutExtension(cueName), StringComparison.OrdinalIgnoreCase))
                        ?? (audio.Count == 1 ? audio[0] : null);
                }
                if (match != null) found[name] = match;
            }
            return found;
        }

        /// <summary>
        /// Where each track ends: the start of the next track of the same
        /// file, or null for the last one (it plays to the end of the file).
        /// </summary>
        public double? EndOf(CueTrack track)
        {
            var i = Tracks.IndexOf(track);
            if (i < 0 || i + 1 >= Tracks.Count) return null;
            var next = Tracks[i + 1];
            return next.File == track.File && next.Start > track.Start ? next.Start : null;
        }
    }
}
