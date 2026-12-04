using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace TelegramDownloader.Services.Archives
{
    /// <summary>
    /// The 7-Zip command line (<c>7zz</c>, <c>7z</c> or <c>7za</c>), when the
    /// server has it: it is what creates <c>.7z</c> archives. Looked up once in
    /// <c>TFM_7ZIP_PATH</c>, the PATH and the default Windows folder. The Docker
    /// image installs it unless built with <c>INCLUDE_7ZIP=false</c>.
    /// </summary>
    public static class SevenZipTool
    {
        private static readonly Lazy<string?> _path = new(Locate);
        private static readonly Regex Percent = new(@"(\d{1,3})%", RegexOptions.Compiled);

        /// <summary>Full path of the executable, or null when the server has none.</summary>
        public static string? Path => _path.Value;

        public static bool Available => Path != null;

        private static string? Locate()
        {
            var configured = Environment.GetEnvironmentVariable("TFM_7ZIP_PATH");
            if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return configured;

            var names = OperatingSystem.IsWindows() ? new[] { "7zz.exe", "7z.exe", "7za.exe" } : new[] { "7zz", "7z", "7za" };
            var dirs = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
            foreach (var name in names)
                foreach (var dir in dirs)
                {
                    try
                    {
                        var candidate = System.IO.Path.Combine(dir.Trim('"'), name);
                        if (File.Exists(candidate)) return candidate;
                    }
                    catch { /* malformed PATH entry */ }
                }

            if (OperatingSystem.IsWindows())
            {
                foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
                {
                    var candidate = System.IO.Path.Combine(Environment.GetFolderPath(folder), "7-Zip", "7z.exe");
                    if (File.Exists(candidate)) return candidate;
                }
            }
            return null;
        }

        /// <summary>
        /// Creates a 7z archive at <paramref name="output"/> with the files
        /// <paramref name="entries"/> (relative to <paramref name="workingFolder"/>),
        /// reporting the percentage. Killed on cancellation.
        /// </summary>
        public static async Task CreateAsync(string workingFolder, IReadOnlyList<string> entries, string output, int level,
            Action<int> onPercent, CancellationToken ct)
        {
            var exe = Path ?? throw new ArchiveOperationException(ArchiveErrorCodes.ToolMissing, "7-Zip is not installed on the server");
            var listFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"tfm-7z-{Guid.NewGuid():N}.txt");
            await File.WriteAllLinesAsync(listFile, entries, new UTF8Encoding(false), ct);
            try
            {
                var psi = new ProcessStartInfo(exe)
                {
                    WorkingDirectory = workingFolder,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                foreach (var arg in new[] { "a", "-t7z", $"-mx={level}", "-bsp1", "-bso0", "-bse2", "-y", "-scsUTF-8", output, "@" + listFile })
                    psi.ArgumentList.Add(arg);

                using var process = new Process { StartInfo = psi };
                var errors = new StringBuilder();
                process.Start();
                using var registration = ct.Register(() =>
                {
                    try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
                });

                var readOut = Task.Run(async () =>
                {
                    var buffer = new char[256];
                    int read;
                    while ((read = await process.StandardOutput.ReadAsync(buffer, 0, buffer.Length)) > 0)
                    {
                        var matches = Percent.Matches(new string(buffer, 0, read));
                        if (matches.Count > 0 && int.TryParse(matches[^1].Groups[1].Value, out var p)) onPercent(Math.Clamp(p, 0, 100));
                    }
                });
                var readErr = Task.Run(async () => errors.Append(await process.StandardError.ReadToEndAsync()));
                await process.WaitForExitAsync(CancellationToken.None);
                await Task.WhenAll(readOut, readErr);
                ct.ThrowIfCancellationRequested();
                // 0 = ok, 1 = warnings (some file could not be read), anything else = fatal
                if (process.ExitCode > 1)
                    throw new ArchiveOperationException(ArchiveErrorCodes.Corrupt, $"7-Zip failed ({process.ExitCode}): {errors.ToString().Trim()}");
            }
            finally
            {
                try { File.Delete(listFile); } catch { }
            }
        }
    }
}
