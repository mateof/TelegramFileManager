using Microsoft.Extensions.Logging.Abstractions;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Library;
using TelegramDownloader.Services.Library;

namespace Test.Library
{
    /// <summary>A channel that leaves the library (deleted, left, its index dropped or no longer chosen) takes its files with it.</summary>
    public class RemovedChannelsTest
    {
        private GeneralConfig _previous = null!;
        private FakeLibraryDb _db = null!;
        private LibraryScanService _scan = null!;

        [SetUp]
        public void SetUp()
        {
            _previous = GeneralConfigStatic.config;
            GeneralConfigStatic.config = new GeneralConfig { LibraryEnabled = true };
            _db = new FakeLibraryDb();
            _scan = new LibraryScanService(_db, new FakeProviderSource(), NullLogger<LibraryScanService>.Instance);
        }

        [TearDown]
        public void TearDown() => GeneralConfigStatic.config = _previous;

        private LibraryItem Item(string title, string kind)
        {
            var item = new LibraryItem { Title = title, Kind = kind };
            _db.Items[item.Id] = item;
            return item;
        }

        private void File(long channel, LibraryItem item, int? episode = null)
        {
            var file = new LibraryFile
            {
                ChannelId = channel,
                FileId = MongoDB.Bson.ObjectId.GenerateNewId().ToString(),
                ItemId = item.Id,
                Status = LibraryFileStatus.Matched,
                Season = episode.HasValue ? 1 : null,
                Episode = episode
            };
            _db.Files[file.Key] = file;
        }

        [Test]
        public async Task Forgetting_a_channel_removes_its_files_and_the_items_left_empty()
        {
            var movie = Item("Solo aquí", LibraryKind.Movie);
            var series = Item("Compartida", LibraryKind.Series);
            File(1, movie);
            File(1, series, 1);
            File(1, series, 2);
            File(2, series, 3);

            var removed = await _scan.ForgetChannelAsync(1);

            Assert.Multiple(() =>
            {
                Assert.That(removed, Is.EqualTo(3));
                Assert.That(_db.Files.Values.All(f => f.ChannelId == 2), Is.True);
                Assert.That(_db.Items.ContainsKey(movie.Id), Is.False, "the movie had files only there");
                Assert.That(_db.Items[series.Id].FileCount, Is.EqualTo(1), "the series keeps the episode of the other channel");
                Assert.That(_db.Items[series.Id].ChannelIds, Is.EqualTo(new[] { 2L }));
            });
        }

        [Test]
        public async Task Forgetting_a_channel_outside_the_library_does_nothing()
        {
            var movie = Item("Otra", LibraryKind.Movie);
            File(2, movie);
            Assert.That(await _scan.ForgetChannelAsync(1), Is.EqualTo(0));
            Assert.That(_db.Items.ContainsKey(movie.Id), Is.True);
        }

        [Test]
        public async Task A_full_scan_forgets_the_channels_no_longer_in_the_library()
        {
            var gone = Item("De un canal borrado", LibraryKind.Movie);
            var excluded = Item("De un canal excluido", LibraryKind.Movie);
            File(1, gone);
            File(3, excluded);
            _db.AddChannelFile("3", "Notas.txt");
            GeneralConfigStatic.config.LibraryExcludedChannels = new List<long> { 3 };

            var state = new LibraryScanState { Running = true };
            await _scan.ScanAsync(state, LibraryScanService.SelectChannels(GeneralConfigStatic.config, await _db.GetChannelDatabaseNames()), false, CancellationToken.None, forgetOthers: true);

            Assert.Multiple(() =>
            {
                Assert.That(_db.Files, Is.Empty);
                Assert.That(_db.Items, Is.Empty);
                Assert.That(state.FilesRemoved, Is.EqualTo(2));
            });
        }

        [Test]
        public async Task A_scan_of_some_channels_leaves_the_others_alone()
        {
            var other = Item("De otro canal", LibraryKind.Movie);
            File(1, other);
            _db.AddChannelFile("2", "Notas.txt");

            await _scan.ScanAsync(new LibraryScanState { Running = true }, new List<string> { "2" }, false, CancellationToken.None);

            Assert.That(_db.Items.ContainsKey(other.Id), Is.True);
        }
    }
}
