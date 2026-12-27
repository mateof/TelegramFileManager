using TelegramDownloader.Models;
using TelegramDownloader.Services.Api;

namespace Test
{
    public class TopicFilesTest
    {
        private static BsonFileManagerModel File(string name, int? topic) => new() { Name = name, IsFile = true, TopicId = topic };
        private static BsonFileManagerModel Folder(string path) => new() { Name = path[(path.LastIndexOf('/') + 1)..], IsFile = false, FilePath = path };

        [Test]
        public void KeepsTheFilesOfTheTopic()
        {
            var entries = new List<BsonFileManagerModel> { File("a", 7), File("b", 9), File("uploaded by the app", null) };
            Assert.That(ChannelFolderResolver.OnlyTopic(entries, 7, new[] { "/" }).Select(e => e.Name), Is.EqualTo(new[] { "a" }));
        }

        [Test]
        public void KeepsTheFoldersThatHoldTheTopicAtAnyDepth()
        {
            var entries = new List<BsonFileManagerModel> { Folder("/Music"), Folder("/Music/Rock"), Folder("/Music/Rock/Live"), Folder("/Music/Rocks"), Folder("/Mus"), Folder("/Films") };
            var kept = ChannelFolderResolver.OnlyTopic(entries, 7, new[] { "/Music/Rock/" }).Select(e => e.FilePath);
            Assert.That(kept, Is.EqualTo(new[] { "/Music", "/Music/Rock" }));
        }

        [Test]
        public void ATopicWithoutFilesShowsNothing()
        {
            var entries = new List<BsonFileManagerModel> { Folder("/Music"), File("a", 9) };
            Assert.That(ChannelFolderResolver.OnlyTopic(entries, 7, Array.Empty<string>()), Is.Empty);
        }
    }
}
