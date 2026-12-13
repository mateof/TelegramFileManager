using System.Runtime.CompilerServices;
using TelegramDownloader.Services.Playback;

namespace Test
{
    /// <summary>The memory buffer of a playback: ahead of the reader, bounded, freed as it plays.</summary>
    public class PlaybackBufferTest
    {
        private const int KB = 1024;
        private const int MB = 1024 * 1024;

        /// <summary>A file whose byte at global offset o is (byte)(o % 251), served in 512 KB chunks.</summary>
        private sealed class FakeSource : IPlaybackSource
        {
            private readonly long[] _sizes;
            public long FurthestServed;
            public int Starts;
            public Exception? FailAt;
            public long FailOffset = long.MaxValue;

            public FakeSource(params long[] sizes) => _sizes = sizes;

            public long Length => _sizes.Sum();
            public int PartCount => _sizes.Length;
            public long PartSize(int part) => _sizes[part];

            public async IAsyncEnumerable<byte[]> ReadPart(int part, long offset, [EnumeratorCancellation] CancellationToken ct)
            {
                Assert.That(offset % PlaybackBuffer.Alignment, Is.Zero, "Telegram needs aligned offsets");
                Interlocked.Increment(ref Starts);
                long partStart = _sizes.Take(part).Sum();
                for (long local = offset; local < _sizes[part]; local += PlaybackBuffer.Alignment)
                {
                    ct.ThrowIfCancellationRequested();
                    await Task.Yield();
                    long global = partStart + local;
                    if (global >= FailOffset && FailAt != null)
                        throw FailAt;
                    var chunk = new byte[(int)Math.Min(PlaybackBuffer.Alignment, _sizes[part] - local)];
                    for (int i = 0; i < chunk.Length; i++)
                        chunk[i] = (byte)((global + i) % 251);
                    FurthestServed = Math.Max(FurthestServed, global + chunk.Length);
                    yield return chunk;
                }
            }
        }

        private static PlaybackMemoryBudget Budget(long capBytes = 1024L * MB) => new(() => capBytes);

        private static async Task<byte[]> ReadAll(PlaybackBuffer buffer, long from, long count)
        {
            var result = new byte[count];
            int generation = buffer.BeginRead(from);
            long done = 0;
            while (done < count)
            {
                int n = await buffer.ReadAsync(from + done, result.AsMemory((int)done, (int)Math.Min(64 * KB, count - done)), generation, CancellationToken.None);
                if (n == 0) break;
                done += n;
            }
            Assert.That(done, Is.EqualTo(count));
            return result;
        }

        private static void AssertContent(byte[] data, long from)
        {
            for (int i = 0; i < data.Length; i++)
                if (data[i] != (byte)((from + i) % 251))
                    Assert.Fail($"Wrong byte at {from + i}");
        }

        private static async Task Eventually(Func<bool> condition)
        {
            for (int i = 0; i < 200 && !condition(); i++)
                await Task.Delay(10);
        }

        [Test]
        public async Task ReadsTheFileInOrder()
        {
            var source = new FakeSource(5L * MB + 123);
            using var buffer = new PlaybackBuffer(source, Budget(), () => 64L * MB);
            var data = await ReadAll(buffer, 0, source.Length);
            AssertContent(data, 0);
        }

        [Test]
        public async Task DownloadsOnlyTheWantedAmountAheadAndFreesWhatWasRead()
        {
            var source = new FakeSource(100L * MB);
            using var buffer = new PlaybackBuffer(source, Budget(), () => 8L * MB);
            AssertContent(await ReadAll(buffer, 0, 1 * MB), 0);
            await Eventually(() => buffer.Ahead >= 8L * MB);
            await Task.Delay(100);
            Assert.That(source.FurthestServed, Is.LessThanOrEqualTo(1L * MB + 8L * MB + 512 * KB), "it stops once it has what it wants ahead");

            AssertContent(await ReadAll(buffer, 1 * MB, 30L * MB), 1 * MB);
            Assert.That(buffer.Held, Is.LessThanOrEqualTo(8L * MB + PlaybackBuffer.KeepBehind + 2 * 512 * KB), "what was read is freed");
        }

        [Test]
        public async Task OnceFullItWaitsForTheRefillLevelAndDownloadsABlock()
        {
            var source = new FakeSource(100L * MB);
            using var buffer = new PlaybackBuffer(source, Budget(), () => 8L * MB, () => 0.5);
            AssertContent(await ReadAll(buffer, 0, 1 * MB), 0);
            await Eventually(() => buffer.Ahead >= 8L * MB);
            long full = buffer.BufferedEnd;

            // 5 MB left ahead, more than half: nothing more is downloaded
            AssertContent(await ReadAll(buffer, 1 * MB, 3 * MB), 1 * MB);
            await Task.Delay(100);
            Assert.That(buffer.BufferedEnd, Is.EqualTo(full), "no top-up while more than half is left");

            // 3 MB left: it downloads until it has the whole target again
            AssertContent(await ReadAll(buffer, 4 * MB, 2 * MB), 4 * MB);
            await Eventually(() => buffer.Ahead >= 8L * MB);
            Assert.That(buffer.BufferedEnd, Is.GreaterThanOrEqualTo(6L * MB + 8L * MB));
        }

        [Test]
        public async Task ASeekStartsAgainAndTheOlderReaderStops()
        {
            var source = new FakeSource(100L * MB);
            using var buffer = new PlaybackBuffer(source, Budget(), () => 8L * MB);
            int first = buffer.BeginRead(0);
            var scratch = new byte[64 * KB];
            Assert.That(await buffer.ReadAsync(0, scratch, first, CancellationToken.None), Is.GreaterThan(0));

            // The player seeks far ahead with a new request
            AssertContent(await ReadAll(buffer, 70L * MB + 1000, 2 * MB), 70L * MB + 1000);
            Assert.That(source.Starts, Is.EqualTo(2));
            Assert.That(await buffer.ReadAsync(64 * KB, scratch, first, CancellationToken.None), Is.Zero, "the replaced request gets nothing more");
        }

        [Test]
        public async Task ASmallJumpAheadWaitsInsteadOfStartingAgain()
        {
            var source = new FakeSource(50L * MB);
            using var buffer = new PlaybackBuffer(source, Budget(), () => 16L * MB);
            await ReadAll(buffer, 0, 512 * KB);
            AssertContent(await ReadAll(buffer, 3L * MB, MB), 3L * MB);
            Assert.That(source.Starts, Is.EqualTo(1));
        }

        [Test]
        public async Task ReadsAcrossTheParts()
        {
            // Parts not aligned to 512 KB, like the pieces of a split file
            var source = new FakeSource(3L * MB + 777, 2L * MB + 5);
            using var buffer = new PlaybackBuffer(source, Budget(), () => 64L * MB);
            AssertContent(await ReadAll(buffer, 0, source.Length), 0);
            // and a seek into the second part
            AssertContent(await ReadAll(buffer, 3L * MB + 900, MB), 3L * MB + 900);
        }

        [Test]
        public async Task ADownloadErrorReachesTheReader()
        {
            var source = new FakeSource(20L * MB) { FailAt = new InvalidOperationException("boom"), FailOffset = 2L * MB };
            using var buffer = new PlaybackBuffer(source, Budget(), () => 64L * MB);
            int generation = buffer.BeginRead(0);
            var scratch = new byte[MB];
            long position = 0;
            Assert.ThrowsAsync<IOException>(async () =>
            {
                while (true)
                {
                    int n = await buffer.ReadAsync(position, scratch, generation, CancellationToken.None);
                    if (n == 0) break;
                    position += n;
                }
            });
            Assert.That(position, Is.EqualTo(2L * MB));
        }

        [Test]
        public void BuffersShareTheMemoryCap()
        {
            var budget = Budget(100L * MB);
            using var a = new PlaybackBuffer(new FakeSource(MB), budget, () => 0);
            Assert.That(budget.TargetFor(80L * MB), Is.EqualTo(80L * MB));
            using var b = new PlaybackBuffer(new FakeSource(MB), budget, () => 0);
            Assert.That(budget.TargetFor(80L * MB), Is.EqualTo(50L * MB), "two buffers: half of the cap each");
            Assert.That(budget.TargetFor(1), Is.EqualTo(PlaybackMemoryBudget.MinAhead));
        }

        [Test]
        public async Task DisposingFreesTheMemory()
        {
            var budget = Budget();
            var buffer = new PlaybackBuffer(new FakeSource(20L * MB), budget, () => 8L * MB);
            await ReadAll(buffer, 0, MB);
            await Eventually(() => buffer.Ahead >= 4L * MB);
            Assert.That(budget.Held, Is.GreaterThan(0));
            buffer.Dispose();
            Assert.That(budget.Held, Is.Zero);
            Assert.That(budget.Buffers, Is.Zero);
        }

        [Test]
        public void TheModeFallsBackToTheOlderSwitch()
        {
            var config = new TelegramDownloader.Models.GeneralConfig { PlaybackDiskCache = false };
            Assert.That(PlaybackModes.Effective(config), Is.EqualTo(PlaybackModes.Direct));
            config.PlaybackDiskCache = true;
            Assert.That(PlaybackModes.Effective(config), Is.EqualTo(PlaybackModes.Disk));
            config.PlaybackMode = PlaybackModes.Buffer;
            Assert.That(PlaybackModes.Effective(config), Is.EqualTo(PlaybackModes.Buffer));
        }

        [Test]
        public void AudioPlaysLikeTheVideoUnlessItHasItsOwnMode()
        {
            var config = new TelegramDownloader.Models.GeneralConfig { PlaybackMode = PlaybackModes.Buffer };
            Assert.That(PlaybackModes.ForAudio(config), Is.EqualTo(PlaybackModes.Buffer));
            config.AudioPlaybackMode = PlaybackModes.Disk;
            Assert.That(PlaybackModes.ForAudio(config), Is.EqualTo(PlaybackModes.Disk));
            Assert.That(PlaybackModes.For(config, isAudio: false), Is.EqualTo(PlaybackModes.Buffer));
            config.AudioPlaybackMode = "same";
            Assert.That(PlaybackModes.ForAudio(config), Is.EqualTo(PlaybackModes.Buffer));
        }

        [Test]
        public void LiveTranscodeReadsAndWritesPipes()
        {
            var mp3 = TelegramDownloader.Services.Audio.AudioTranscodeOptions.LiveArguments("mp3", 192);
            Assert.That(mp3, Does.Contain("-i pipe:0").And.Contain("-f mp3 pipe:1").And.Contain("-b:a 192k"));
            var aac = TelegramDownloader.Services.Audio.AudioTranscodeOptions.LiveArguments("aac", 128);
            Assert.That(aac, Does.Contain("-f adts pipe:1"), "an MP4 container needs a seekable output");
            Assert.That(TelegramDownloader.Services.Audio.AudioTranscodeOptions.LiveMimeTypeFor("aac"), Is.EqualTo("audio/aac"));
        }

        [Test]
        public void AudioBrowsersCannotPlayGetsALiveTranscodedPlaybackUrl()
        {
            var wma = new TelegramDownloader.Models.Api.ApiFileDto { Id = "f1", Name = "song.wma", IsFile = true, Category = "Audio" };
            TelegramDownloader.Services.Api.MediaUrlBuilder.Apply(wma, "http://h", "123");
            Assert.That(wma.PlaybackUrl, Is.EqualTo("http://h/api/v1/channels/123/files/f1/transcoded?format=mp3&bitrate=192&live=true"));

            var mp3 = new TelegramDownloader.Models.Api.ApiFileDto { Id = "f2", Name = "song.mp3", IsFile = true, Category = "Audio" };
            TelegramDownloader.Services.Api.MediaUrlBuilder.Apply(mp3, "http://h", "123");
            Assert.That(mp3.PlaybackUrl, Is.EqualTo(mp3.ContentUrl));
        }

        [Test]
        public void ThePlayerAndADownloadOfTheSamePageGetTheirOwnBuffers()
        {
            static Microsoft.AspNetCore.Http.HttpContext Request(string dest)
            {
                var http = new Microsoft.AspNetCore.Http.DefaultHttpContext();
                http.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("192.168.1.20");
                http.Request.Headers.UserAgent = "Mozilla/5.0 (Linux; Android 14)";
                http.Request.Headers["Sec-Fetch-Dest"] = dest;
                return http;
            }
            string player = PlaybackResponder.ViewerKey(Request("audio"), "123", "45");
            Assert.That(PlaybackResponder.ViewerKey(Request("audio"), "123", "45"), Is.EqualTo(player), "the requests of one player share it");
            Assert.That(PlaybackResponder.ViewerKey(Request("empty"), "123", "45"), Is.Not.EqualTo(player), "a fetch() download of the same file does not cut the player");
        }
    }
}
