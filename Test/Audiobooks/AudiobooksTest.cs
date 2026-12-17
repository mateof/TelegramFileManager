using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using TelegramDownloader.Data;
using TelegramDownloader.Data.db;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Api;
using TelegramDownloader.Models.Audiobooks;
using TelegramDownloader.Models.Library;
using TelegramDownloader.Services.Audiobooks;
using TelegramDownloader.Services.Library;
using Test.Library;

namespace Test.Audiobooks
{
    /// <summary>What audiobook folder and file names say.</summary>
    public class AudiobookNamesTest
    {
        [Test]
        public void Author_and_title()
        {
            var p = AudiobookNames.Parse("Brandon Sanderson - El imperio final");
            Assert.That((p.Author, p.Title), Is.EqualTo(("Brandon Sanderson", "El imperio final")));
        }

        [Test]
        public void Author_series_number_and_title()
        {
            var p = AudiobookNames.Parse("Brandon Sanderson - Nacidos de la bruma 02 - El Pozo de la Ascensión");
            Assert.That((p.Author, p.Series, p.Sequence, p.Title), Is.EqualTo(("Brandon Sanderson", "Nacidos de la bruma", "2", "El Pozo de la Ascensión")));
        }

        [Test]
        public void Narrator_year_and_noise_are_taken_out()
        {
            var p = AudiobookNames.Parse("Ken Follett - Los pilares de la Tierra (2015) (Narrado por Juan Magraner) [64kbps].m4b");
            Assert.That((p.Author, p.Title, p.Narrator, p.Year), Is.EqualTo(("Ken Follett", "Los pilares de la Tierra", "Juan Magraner", 2015)));
        }

        [Test]
        public void A_leading_number_is_the_order_in_the_series_of_the_folder_above()
        {
            var p = AudiobookNames.Parse("03. La Era de los Héroes", "Nacidos de la bruma");
            Assert.That((p.Title, p.Sequence, p.Series), Is.EqualTo(("La Era de los Héroes", "3", "Nacidos de la bruma")));
        }

        [Test]
        public void The_parent_folder_is_context_unless_generic()
        {
            Assert.That(AudiobookNames.Parse("Dune", "Frank Herbert").Context, Is.EqualTo("Frank Herbert"));
            Assert.That(AudiobookNames.Parse("Dune", "Audiolibros").Context, Is.Null);
        }

        [Test]
        public void Parts_of_one_book_share_a_key()
        {
            Assert.That(AudiobookNames.PartKey("Dune - Parte 1.m4b"), Is.EqualTo(AudiobookNames.PartKey("Dune - Parte 2.m4b")));
            Assert.That(AudiobookNames.PartKey("Dune (CD1).mp3"), Is.EqualTo(AudiobookNames.PartKey("Dune (CD2).mp3")));
            Assert.That(AudiobookNames.PartKey("Harry Potter 1.mp3"), Is.Not.EqualTo(AudiobookNames.PartKey("Harry Potter 2.mp3")));
        }

        [TestCase("CD1", true)]
        [TestCase("Disco 02", true)]
        [TestCase("Parte_3", true)]
        [TestCase("El imperio final", false)]
        public void Disc_folders(string name, bool disc) => Assert.That(AudiobookNames.IsDiscFolder(name), Is.EqualTo(disc));

        [Test]
        public void Natural_order_puts_2_before_10()
        {
            var names = new[] { "10.mp3", "2.mp3", "1.mp3" }.OrderBy(n => n, Comparer<string>.Create(AudiobookNames.NaturalCompare)).ToList();
            Assert.That(names, Is.EqualTo(new[] { "1.mp3", "2.mp3", "10.mp3" }));
        }

        [Test]
        public void Chapter_titles_from_track_names()
        {
            Assert.That(AudiobookNames.ChapterTitleFromFile("03 - La huida.mp3", 2), Is.EqualTo("La huida"));
            Assert.That(AudiobookNames.ChapterTitleFromFile("03.mp3", 2), Is.EqualTo("Capítulo 3"));
        }

        [Test]
        public void Audiobook_folders_are_a_hint_for_the_library()
        {
            Assert.That(LibraryFolderRules.HintFromPath("/Audiolibros/Autor/Libro/"), Is.EqualTo(LibraryRuleKind.Audiobook));
            Assert.That(LibraryRuleKind.IsNotVideoLibrary(LibraryRuleKind.Audiobook), Is.True);
        }
    }

    /// <summary>Which audio files are audiobooks and how they make books.</summary>
    public class AudiobookGrouperTest
    {
        private static BsonFileManagerModel File(string name, string folder) => new()
        {
            Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(),
            Name = name,
            IsFile = true,
            Type = Path.GetExtension(name),
            FilterPath = folder,
            Size = 100,
            MessageId = 1
        };

        [Test]
        public void A_folder_is_a_book_and_its_disc_folders_too()
        {
            var groups = AudiobookGrouper.Group(new GeneralConfig(), 1, new[]
            {
                File("02.mp3", "/Audiolibros/Brandon Sanderson/El imperio final/CD1/"),
                File("01.mp3", "/Audiolibros/Brandon Sanderson/El imperio final/CD1/"),
                File("01.mp3", "/Audiolibros/Brandon Sanderson/El imperio final/CD2/")
            });
            Assert.That(groups, Has.Count.EqualTo(1));
            var book = groups[0];
            Assert.That((book.Name, book.Context, book.FolderPath), Is.EqualTo(("El imperio final", "Brandon Sanderson", "/Audiolibros/Brandon Sanderson/El imperio final/")));
            Assert.That(book.Files.Select(f => f.FilterPath + f.Name), Is.EqualTo(new[]
            {
                "/Audiolibros/Brandon Sanderson/El imperio final/CD1/01.mp3",
                "/Audiolibros/Brandon Sanderson/El imperio final/CD1/02.mp3",
                "/Audiolibros/Brandon Sanderson/El imperio final/CD2/01.mp3"
            }));
        }

        [Test]
        public void Files_in_the_root_are_books_and_their_parts_join()
        {
            var groups = AudiobookGrouper.Group(new GeneralConfig(), 1, new[]
            {
                File("Dune - Parte 1.mp3", "/Audiobooks/"),
                File("Dune - Parte 2.mp3", "/Audiobooks/"),
                File("Fundación.mp3", "/Audiobooks/")
            });
            Assert.That(groups.Select(g => g.Files.Count).OrderBy(c => c), Is.EqualTo(new[] { 1, 2 }));
            Assert.That(groups.All(g => g.Context == null), Is.True);
        }

        [Test]
        public void Music_is_not_an_audiobook_but_m4b_files_are_anywhere()
        {
            var groups = AudiobookGrouper.Group(new GeneralConfig(), 1, new[]
            {
                File("Canción.mp3", "/Música/Disco/"),
                File("Libro suelto.m4b", "/Varios/"),
                File("Otro.m4b", "/Varios/")
            });
            Assert.That(groups.Select(g => g.Name).OrderBy(n => n), Is.EqualTo(new[] { "Libro suelto.m4b", "Otro.m4b" }));
        }

        [Test]
        public void Folder_rules_decide()
        {
            var config = new GeneralConfig
            {
                LibraryFolderRules = new List<LibraryFolderRule>
                {
                    new() { ChannelId = 1, Path = "/Lecturas/", Kind = LibraryRuleKind.Audiobook },
                    new() { ChannelId = 1, Path = "/Audiolibros/Muestras/", Kind = LibraryRuleKind.Ignore }
                }
            };
            var groups = AudiobookGrouper.Group(config, 1, new[]
            {
                File("01.mp3", "/Lecturas/Rayuela/"),
                File("muestra.mp3", "/Audiolibros/Muestras/"),
                File("muestra.m4b", "/Audiolibros/Muestras/")
            });
            Assert.That(groups.Select(g => g.Name), Is.EqualTo(new[] { "Rayuela" }));
        }
    }

    /// <summary>Picking the right book among the provider results.</summary>
    public class AudiobookMatcherTest
    {
        private static BookCandidate Book(string title, params string[] authors) => new() { Provider = "p", ProviderId = title, Title = title, Authors = authors.ToList() };

        [Test]
        public void The_title_and_author_that_agree_win()
        {
            var parsed = AudiobookNames.Parse("Brandon Sanderson - El imperio final");
            var best = AudiobookMatcher.Best(parsed, new[]
            {
                Book("El imperio final", "Otro Autor"),
                Book("El imperio final (Nacidos de la bruma 1)", "Brandon Sanderson"),
                Book("El héroe de las eras", "Brandon Sanderson")
            });
            Assert.That(best!.Candidate.Authors, Is.EqualTo(new[] { "Brandon Sanderson" }));
            Assert.That(best.Status, Is.EqualTo(LibraryFileStatus.Matched));
        }

        [Test]
        public void Title_then_author_also_works()
        {
            var parsed = AudiobookNames.Parse("Dune - Frank Herbert");
            var score = AudiobookMatcher.Score(parsed, Book("Dune", "Frank Herbert"));
            Assert.That(score, Is.GreaterThanOrEqualTo(LibraryMatcher.MatchedThreshold));
        }

        [Test]
        public void A_different_book_is_not_matched()
        {
            var parsed = AudiobookNames.Parse("Ken Follett - Los pilares de la Tierra");
            var best = AudiobookMatcher.Best(parsed, new[] { Book("Un mundo sin fin", "Ken Follett") });
            Assert.That(best!.Status, Is.EqualTo(LibraryFileStatus.Unmatched));
        }

        [Test]
        public void Other_providers_only_fill_the_gaps()
        {
            var book = new Audiobook { ParsedTitle = "Dune" };
            AudiobookMatcher.Clear(book);
            AudiobookMatcher.Apply(book, new BookCandidate { Provider = "itunes", ProviderId = "1", Title = "Dune", Authors = new() { "Frank Herbert" }, CoverUrl = "https://a/c.jpg" }, true);
            AudiobookMatcher.Apply(book, new BookCandidate { Provider = "audible", ProviderId = "B0", Asin = "B0", Title = "Dune (edición)", Narrators = new() { "Narrador" }, CoverUrl = "https://b/c.jpg" }, false);
            Assert.That((book.Title, book.CoverUrl, book.Narrators.Single(), book.Asin), Is.EqualTo(("Dune", "https://a/c.jpg", "Narrador", "B0")));
        }
    }

    /// <summary>Chapters and durations read from the files themselves.</summary>
    public class ChapterReaderTest
    {
        private static byte[] U32(long v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
        private static byte[] U16(int v) => new[] { (byte)(v >> 8), (byte)v };
        private static byte[] U64(long v) => U32(v >> 32).Concat(U32(v & 0xFFFFFFFF)).ToArray();
        private static byte[] Box(string type, params byte[][] body)
        {
            var content = body.SelectMany(b => b).ToArray();
            return U32(8 + content.Length).Concat(Encoding.ASCII.GetBytes(type)).Concat(content).ToArray();
        }
        private static byte[] Mvhd(long timescale, long duration) => Box("mvhd", new byte[4], U32(0), U32(0), U32(timescale), U32(duration), new byte[80]);

        [Test]
        public async Task Nero_chapters_of_an_m4b()
        {
            var chpl = Box("chpl", new byte[] { 1, 0, 0, 0 }, new byte[4], new byte[] { 2 },
                U64(0), new[] { (byte)5 }, Encoding.UTF8.GetBytes("Uno 1"),
                U64(600_000_000), new[] { (byte)3 }, Encoding.UTF8.GetBytes("Dos"));
            var file = Box("ftyp", Encoding.ASCII.GetBytes("M4B "), new byte[4])
                .Concat(Box("moov", Mvhd(1000, 120_000), Box("udta", chpl))).ToArray();

            var found = await ChapterReader.ReadAsync(RangeReader.FromBytes(file), ".m4b", CancellationToken.None);
            Assert.That(found!.DurationMs, Is.EqualTo(120_000));
            Assert.That(found.Chapters.Select(c => (c.Title, c.StartMs, c.EndMs)), Is.EqualTo(new[] { ("Uno 1", 0L, 60_000L), ("Dos", 60_000L, 120_000L) }));
        }

        [Test]
        public async Task QuickTime_chapter_track_with_moov_at_the_end()
        {
            var ftyp = Box("ftyp", Encoding.ASCII.GetBytes("M4A "), new byte[4]);
            var samples = new[] { "Prólogo", "Capítulo uno" }.Select(t => U16(Encoding.UTF8.GetByteCount(t)).Concat(Encoding.UTF8.GetBytes(t)).ToArray()).ToArray();
            var mdat = Box("mdat", samples);
            long firstSample = ftyp.Length + 8;
            var textTrak = Box("trak",
                Box("tkhd", new byte[4], U32(0), U32(0), U32(2), new byte[68]),
                Box("mdia",
                    Box("mdhd", new byte[4], U32(0), U32(0), U32(1000), U32(90_000), new byte[4]),
                    Box("minf", Box("stbl",
                        Box("stts", new byte[4], U32(2), U32(1), U32(30_000), U32(1), U32(60_000)),
                        Box("stsz", new byte[4], U32(0), U32(2), U32(samples[0].Length), U32(samples[1].Length)),
                        Box("stsc", new byte[4], U32(1), U32(1), U32(2), U32(1)),
                        Box("stco", new byte[4], U32(1), U32(firstSample))))));
            var audioTrak = Box("trak", Box("tkhd", new byte[4], U32(0), U32(0), U32(1), new byte[68]), Box("tref", Box("chap", U32(2))));
            var file = ftyp.Concat(mdat).Concat(Box("moov", Mvhd(1000, 90_000), audioTrak, textTrak)).ToArray();

            var found = await ChapterReader.ReadAsync(RangeReader.FromBytes(file), ".m4a", CancellationToken.None);
            Assert.That(found!.Chapters.Select(c => (c.Title, c.StartMs, c.EndMs)), Is.EqualTo(new[] { ("Prólogo", 0L, 30_000L), ("Capítulo uno", 30_000L, 90_000L) }));
        }

        [Test]
        public async Task Id3_chapters_of_an_mp3()
        {
            static byte[] Frame(string id, byte[] body) => Encoding.ASCII.GetBytes(id).Concat(U32(body.Length)).Concat(new byte[2]).Concat(body).ToArray();
            static byte[] Chap(string id, long start, long end, string title) => Frame("CHAP",
                Encoding.ASCII.GetBytes(id + "\0").Concat(U32(start)).Concat(U32(end)).Concat(U32(0xFFFFFFFF)).Concat(U32(0xFFFFFFFF))
                    .Concat(Frame("TIT2", new byte[] { 3 }.Concat(Encoding.UTF8.GetBytes(title)).ToArray())).ToArray());
            var frames = Chap("c1", 5_000, 9_000, "Segundo").Concat(Chap("c0", 0, 5_000, "Primero")).ToArray();
            var size = frames.Length;
            var header = new byte[] { (byte)'I', (byte)'D', (byte)'3', 3, 0, 0, (byte)((size >> 21) & 0x7F), (byte)((size >> 14) & 0x7F), (byte)((size >> 7) & 0x7F), (byte)(size & 0x7F) };
            var file = header.Concat(frames).Concat(new byte[1000]).ToArray();

            var found = await ChapterReader.ReadAsync(RangeReader.FromBytes(file), ".mp3", CancellationToken.None);
            Assert.That(found!.Chapters.Select(c => (c.Title, c.StartMs)), Is.EqualTo(new[] { ("Primero", 0L), ("Segundo", 5_000L) }));
        }

        [Test]
        public async Task Reading_stops_at_its_budget()
        {
            var calls = 0;
            var reader = new RangeReader(100L * RangeReader.BlockSize, (o, c, _) => { calls++; return Task.FromResult(new byte[c]); }) { Budget = 3 };
            Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                for (long i = 0; i < 10; i++) await reader.ReadAsync(i * RangeReader.BlockSize, 4, CancellationToken.None);
            });
            Assert.That(calls, Is.EqualTo(3));
            await Task.CompletedTask;
        }
    }

    /// <summary>In-memory audiobook storage.</summary>
    public class FakeAudiobookDb : IAudiobookDbService
    {
        public ConcurrentDictionary<string, Audiobook> Books { get; } = new();
        public ConcurrentDictionary<string, AudiobookProgress> Progress { get; } = new();
        public AudiobookScanState? State;

        public Task EnsureIndexes() => Task.CompletedTask;
        public Task<Audiobook?> GetBook(string id) => Task.FromResult(Books.GetValueOrDefault(id));
        public Task<List<Audiobook>> GetBooks(IEnumerable<string> ids) => Task.FromResult(ids.Select(i => Books.GetValueOrDefault(i)).Where(b => b != null).ToList()!);
        public Task<List<Audiobook>> GetAllBooks() => Task.FromResult(Books.Values.ToList());
        public Task<List<Audiobook>> GetBooksByChannel(long channelId) => Task.FromResult(Books.Values.Where(b => b.ChannelId == channelId).ToList());
        public Task UpsertBook(Audiobook book) { Books[book.Id] = book; return Task.CompletedTask; }
        public Task DeleteBooks(IEnumerable<string> ids) { foreach (var i in ids) Books.TryRemove(i, out _); return Task.CompletedTask; }
        public Task<List<long>> GetBookChannelIds() => Task.FromResult(Books.Values.Select(b => b.ChannelId).Distinct().ToList());
        public Task<AudiobookProgress?> GetProgress(string bookId) => Task.FromResult(Progress.GetValueOrDefault(bookId));
        public Task<List<AudiobookProgress>> GetAllProgress() => Task.FromResult(Progress.Values.ToList());
        public Task UpsertProgress(AudiobookProgress progress) { Progress[progress.Id] = progress; return Task.CompletedTask; }
        public Task DeleteProgress(string bookId) { Progress.TryRemove(bookId, out _); return Task.CompletedTask; }
        public Task<AudiobookScanState?> GetScanState() => Task.FromResult(State);
        public Task SaveScanState(AudiobookScanState state) { State = state.Clone(); return Task.CompletedTask; }
    }

    public class FakeBookProvider : IBookProvider
    {
        public List<BookCandidate> Catalogue { get; } = new();
        public int Searches;
        public string Id => "fake";
        public ProviderDescriptor Descriptor { get; } = new() { Id = "fake", Name = "Fake" };

        public Task<IReadOnlyList<BookCandidate>> SearchAsync(string title, string? author, CancellationToken ct)
        {
            Interlocked.Increment(ref Searches);
            var q = MediaNameParser.NormalizeForMatch(title);
            return Task.FromResult<IReadOnlyList<BookCandidate>>(Catalogue.Where(c => MediaNameParser.NormalizeForMatch(c.Title).Contains(q) || q.Contains(MediaNameParser.NormalizeForMatch(c.Title))).ToList());
        }

        public Task<BookCandidate?> GetAsync(string providerId, CancellationToken ct) => Task.FromResult(Catalogue.FirstOrDefault(c => c.ProviderId == providerId));
    }

    public class FakeBookSource : IBookProviderSource
    {
        public List<IBookProvider> Providers { get; } = new();
        public IReadOnlyList<IBookProvider> GetEnabled() => Providers;
        public IBookProvider? Get(string id) => Providers.FirstOrDefault(p => p.Id == id);
    }

    /// <summary>Telegram without a session: the scan cannot read the files.</summary>
    public class OfflineTelegram : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method!.Name switch
        {
            nameof(ITelegramService.checkUserLogin) => false,
            _ => throw new NotSupportedException(method.Name)
        };
    }

    /// <summary>The whole scan, the catalogue and the progress, over in-memory storage.</summary>
    public class AudiobookScanTest
    {
        private GeneralConfig _previous = null!;
        private FakeLibraryDb _lib = null!;
        private FakeAudiobookDb _db = null!;
        private FakeBookProvider _provider = null!;
        private AudiobookScanService _scan = null!;
        private AudiobookService _service = null!;

        [SetUp]
        public void SetUp()
        {
            _previous = GeneralConfigStatic.config;
            GeneralConfigStatic.config = new GeneralConfig { AudiobooksEnabled = true };
            _lib = new FakeLibraryDb();
            _db = new FakeAudiobookDb();
            _provider = new FakeBookProvider();
            _provider.Catalogue.Add(new BookCandidate { Provider = "fake", ProviderId = "b1", Title = "El imperio final", Authors = new() { "Brandon Sanderson" }, Narrators = new() { "Alguien" }, CoverUrl = "https://is1-ssl.mzstatic.com/c.jpg" });
            _provider.Catalogue.Add(new BookCandidate { Provider = "fake", ProviderId = "b2", Title = "Dune", Authors = new() { "Frank Herbert" } });
            var source = new FakeBookSource();
            source.Providers.Add(_provider);
            var telegram = DispatchProxy.Create<ITelegramService, OfflineTelegram>();
            _scan = new AudiobookScanService(_lib, _db, source, new AudnexusClient(new HttpClient(), NullLogger<AudnexusClient>.Instance), telegram, NullLogger<AudiobookScanService>.Instance);
            _service = new AudiobookService(_db, source, _scan);

            _lib.AddChannelFile("100", "01 - Prólogo.mp3", "/Audiolibros/Brandon Sanderson/El imperio final/");
            _lib.AddChannelFile("100", "02 - Capítulo uno.mp3", "/Audiolibros/Brandon Sanderson/El imperio final/");
            _lib.AddChannelFile("100", "Frank Herbert - Dune.m4b", "/Varios/");
            _lib.AddChannelFile("100", "Canción.mp3", "/Música/");
        }

        [TearDown]
        public void TearDown() => GeneralConfigStatic.config = _previous;

        private async Task ScanAsync(bool force = false)
        {
            var state = new AudiobookScanState { Running = true, Force = force };
            await _scan.ScanAsync(state, new List<string> { "100" }, CancellationToken.None);
        }

        [Test]
        public async Task The_books_of_a_channel_that_left_the_library_go_with_their_progress()
        {
            var gone = new Audiobook { ChannelId = 200, GroupKey = "200:/Libro/", Title = "De un canal borrado" };
            _db.Books[gone.Id] = gone;
            _db.Progress[gone.Id] = new AudiobookProgress { Id = gone.Id };

            await _scan.ScanAsync(new AudiobookScanState { Running = true }, new List<string> { "100" }, CancellationToken.None, forgetOthers: true);

            Assert.Multiple(() =>
            {
                Assert.That(_db.Books.ContainsKey(gone.Id), Is.False);
                Assert.That(_db.Progress.ContainsKey(gone.Id), Is.False);
                Assert.That(_db.Books.Values.All(b => b.ChannelId == 100), Is.True);
                Assert.That(_db.Books, Is.Not.Empty, "the books of the scanned channel stay");
            });
        }

        [Test]
        public async Task Forgetting_a_channel_removes_only_its_books()
        {
            await ScanAsync();
            var before = _db.Books.Count;
            Assert.That(await _scan.ForgetChannelAsync(200), Is.EqualTo(0));
            Assert.That(await _scan.ForgetChannelAsync(100), Is.EqualTo(before));
            Assert.That(_db.Books, Is.Empty);
        }

        [Test]
        public async Task Books_are_found_and_identified()
        {
            await ScanAsync();
            var books = _db.Books.Values.OrderBy(b => b.Title).ToList();
            Assert.That(books.Select(b => (b.Title, b.Status)), Is.EqualTo(new[] { ("Dune", "matched"), ("El imperio final", "matched") }));
            var empire = books[1];
            Assert.That(empire.Narrators, Is.EqualTo(new[] { "Alguien" }));
            Assert.That(empire.Chapters.Select(c => c.Title), Is.EqualTo(new[] { "Prólogo", "Capítulo uno" }));
            Assert.That(empire.ChapterSource, Is.EqualTo(ChapterSource.Files));
            Assert.That(empire.DetailsRead, Is.False, "without a Telegram session the details are read on a later scan");
            Assert.That(_db.State!.BooksFound, Is.EqualTo(2));
        }

        [Test]
        public async Task A_second_scan_leaves_identified_books_alone_and_removes_gone_ones()
        {
            await ScanAsync();
            var searches = _provider.Searches;
            _lib.Channels["100"].RemoveAll(d => d.Name.EndsWith(".m4b"));
            await ScanAsync();
            Assert.That(_provider.Searches, Is.EqualTo(searches));
            Assert.That(_db.Books.Values.Select(b => b.Title), Is.EqualTo(new[] { "El imperio final" }));
        }

        [Test]
        public async Task A_book_identified_by_hand_stays()
        {
            await ScanAsync();
            var dune = _db.Books.Values.Single(b => b.Title == "Dune");
            await _service.IdentifyAsync(dune.Id, "fake", "b1", CancellationToken.None);
            await ScanAsync(force: true);
            Assert.That(_db.Books[dune.Id].Title, Is.EqualTo("El imperio final"));
            Assert.That(_db.Books[dune.Id].MatchSource, Is.EqualTo(LibraryMatchSource.Manual));
        }

        [Test]
        public async Task Progress_is_on_the_book_timeline_and_finishes_near_the_end()
        {
            await ScanAsync();
            var book = _db.Books.Values.First();
            book.DurationMs = 3_600_000;
            await _db.UpsertBook(book);

            var p = await _service.SetProgressAsync(book.Id, new AudiobookProgressRequest { PositionMs = 1_800_000, Speed = 1.5 });
            Assert.That((p!.Progress, p.Finished, p.Speed), Is.EqualTo((0.5, false, 1.5)));
            p = await _service.SetProgressAsync(book.Id, new AudiobookProgressRequest { PositionMs = 3_590_000 });
            Assert.That(p!.Finished, Is.True);

            var continuing = await _service.ContinueAsync(10, false, "http://x");
            Assert.That(continuing, Is.Empty, "a finished book is not being listened to");
        }

        [Test]
        public async Task Bookmarks_are_kept_in_order()
        {
            await ScanAsync();
            var book = _db.Books.Values.First();
            await _service.AddBookmarkAsync(book.Id, new AudiobookBookmarkRequest { PositionMs = 50_000, Note = "  frase  " });
            var second = await _service.AddBookmarkAsync(book.Id, new AudiobookBookmarkRequest { PositionMs = 10_000 });
            var detail = await _service.GetAsync(book.Id, "http://x");
            Assert.That(detail!.Bookmarks.Select(b => (b.PositionMs, b.Note)), Is.EqualTo(new[] { (10_000L, (string?)null), (50_000L, "frase") }));
            Assert.That(await _service.DeleteBookmarkAsync(book.Id, second!.Id), Is.True);
        }

        [Test]
        public async Task The_detail_has_track_urls_and_the_cover_through_the_server()
        {
            await ScanAsync();
            var book = _db.Books.Values.Single(b => b.Title == "El imperio final");
            var detail = await _service.GetAsync(book.Id, "http://srv");
            Assert.That(detail!.Tracks.Select(t => t.Index), Is.EqualTo(new[] { 0, 1 }));
            Assert.That(detail.Tracks[0].PlaybackUrl, Does.StartWith("http://srv/api/v1/channels/100/files/"));
            Assert.That(detail.CoverUrl, Does.StartWith("http://srv/api/v1/library/images/"));
        }

        [Test]
        public async Task Authors_and_series_lists()
        {
            await ScanAsync();
            var authors = await _service.AuthorsAsync(false, "http://x");
            Assert.That(authors.Select(a => (a.Name, a.Count)), Is.EqualTo(new[] { ("Brandon Sanderson", 1), ("Frank Herbert", 1) }));
        }
    }

    /// <summary>Chapters on the book timeline.</summary>
    public class AudiobookChaptersTest
    {
        [Test]
        public void Embedded_chapters_of_several_files_follow_each_other()
        {
            var book = new Audiobook
            {
                Tracks = new()
                {
                    new AudiobookTrack { FileId = "a", FileName = "Parte 1.m4b", DurationMs = 100 },
                    new AudiobookTrack { FileId = "b", FileName = "Parte 2.m4b", DurationMs = 50 }
                }
            };
            var chapters = AudiobookScanService.Combine(book, new Dictionary<string, List<AudiobookChapter>>
            {
                ["a"] = new() { new() { Title = "Uno", StartMs = 0, EndMs = 60 }, new() { Title = "Dos", StartMs = 60, EndMs = 100 } }
            });
            Assert.That(chapters.Select(c => (c.Title, c.StartMs, c.EndMs)), Is.EqualTo(new[] { ("Uno", 0L, 60L), ("Dos", 60L, 100L), ("Parte 2", 100L, 150L) }));
        }
    }
}
