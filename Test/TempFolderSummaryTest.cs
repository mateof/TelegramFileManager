using TelegramDownloader.Services.Storage;

namespace Test
{
    /// <summary>The summary of the server temporary folder, by section.</summary>
    public class TempFolderSummaryTest
    {
        private string _dir = null!;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "tfm-temp-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void TearDown()
        {
            try { Directory.Delete(_dir, true); } catch { }
        }

        private void Write(string relative, int bytes)
        {
            string path = Path.Combine(_dir, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, new byte[bytes]);
        }

        [Test]
        public void AddsUpEachSection()
        {
            Write("_temp/1-2-song.mp3", 100);
            Write("_temp/1-3-film.mkv", 1000);
            Write("_temp/transcoded/1-2-song-mp3192.mp3", 40);
            Write("Strm/123/show/s01e01.strm", 5);
            Write("123/upload.part", 7);

            var summary = TempFolderSummary.Compute(_dir);
            var bySection = summary.Sections.ToDictionary(s => s.Id);
            Assert.That(bySection["cache"].Bytes, Is.EqualTo(1100));
            Assert.That(bySection["cache"].Files, Is.EqualTo(2));
            Assert.That(bySection["transcoded"].Bytes, Is.EqualTo(40), "transcoded files are not counted in the cache too");
            Assert.That(bySection["strm"].Bytes, Is.EqualTo(5));
            Assert.That(bySection["other"].Bytes, Is.EqualTo(7));
            Assert.That(summary.TotalBytes, Is.EqualTo(1152));
            Assert.That(summary.TotalFiles, Is.EqualTo(5));
        }

        [Test]
        public void AMissingFolderIsEmpty()
        {
            var summary = TempFolderSummary.Compute(Path.Combine(_dir, "nope"));
            Assert.That(summary.TotalBytes, Is.Zero);
            Assert.That(summary.Sections.Select(s => s.Id), Is.EqualTo(new[] { "cache", "transcoded", "strm", "other" }));
        }
    }
}
