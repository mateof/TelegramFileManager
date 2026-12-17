using Microsoft.Extensions.Logging.Abstractions;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Library;
using TelegramDownloader.Services.Library;

namespace Test.Library
{
    /// <summary>Documentaries: movies and series with their own section of the catalogue.</summary>
    public class DocumentariesTest
    {
        private GeneralConfig _previous = null!;

        [SetUp]
        public void SetUp() => _previous = GeneralConfigStatic.config;

        [TearDown]
        public void TearDown() => GeneralConfigStatic.config = _previous;

        [TestCase("Documental", true)]
        [TestCase("Documentary", true)]
        [TestCase("Documentaire", true)]
        [TestCase("Dokumentarfilm", true)]
        [TestCase("Documentário", true)]
        [TestCase("Документальный", true)]
        [TestCase("Drama", false)]
        [TestCase("", false)]
        public void The_genre_says_whether_it_is_a_documentary(string genre, bool documentary) =>
            Assert.That(LibraryGenres.IsDocumentary(genre), Is.EqualTo(documentary));

        [Test]
        public void Documentaries_have_their_own_section()
        {
            var movie = new LibraryItem { Kind = LibraryKind.Movie, Genres = new() { "Drama" } };
            var docMovie = new LibraryItem { Kind = LibraryKind.Movie, Genres = new() { "Documental" } };
            var docSeries = new LibraryItem { Kind = LibraryKind.Series, DocumentaryByRule = true };
            var series = new LibraryItem { Kind = LibraryKind.Series };
            var all = new[] { movie, docMovie, docSeries, series };

            Assert.Multiple(() =>
            {
                Assert.That(all.Where(i => LibraryKind.InSection(i, LibraryKind.Movie)), Is.EqualTo(new[] { movie }));
                Assert.That(all.Where(i => LibraryKind.InSection(i, LibraryKind.Series)), Is.EqualTo(new[] { series }));
                Assert.That(all.Where(i => LibraryKind.InSection(i, LibraryKind.Documentary)), Is.EqualTo(new[] { docMovie, docSeries }));
                Assert.That(all.Where(i => LibraryKind.InSection(i, null)), Is.EqualTo(all));
                Assert.That(LibraryKind.IsSection("documentary") && !LibraryKind.IsValid("documentary"), Is.True, "a section, never the kind of an item");
            });
        }

        [Test]
        public void A_folder_named_documentaries_or_its_rule_says_so()
        {
            Assert.Multiple(() =>
            {
                Assert.That(LibraryFolderRules.HintFromPath("/Documentales/Cosmos/"), Is.EqualTo(LibraryRuleKind.Documentary));
                Assert.That(LibraryFolderRules.HintFromPath("/Series/Documentaries/"), Is.EqualTo(LibraryRuleKind.Documentary), "the deepest folder wins");
                Assert.That(LibraryRuleKind.IsValid(LibraryRuleKind.Documentary), Is.True);
                Assert.That(LibraryRuleKind.IsNotVideoLibrary(LibraryRuleKind.Documentary), Is.False, "its files are identified");
            });
        }

        [Test]
        public async Task The_scan_marks_the_titles_of_a_documentary_topic_or_folder()
        {
            GeneralConfigStatic.config = new GeneralConfig
            {
                LibraryEnabled = true,
                LibraryFolderRules = new() { new LibraryFolderRule { ChannelId = 5, Path = "/", TopicId = 4, Kind = LibraryRuleKind.Documentary } }
            };
            var db = new FakeLibraryDb();
            var scan = new LibraryScanService(db, new FakeProviderSource(), NullLogger<LibraryScanService>.Instance);
            LibraryItem Add(long channel, string folder, int? topic)
            {
                var item = new LibraryItem { Title = folder };
                db.Items[item.Id] = item;
                var file = new LibraryFile { ChannelId = channel, FileId = MongoDB.Bson.ObjectId.GenerateNewId().ToString(), FolderPath = folder, TopicId = topic, ItemId = item.Id, Status = LibraryFileStatus.Matched };
                db.Files[file.Key] = file;
                return item;
            }
            var ofTopic = Add(5, "/", 4);
            var otherTopic = Add(5, "/", 2);
            var ofFolder = Add(6, "/Documentales/", null);

            await scan.RecountAsync(new[] { ofTopic.Id, otherTopic.Id, ofFolder.Id });

            Assert.Multiple(() =>
            {
                Assert.That(db.Items[ofTopic.Id].IsDocumentary, Is.True);
                Assert.That(db.Items[otherTopic.Id].IsDocumentary, Is.False);
                Assert.That(db.Items[ofFolder.Id].IsDocumentary, Is.True);
            });
        }
    }
}
