using Microsoft.Extensions.Logging.Abstractions;
using TelegramDownloader.Models.Library;
using TelegramDownloader.Services.Library;

namespace Test.Library
{
    /// <summary>"Continue watching" shows one entry per title.</summary>
    public class ContinueWatchingTest
    {
        [Test]
        public async Task ASeriesShowsOnlyItsLastEpisode()
        {
            var db = new FakeLibraryDb();
            db.Items["bestia"] = new LibraryItem { Id = "bestia", Title = "La bestia en mí", Kind = LibraryKind.Series };
            db.Items["mac"] = new LibraryItem { Id = "mac", Title = "MacGyver", Kind = LibraryKind.Series };
            void Half(string fileId, string itemId, int episode, int minutesAgo)
            {
                db.Files[LibraryFile.KeyOf(1, fileId)] = new LibraryFile { ChannelId = 1, FileId = fileId, FileName = fileId + ".mkv", ItemId = itemId, Season = 1, Episode = episode, Status = LibraryFileStatus.Matched };
                db.Watch[LibraryFile.KeyOf(1, fileId)] = new WatchState
                {
                    Id = LibraryFile.KeyOf(1, fileId), ChannelId = 1, FileId = fileId, ItemId = itemId, Season = 1, Episode = episode,
                    PositionMs = 600_000, DurationMs = 3_000_000, LastPlayedAt = DateTime.UtcNow.AddMinutes(-minutesAgo)
                };
            }
            Half("e6", "bestia", 6, 30);
            Half("e7", "bestia", 7, 5);
            Half("m1", "mac", 1, 60);

            var source = new FakeProviderSource();
            var scan = new LibraryScanService(db, source, NullLogger<LibraryScanService>.Instance);
            var library = new LibraryService(db, scan, source, null!, NullLogger<LibraryService>.Instance);

            var entries = await library.ContinueAsync("http://x", 50, includeHidden: true);
            Assert.That(entries.Select(e => e.FileId), Is.EqualTo(new[] { "e7", "m1" }));
        }
    }
}
