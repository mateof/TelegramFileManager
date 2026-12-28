using Microsoft.Extensions.Logging.Abstractions;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Api;
using TelegramDownloader.Models.Library;
using TelegramDownloader.Services.Library;

namespace Test.Library
{
    /// <summary>Movies of a saga that went to another title, where to find them, and the titles with repeated files.</summary>
    public class FindFileTest
    {
        private FakeLibraryDb _db = null!;
        private FakeProvider _provider = null!;
        private LibraryScanService _scan = null!;
        private LibraryService _library = null!;

        [SetUp]
        public void SetUp()
        {
            _db = new FakeLibraryDb();
            _provider = new FakeProvider("tmdb");
            var source = new FakeProviderSource();
            source.Providers.Add(_provider);
            _scan = new LibraryScanService(_db, source, NullLogger<LibraryScanService>.Instance);
            _library = new LibraryService(_db, _scan, source, null!, NullLogger<LibraryService>.Instance, new FixedLibraryProfile(WebUser.AdminId));
        }

        [TestCase("Spider-Man (2002).mkv", "Spider-Man", 2002)]
        [TestCase("Spider-Man.2002.1080p.BluRay.x264-GRP.mkv", "Spider-Man", 2002)]
        [TestCase("Spider-Man.mkv", "Spider-Man", null)]
        [TestCase("X-Men (2000).mkv", "X-Men", 2000)]
        [TestCase("X-MEN.mkv", "X-MEN", null)]
        [TestCase("Ant-Man.mkv", "Ant-Man", null)]
        [TestCase("WALL-E.mkv", "WALL-E", null)]
        [TestCase("Kick-Ass.2010.mkv", "Kick-Ass", 2010)]
        [TestCase("Rambo - Acorralado (1982).mkv", "Rambo - Acorralado", 1982)]
        [TestCase("Rocky - II.mkv", "Rocky - II", null)]
        [TestCase("Rocky-II.mkv", "Rocky-II", null)]
        [TestCase("007 - Goldeneye (1995).mkv", "007 - Goldeneye", 1995)]
        [TestCase("Some Movie-YIFY.mkv", "Some Movie", null)]
        [TestCase("Some.Movie-x0r.mkv", "Some Movie", null)]
        public void ADashInTheTitleIsNotAReleaseGroup(string name, string title, int? year)
        {
            var parsed = MediaNameParser.Parse(name, "/Peliculas/Saga/", null, LibraryKind.Movie);
            Assert.That((parsed.Title, parsed.Year), Is.EqualTo((title, year)));
        }

        private Task Scan() => _scan.ScanAsync(new LibraryScanState { Running = true }, _db.Channels.Keys.ToList(), false, CancellationToken.None);

        [Test]
        public async Task TheNextScanMovesAFileThatWentToAnotherMovie()
        {
            _provider.Add(LibraryKind.Movie, "557", "Spider-Man", 2002);
            _provider.Add(LibraryKind.Movie, "9613", "Spider", 2002);
            _db.AddChannelFile("100", "Spider-Man (2002).mkv", "/Pelis/Spider-Man/");
            await Scan();
            var file = _db.Files.Values.Single();
            Assert.That(_db.Items[file.ItemId!].ProviderId, Is.EqualTo("557"));

            // As the previous version left it: "Spider", and sure of it
            var wrong = new LibraryItem { Id = "wrong", Kind = LibraryKind.Movie, Provider = "tmdb", ProviderId = "9613", Title = "Spider", FileCount = 1 };
            _db.Items["wrong"] = wrong;
            file.ItemId = "wrong";
            file.Parsed = new ParsedName { Title = "Spider", Year = 2002 };
            await Scan();

            Assert.That(_db.Items[_db.Files.Values.Single().ItemId!].ProviderId, Is.EqualTo("557"));
            Assert.That(_db.Items.ContainsKey("wrong"), Is.False);
        }

        private void Add(string id, string kind, params (string Name, int? Episode)[] files)
        {
            _db.Items[id] = new LibraryItem { Id = id, Kind = kind, Title = id, FileCount = files.Length };
            foreach (var (name, episode) in files)
            {
                var file = new LibraryFile { ChannelId = 100, FileId = id + name, FileName = name, FolderPath = $"/Pelis/{id}/", ItemId = id, Kind = kind, Season = episode == null ? null : 1, Episode = episode, Status = LibraryFileStatus.Matched };
                _db.Files[file.Key] = file;
            }
        }

        [Test]
        public async Task DuplicatesAreTheSameMovieOrEpisodeTwice()
        {
            Add("one", LibraryKind.Movie, ("a.mkv", null));
            Add("two", LibraryKind.Movie, ("a.mkv", null), ("b.mkv", null));
            Add("series", LibraryKind.Series, ("1.mkv", 1), ("2.mkv", 2));
            Add("repeated", LibraryKind.Series, ("1.mkv", 1), ("1b.mkv", 1));

            async Task<string[]> Ids(LibraryItemsFilter filter) =>
                (await _library.ListItemsAsync(filter, "title", false, "http://x")).Select(i => i.Id).ToArray();

            Assert.That(await Ids(new LibraryItemsFilter { Duplicates = true, IncludeHidden = true }), Is.EqualTo(new[] { "repeated", "two" }));
            Assert.That(await Ids(new LibraryItemsFilter { Duplicates = true, IncludeHidden = true, Kind = LibraryKind.Movie }), Is.EqualTo(new[] { "two" }));
            Assert.That(await Ids(new LibraryItemsFilter { IncludeHidden = true }), Has.Length.EqualTo(4));
        }

        [Test]
        public async Task AnIdentifiedFileIsFoundByItsFolder()
        {
            Add("Spider", LibraryKind.Movie, ("Spider-Man (2002).mkv", null));
            Add("Otra", LibraryKind.Movie, ("Otra.mkv", null));
            var files = await _library.ListFilesAsync(LibraryFileStatus.Matched, null, "/pelis/spider", "http://x");
            Assert.That(files.Select(f => (f.FileName, f.Item!.Title)), Is.EqualTo(new[] { ("Spider-Man (2002).mkv", "Spider") }));
        }
    }
}
