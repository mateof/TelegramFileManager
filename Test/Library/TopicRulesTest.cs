using TelegramDownloader.Models;
using TelegramDownloader.Services.Audiobooks;
using TelegramDownloader.Services.Library;

namespace Test.Library
{
    /// <summary>Rules of the library for a topic of a group with topics.</summary>
    public class TopicRulesTest
    {
        private static GeneralConfig Config(params LibraryFolderRule[] rules) => new GeneralConfig { LibraryFolderRules = rules.ToList() };

        [Test]
        public void TheRuleOfTheTopicDecidesItsFiles()
        {
            var series = new LibraryFolderRule { ChannelId = 5, Path = "/", TopicId = 7, Kind = LibraryRuleKind.Series };
            var movies = new LibraryFolderRule { ChannelId = 5, Path = "/", TopicId = 9, Kind = LibraryRuleKind.Movie };
            var root = new LibraryFolderRule { ChannelId = 5, Path = "/", Kind = LibraryRuleKind.Ignore };
            var config = Config(series, movies, root);
            Assert.Multiple(() =>
            {
                Assert.That(LibraryFolderRules.ResolveRule(config, 5, "/", 7), Is.SameAs(series));
                Assert.That(LibraryFolderRules.ResolveRule(config, 5, "/Extras/", 9), Is.SameAs(movies), "whatever the folder");
                Assert.That(LibraryFolderRules.ResolveRule(config, 5, "/", 1), Is.SameAs(root), "a topic without a rule: the folder rules");
                Assert.That(LibraryFolderRules.ResolveRule(config, 5, "/", null), Is.SameAs(root), "a file whose topic is unknown");
                Assert.That(LibraryFolderRules.ResolveRule(config, 6, "/", 7), Is.Null, "another group");
                Assert.That(LibraryFolderRules.ResolveRule(Config(series), 5, "/", null), Is.Null, "a topic rule never decides by folder");
            });
        }

        [Test]
        public void ATopicRuleIsReplacedApartFromTheFolderRules()
        {
            var folder = new LibraryFolderRule { ChannelId = 5, Path = "/", Kind = LibraryRuleKind.Movie };
            var topic = new LibraryFolderRule { ChannelId = 5, Path = "/", TopicId = 7, Kind = LibraryRuleKind.Series };
            var rules = new List<LibraryFolderRule> { folder, topic };

            Assert.That(LibraryFolderRules.Find(rules, 5, "/"), Is.SameAs(folder));
            Assert.That(LibraryFolderRules.Find(rules, 5, "/", 7), Is.SameAs(topic));

            var audiobooks = new LibraryFolderRule { ChannelId = 5, Path = "/", TopicId = 7, Kind = LibraryRuleKind.Audiobook };
            var updated = LibraryFolderRules.With(rules, 5, "/", audiobooks, 7);
            Assert.That(updated, Is.EquivalentTo(new[] { folder, audiobooks }), "the folder rule of the root stays");
            Assert.That(LibraryFolderRules.With(rules, 5, "/", null), Is.EquivalentTo(new[] { topic }));
        }

        private static BsonFileManagerModel File(string name, int? topic) => new BsonFileManagerModel
        {
            Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(),
            Name = name,
            IsFile = true,
            Type = Path.GetExtension(name),
            FilterPath = "/",
            Size = 100,
            MessageId = 1,
            TopicId = topic
        };

        [Test]
        public void ATopicOfAudiobooksMakesBooksOfItsFiles()
        {
            var config = Config(new LibraryFolderRule { ChannelId = 5, Path = "/", TopicId = 3, Kind = LibraryRuleKind.Audiobook });
            var groups = AudiobookGrouper.Group(config, 5, new[]
            {
                File("Dune - Parte 1.mp3", 3),
                File("Dune - Parte 2.mp3", 3),
                File("Fundación.mp3", 3),
                File("Canción.mp3", 1)
            });
            Assert.That(groups.Select(g => g.Files.Count).OrderBy(n => n), Is.EqualTo(new[] { 1, 2 }), "the parts of a book join; the song of another topic is no book");
        }
    }
}
