using System.Buffers.Binary;
using System.Text;
using TelegramDownloader.Models.Audiobooks;

namespace TelegramDownloader.Services.Audiobooks
{
    /// <summary>
    /// Random access to a remote file by aligned blocks (Telegram serves 512 KB
    /// pieces), keeping the last ones read, so a parser can jump around without
    /// downloading the whole file.
    /// </summary>
    public sealed class RangeReader
    {
        public const int BlockSize = 512 * 1024;
        private const int MaxBlocks = 12;

        private readonly Func<long, int, CancellationToken, Task<byte[]>> _fetch;
        private readonly LinkedList<(long Index, byte[] Data)> _blocks = new();

        /// <param name="fetch">Reads up to <c>count</c> bytes at an offset aligned to <see cref="BlockSize"/>.</param>
        public RangeReader(long length, Func<long, int, CancellationToken, Task<byte[]>> fetch)
        {
            Length = length;
            _fetch = fetch;
        }

        public long Length { get; }
        /// <summary>Blocks fetched so far: what the parse cost.</summary>
        public int BlocksFetched { get; private set; }
        /// <summary>The most blocks a parse may fetch before giving up.</summary>
        public int Budget { get; set; } = 120;

        public static RangeReader FromBytes(byte[] data) =>
            new(data.LongLength, (offset, count, _) => Task.FromResult(data.Skip((int)offset).Take(count).ToArray()));

        public async Task<byte[]> ReadAsync(long offset, int count, CancellationToken ct)
        {
            if (offset < 0 || offset >= Length || count <= 0) return Array.Empty<byte>();
            count = (int)Math.Min(count, Length - offset);
            var result = new byte[count];
            var done = 0;
            while (done < count)
            {
                var position = offset + done;
                var index = position / BlockSize;
                var block = await BlockAsync(index, ct);
                var inBlock = (int)(position - index * BlockSize);
                if (inBlock >= block.Length) break;
                var n = Math.Min(count - done, block.Length - inBlock);
                Buffer.BlockCopy(block, inBlock, result, done, n);
                done += n;
            }
            return done == count ? result : result[..done];
        }

        private async Task<byte[]> BlockAsync(long index, CancellationToken ct)
        {
            for (var node = _blocks.First; node != null; node = node.Next)
            {
                if (node.Value.Index != index) continue;
                _blocks.Remove(node);
                _blocks.AddFirst(node);
                return node.Value.Data;
            }
            if (BlocksFetched >= Budget) throw new InvalidOperationException("The file needs too many reads to find its chapters");
            BlocksFetched++;
            var data = await _fetch(index * BlockSize, BlockSize, ct);
            _blocks.AddFirst((index, data));
            if (_blocks.Count > MaxBlocks) _blocks.RemoveLast();
            return data;
        }
    }

    /// <summary>What a file says about itself: its duration and its chapters.</summary>
    public sealed record FileChapters(long DurationMs, List<AudiobookChapter> Chapters);

    /// <summary>
    /// Reads the chapters stored in audio files: MP4/M4B (Nero <c>chpl</c> and
    /// QuickTime chapter tracks) and MP3 (ID3v2 <c>CHAP</c> frames), plus their
    /// duration (MP4 <c>mvhd</c>; MP3 from the Xing header or the bitrate).
    /// </summary>
    public static class ChapterReader
    {
        public static bool CanRead(string? extension) =>
            (extension ?? string.Empty).TrimStart('.').ToLowerInvariant() is "m4b" or "m4a" or "mp4" or "aac" or "mp3";

        public static async Task<FileChapters?> ReadAsync(RangeReader file, string extension, CancellationToken ct)
        {
            var ext = extension.TrimStart('.').ToLowerInvariant();
            if (ext == "mp3") return await ReadMp3Async(file, ct);
            var head = await file.ReadAsync(0, 12, ct);
            if (head.Length >= 8 && Encoding.ASCII.GetString(head, 4, 4) is "ftyp" or "moov" or "mdat" or "free" or "wide")
                return await ReadMp4Async(file, ct);
            if (head.Length >= 3 && head[0] == 'I' && head[1] == 'D' && head[2] == '3')
                return await ReadMp3Async(file, ct);
            return null;
        }

        #region MP4

        private sealed record Box(string Type, long Start, long Size, int Header)
        {
            public long Body => Start + Header;
            public long End => Start + Size;
        }

        private static async Task<List<Box>> ChildrenAsync(RangeReader file, long start, long end, CancellationToken ct)
        {
            var result = new List<Box>();
            var position = start;
            while (position + 8 <= end)
            {
                var h = await file.ReadAsync(position, 16, ct);
                if (h.Length < 8) break;
                long size = BinaryPrimitives.ReadUInt32BigEndian(h);
                var type = Encoding.ASCII.GetString(h, 4, 4);
                var header = 8;
                if (size == 1 && h.Length >= 16)
                {
                    size = (long)BinaryPrimitives.ReadUInt64BigEndian(h.AsSpan(8));
                    header = 16;
                }
                else if (size == 0)
                {
                    size = end - position;
                }
                if (size < header) break;
                result.Add(new Box(type, position, size, header));
                position += size;
            }
            return result;
        }

        private static async Task<Box?> ChildAsync(RangeReader file, Box parent, string type, CancellationToken ct, int skip = 0) =>
            (await ChildrenAsync(file, parent.Body + skip, parent.End, ct)).FirstOrDefault(b => b.Type == type);

        private static async Task<FileChapters?> ReadMp4Async(RangeReader file, CancellationToken ct)
        {
            var top = await ChildrenAsync(file, 0, file.Length, ct);
            var moov = top.FirstOrDefault(b => b.Type == "moov");
            if (moov == null) return null;
            var children = await ChildrenAsync(file, moov.Body, moov.End, ct);

            long durationMs = 0;
            if (children.FirstOrDefault(b => b.Type == "mvhd") is { } mvhd)
            {
                var data = await file.ReadAsync(mvhd.Body, 32, ct);
                if (data.Length >= 20)
                {
                    long timescale, duration;
                    if (data[0] == 1 && data.Length >= 32)
                    {
                        timescale = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(20));
                        duration = (long)BinaryPrimitives.ReadUInt64BigEndian(data.AsSpan(24));
                    }
                    else
                    {
                        timescale = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(12));
                        duration = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(16));
                    }
                    if (timescale > 0) durationMs = duration * 1000 / timescale;
                }
            }

            var chapters = new List<AudiobookChapter>();
            // Nero chapters (moov/udta/chpl): everything in one small box
            if (children.FirstOrDefault(b => b.Type == "udta") is { } udta && await ChildAsync(file, udta, "chpl", ct) is { } chpl && chpl.Size < 1_000_000)
                chapters = ParseChpl(await file.ReadAsync(chpl.Body, (int)(chpl.Size - chpl.Header), ct));

            // QuickTime chapters: a text track the audio track points to with tref/chap
            if (chapters.Count == 0)
                chapters = await ReadChapterTrackAsync(file, children.Where(b => b.Type == "trak").ToList(), ct);

            Close(chapters, durationMs);
            return new FileChapters(durationMs, chapters);
        }

        public static List<AudiobookChapter> ParseChpl(byte[] body)
        {
            var result = new List<AudiobookChapter>();
            if (body.Length < 5) return result;
            var version = body[0];
            var p = 4;
            if (version == 1) p += 4;
            if (p >= body.Length) return result;
            int count = body[p++];
            for (int i = 0; i < count && p + 9 <= body.Length; i++)
            {
                var start = (long)BinaryPrimitives.ReadUInt64BigEndian(body.AsSpan(p));
                p += 8;
                int len = body[p++];
                if (p + len > body.Length) break;
                var title = Encoding.UTF8.GetString(body, p, len).Trim('\0', ' ');
                p += len;
                result.Add(new AudiobookChapter { Title = title, StartMs = start / 10_000 });
            }
            return result;
        }

        private static async Task<List<AudiobookChapter>> ReadChapterTrackAsync(RangeReader file, List<Box> traks, CancellationToken ct)
        {
            var chapterIds = new HashSet<uint>();
            var byId = new Dictionary<uint, Box>();
            foreach (var trak in traks)
            {
                var kids = await ChildrenAsync(file, trak.Body, trak.End, ct);
                if (kids.FirstOrDefault(b => b.Type == "tkhd") is { } tkhd)
                {
                    var h = await file.ReadAsync(tkhd.Body, 24, ct);
                    if (h.Length >= 24)
                        byId[BinaryPrimitives.ReadUInt32BigEndian(h.AsSpan(h[0] == 1 ? 20 : 12))] = trak;
                }
                if (kids.FirstOrDefault(b => b.Type == "tref") is { } tref && await ChildAsync(file, tref, "chap", ct) is { } chap)
                {
                    var ids = await file.ReadAsync(chap.Body, (int)Math.Min(256, chap.Size - chap.Header), ct);
                    for (int i = 0; i + 4 <= ids.Length; i += 4)
                        chapterIds.Add(BinaryPrimitives.ReadUInt32BigEndian(ids.AsSpan(i)));
                }
            }
            foreach (var id in chapterIds)
            {
                if (!byId.TryGetValue(id, out var trak)) continue;
                var chapters = await ReadTextTrackAsync(file, trak, ct);
                if (chapters.Count > 0) return chapters;
            }
            return new List<AudiobookChapter>();
        }

        private static async Task<List<AudiobookChapter>> ReadTextTrackAsync(RangeReader file, Box trak, CancellationToken ct)
        {
            var result = new List<AudiobookChapter>();
            var mdia = await ChildAsync(file, trak, "mdia", ct);
            if (mdia == null) return result;
            var mdiaKids = await ChildrenAsync(file, mdia.Body, mdia.End, ct);
            long timescale = 1000;
            if (mdiaKids.FirstOrDefault(b => b.Type == "mdhd") is { } mdhd)
            {
                var h = await file.ReadAsync(mdhd.Body, 24, ct);
                if (h.Length >= 24) timescale = BinaryPrimitives.ReadUInt32BigEndian(h.AsSpan(h[0] == 1 ? 20 : 12));
                if (timescale <= 0) timescale = 1000;
            }
            var minf = mdiaKids.FirstOrDefault(b => b.Type == "minf");
            if (minf == null) return result;
            var stbl = await ChildAsync(file, minf, "stbl", ct);
            if (stbl == null) return result;
            var tables = await ChildrenAsync(file, stbl.Body, stbl.End, ct);
            async Task<byte[]?> Table(string type)
            {
                var box = tables.FirstOrDefault(b => b.Type == type);
                // A chapter track is small; a big table means this is not one
                if (box == null || box.Size > 4_000_000) return null;
                return await file.ReadAsync(box.Body, (int)(box.Size - box.Header), ct);
            }

            var stts = await Table("stts");
            var stsz = await Table("stsz");
            var stsc = await Table("stsc");
            var stco = await Table("stco");
            var co64 = stco == null ? await Table("co64") : null;
            if (stts == null || stsz == null || stsc == null || (stco == null && co64 == null)) return result;

            // Sample times
            var starts = new List<long>();
            long t = 0;
            var entries = BinaryPrimitives.ReadUInt32BigEndian(stts.AsSpan(4));
            for (int i = 0; i < entries && 8 + i * 8 + 8 <= stts.Length; i++)
            {
                var count = BinaryPrimitives.ReadUInt32BigEndian(stts.AsSpan(8 + i * 8));
                var delta = BinaryPrimitives.ReadUInt32BigEndian(stts.AsSpan(12 + i * 8));
                for (uint k = 0; k < count && starts.Count < 2000; k++)
                {
                    starts.Add(t * 1000 / timescale);
                    t += delta;
                }
            }
            var samples = starts.Count;
            if (samples == 0) return result;

            // Sample sizes
            var uniform = BinaryPrimitives.ReadUInt32BigEndian(stsz.AsSpan(4));
            var sizes = new long[samples];
            for (int i = 0; i < samples; i++)
                sizes[i] = uniform != 0 ? uniform : 12 + i * 4 + 4 <= stsz.Length ? BinaryPrimitives.ReadUInt32BigEndian(stsz.AsSpan(12 + i * 4)) : 0;

            // Chunk offsets and samples per chunk → offset of every sample
            var chunkOffsets = new List<long>();
            if (stco != null)
                for (int i = 0; 8 + i * 4 + 4 <= stco.Length && i < BinaryPrimitives.ReadUInt32BigEndian(stco.AsSpan(4)); i++)
                    chunkOffsets.Add(BinaryPrimitives.ReadUInt32BigEndian(stco.AsSpan(8 + i * 4)));
            else
                for (int i = 0; 8 + i * 8 + 8 <= co64!.Length && i < BinaryPrimitives.ReadUInt32BigEndian(co64.AsSpan(4)); i++)
                    chunkOffsets.Add((long)BinaryPrimitives.ReadUInt64BigEndian(co64.AsSpan(8 + i * 8)));
            var runs = new List<(int FirstChunk, int PerChunk)>();
            var stscEntries = BinaryPrimitives.ReadUInt32BigEndian(stsc.AsSpan(4));
            for (int i = 0; i < stscEntries && 8 + i * 12 + 12 <= stsc.Length; i++)
                runs.Add(((int)BinaryPrimitives.ReadUInt32BigEndian(stsc.AsSpan(8 + i * 12)), (int)BinaryPrimitives.ReadUInt32BigEndian(stsc.AsSpan(12 + i * 12))));

            var offsets = new long[samples];
            int sample = 0;
            for (int chunk = 0; chunk < chunkOffsets.Count && sample < samples; chunk++)
            {
                var perChunk = runs.LastOrDefault(r => r.FirstChunk <= chunk + 1).PerChunk;
                if (perChunk <= 0) perChunk = 1;
                var offset = chunkOffsets[chunk];
                for (int k = 0; k < perChunk && sample < samples; k++)
                {
                    offsets[sample] = offset;
                    offset += sizes[sample];
                    sample++;
                }
            }

            for (int i = 0; i < samples; i++)
            {
                string title = $"Capítulo {i + 1}";
                if (sizes[i] >= 2 && sizes[i] < 4096)
                {
                    var data = await file.ReadAsync(offsets[i], (int)sizes[i], ct);
                    if (data.Length >= 2)
                    {
                        int len = BinaryPrimitives.ReadUInt16BigEndian(data);
                        if (len > 0 && 2 + len <= data.Length)
                            title = DecodeText(data.AsSpan(2, len)) is { Length: > 0 } s ? s : title;
                    }
                }
                result.Add(new AudiobookChapter { Title = title, StartMs = starts[i] });
            }
            return result;
        }

        private static string DecodeText(ReadOnlySpan<byte> text)
        {
            if (text.Length >= 2 && text[0] == 0xFE && text[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(text[2..]).Trim('\0', ' ');
            if (text.Length >= 2 && text[0] == 0xFF && text[1] == 0xFE) return Encoding.Unicode.GetString(text[2..]).Trim('\0', ' ');
            return Encoding.UTF8.GetString(text).Trim('\0', ' ');
        }

        #endregion

        #region MP3

        private static async Task<FileChapters?> ReadMp3Async(RangeReader file, CancellationToken ct)
        {
            var header = await file.ReadAsync(0, 10, ct);
            var chapters = new List<AudiobookChapter>();
            long audioStart = 0;
            if (header.Length == 10 && header[0] == 'I' && header[1] == 'D' && header[2] == '3')
            {
                var version = header[3];
                var tagSize = Syncsafe(header.AsSpan(6));
                audioStart = 10 + tagSize + ((header[5] & 0x10) != 0 ? 10 : 0);
                if (tagSize > 0 && tagSize < 64 * 1024 * 1024)
                {
                    var tag = await file.ReadAsync(10, (int)tagSize, ct);
                    chapters = ParseId3Chapters(tag, version);
                }
            }
            var durationMs = await Mp3DurationAsync(file, audioStart, ct);
            Close(chapters, durationMs);
            return new FileChapters(durationMs, chapters);
        }

        private static long Syncsafe(ReadOnlySpan<byte> b) => (b[0] & 0x7F) << 21 | (b[1] & 0x7F) << 14 | (b[2] & 0x7F) << 7 | (b[3] & 0x7F);

        public static List<AudiobookChapter> ParseId3Chapters(byte[] tag, byte version)
        {
            var result = new List<AudiobookChapter>();
            if (version < 3) return result;
            var p = 0;
            while (p + 10 <= tag.Length)
            {
                var id = Encoding.ASCII.GetString(tag, p, 4);
                if (id[0] == '\0') break;
                long size = version >= 4 ? Syncsafe(tag.AsSpan(p + 4)) : BinaryPrimitives.ReadUInt32BigEndian(tag.AsSpan(p + 4));
                if (size <= 0 || p + 10 + size > tag.Length) break;
                if (id == "CHAP")
                    if (ParseChap(tag.AsSpan(p + 10, (int)size), version) is { } chapter) result.Add(chapter);
                p += 10 + (int)size;
            }
            return result.OrderBy(c => c.StartMs).ToList();
        }

        private static AudiobookChapter? ParseChap(ReadOnlySpan<byte> frame, byte version)
        {
            var end = frame.IndexOf((byte)0);
            if (end < 0 || end + 17 > frame.Length) return null;
            var p = end + 1;
            var start = BinaryPrimitives.ReadUInt32BigEndian(frame[p..]);
            var stop = BinaryPrimitives.ReadUInt32BigEndian(frame[(p + 4)..]);
            p += 16;
            string? title = null;
            while (p + 10 <= frame.Length)
            {
                var id = Encoding.ASCII.GetString(frame.Slice(p, 4));
                long size = version >= 4 ? Syncsafe(frame[(p + 4)..]) : BinaryPrimitives.ReadUInt32BigEndian(frame[(p + 4)..]);
                if (size <= 0 || p + 10 + size > frame.Length) break;
                if (id == "TIT2") title = DecodeId3Text(frame.Slice(p + 10, (int)size));
                p += 10 + (int)size;
            }
            return new AudiobookChapter { Title = title ?? string.Empty, StartMs = start, EndMs = stop == uint.MaxValue ? 0 : stop };
        }

        private static string DecodeId3Text(ReadOnlySpan<byte> data)
        {
            if (data.Length < 2) return string.Empty;
            var body = data[1..];
            var s = data[0] switch
            {
                1 => body.Length >= 2 && body[0] == 0xFE ? Encoding.BigEndianUnicode.GetString(body[2..]) : Encoding.Unicode.GetString(body.Length >= 2 && body[0] == 0xFF ? body[2..] : body),
                2 => Encoding.BigEndianUnicode.GetString(body),
                3 => Encoding.UTF8.GetString(body),
                _ => Encoding.Latin1.GetString(body)
            };
            return s.Trim('\0', ' ');
        }

        private static readonly int[] Mpeg1L3 = { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 };
        private static readonly int[] Mpeg2L3 = { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160 };
        private static readonly int[][] Rates = { new[] { 11025, 12000, 8000 }, new[] { 0, 0, 0 }, new[] { 22050, 24000, 16000 }, new[] { 44100, 48000, 32000 } };

        /// <summary>From the Xing/VBRI frame count when there is one, else from the first frame bitrate.</summary>
        private static async Task<long> Mp3DurationAsync(RangeReader file, long audioStart, CancellationToken ct)
        {
            var data = await file.ReadAsync(audioStart, 8192, ct);
            for (int i = 0; i + 4 <= data.Length; i++)
            {
                if (data[i] != 0xFF || (data[i + 1] & 0xE0) != 0xE0) continue;
                var versionBits = (data[i + 1] >> 3) & 3;
                var layer = (data[i + 1] >> 1) & 3;
                var bitrateIndex = data[i + 2] >> 4;
                var rateIndex = (data[i + 2] >> 2) & 3;
                if (versionBits == 1 || layer != 1 || bitrateIndex is 0 or 15 || rateIndex == 3) continue;
                var sampleRate = Rates[versionBits][rateIndex];
                var mpeg1 = versionBits == 3;
                var bitrate = (mpeg1 ? Mpeg1L3 : Mpeg2L3)[bitrateIndex] * 1000;
                var mono = (data[i + 3] >> 6) == 3;
                var samplesPerFrame = mpeg1 ? 1152 : 576;
                var sideInfo = mpeg1 ? (mono ? 17 : 32) : (mono ? 9 : 17);
                var xing = i + 4 + sideInfo;
                if (xing + 12 <= data.Length)
                {
                    var tag = Encoding.ASCII.GetString(data, xing, 4);
                    if ((tag == "Xing" || tag == "Info") && (data[xing + 7] & 1) != 0)
                    {
                        var frames = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(xing + 8));
                        return frames * (long)samplesPerFrame * 1000 / sampleRate;
                    }
                }
                if (i + 36 + 18 <= data.Length && Encoding.ASCII.GetString(data, i + 36, 4) == "VBRI")
                {
                    var frames = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(i + 36 + 14));
                    return frames * (long)samplesPerFrame * 1000 / sampleRate;
                }
                var audioBytes = file.Length - audioStart - i;
                return bitrate > 0 ? audioBytes * 8 * 1000 / bitrate : 0;
            }
            return 0;
        }

        #endregion

        /// <summary>Sorted, without empty titles, each one ending where the next starts.</summary>
        public static void Close(List<AudiobookChapter> chapters, long durationMs)
        {
            chapters.Sort((a, b) => a.StartMs.CompareTo(b.StartMs));
            for (int i = 0; i < chapters.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(chapters[i].Title)) chapters[i].Title = $"Capítulo {i + 1}";
                var next = i + 1 < chapters.Count ? chapters[i + 1].StartMs : durationMs;
                if (next > chapters[i].StartMs) chapters[i].EndMs = next;
                else if (chapters[i].EndMs < chapters[i].StartMs) chapters[i].EndMs = chapters[i].StartMs;
            }
        }
    }
}
