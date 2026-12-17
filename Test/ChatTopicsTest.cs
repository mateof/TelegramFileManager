using TelegramDownloader.Models;
using TelegramDownloader.Models.Api;
using TelegramDownloader.Services;
using TelegramDownloader.Services.Library;
using TL;

namespace Test
{
    public class ChatTopicsTest
    {
        [Test]
        public void TopicDtoTakesTheColourOfItsIcon()
        {
            var date = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
            var dto = ApiChatTopicDto.From(new ChatTopic(7, "Películas", 0xFF93B2, date, Pinned: true, Closed: false, Hidden: false));
            Assert.Multiple(() =>
            {
                Assert.That(dto.Id, Is.EqualTo(7));
                Assert.That(dto.Title, Is.EqualTo("Películas"));
                Assert.That(dto.Color, Is.EqualTo("#ff93b2"));
                Assert.That(dto.IsPinned, Is.True);
                Assert.That(dto.LastMessageDate, Is.EqualTo(date));
            });
            Assert.That(ApiChatTopicDto.From(new ChatTopic(1, "General", 0, date, false, false, false)).Color, Is.EqualTo("#6fb9f0"), "no colour: the default one");
        }

        [Test]
        public void OnlyASupergroupWithTopicsIsAForum()
        {
            var forum = new Channel { id = 1, title = "Familia", flags = Channel.Flags.megagroup | Channel.Flags.forum };
            var group = new Channel { id = 2, title = "Grupo", flags = Channel.Flags.megagroup };
            var channel = new Channel { id = 3, title = "Canal", flags = Channel.Flags.broadcast };
            Assert.Multiple(() =>
            {
                Assert.That(ApiChannelDto.FromChatViewBase(new ChatViewBase { chat = forum }).IsForum, Is.True);
                Assert.That(ApiChannelDto.FromChatViewBase(new ChatViewBase { chat = group }).IsForum, Is.False);
                Assert.That(ApiChannelDto.FromChatViewBase(new ChatViewBase { chat = channel }).IsForum, Is.False);
                Assert.That(ApiChannelDto.IsForumChat(new Chat { id = 4, title = "Básico" }), Is.False);
                Assert.That(TelegramDownloader.Models.Mobile.ChannelDto.FromChatViewBase(new ChatViewBase { chat = forum }).IsForum, Is.True, "the mobile list too");
                Assert.That(TelegramDownloader.Models.Mobile.ChannelDto.FromChatViewBase(new ChatViewBase { chat = group }).IsForum, Is.False);
            });
        }

        [Test]
        public void AMessageBelongsToItsTopicOrToGeneral()
        {
            var inTopic = new Message { id = 50, reply_to = new MessageReplyHeader { flags = MessageReplyHeader.Flags.forum_topic | MessageReplyHeader.Flags.has_reply_to_msg_id, reply_to_msg_id = 7 } };
            var replyInTopic = new Message
            {
                id = 51,
                reply_to = new MessageReplyHeader { flags = MessageReplyHeader.Flags.forum_topic | MessageReplyHeader.Flags.has_reply_to_msg_id | MessageReplyHeader.Flags.has_reply_to_top_id, reply_to_msg_id = 50, reply_to_top_id = 7 }
            };
            var replyInGeneral = new Message { id = 52, reply_to = new MessageReplyHeader { flags = MessageReplyHeader.Flags.has_reply_to_msg_id, reply_to_msg_id = 40 } };
            var plain = new Message { id = 53 };
            Assert.Multiple(() =>
            {
                Assert.That(ChannelRefreshPlanner.TopicOf(inTopic, forum: true), Is.EqualTo(7));
                Assert.That(ChannelRefreshPlanner.TopicOf(replyInTopic, forum: true), Is.EqualTo(7), "a reply inside a topic");
                Assert.That(ChannelRefreshPlanner.TopicOf(replyInGeneral, forum: true), Is.EqualTo(1), "a reply in General");
                Assert.That(ChannelRefreshPlanner.TopicOf(plain, forum: true), Is.EqualTo(1));
                Assert.That(ChannelRefreshPlanner.TopicOf(inTopic, forum: false), Is.Null, "not a group with topics");
            });
        }

        [Test]
        public void TheIndexEntryKeepsTheTopic()
        {
            var entry = ChannelRefreshPlanner.ToRootFileEntry(new TelegramChatDocuments { id = 9, name = "a.mkv", extension = ".mkv", topicId = 7 }, "root");
            Assert.That(entry.TopicId, Is.EqualTo(7));
        }

        [Test]
        public void TheLibraryScansOnlyTheChosenTopics()
        {
            var config = new GeneralConfig { LibraryChannelTopics = { new LibraryChannelTopics { ChannelId = 5, Topics = { 7, 9 } } } };
            Assert.Multiple(() =>
            {
                Assert.That(LibraryScanService.IsTopicSelected(config, 5, 7), Is.True);
                Assert.That(LibraryScanService.IsTopicSelected(config, 5, 1), Is.False, "General was not chosen");
                Assert.That(LibraryScanService.IsTopicSelected(config, 5, null), Is.True, "topic unknown yet: kept");
                Assert.That(LibraryScanService.IsTopicSelected(config, 6, 1), Is.True, "a group without a choice: all of it");
                Assert.That(LibraryScanService.IsTopicSelected(new GeneralConfig(), 5, 1), Is.True);
            });
        }
    }
}
