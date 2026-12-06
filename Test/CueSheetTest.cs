using System.Text;
using TelegramDownloader.Controllers.Api.V1;
using TelegramDownloader.Models.Api;
using TelegramDownloader.Services.Audio;

namespace Test
{
    /// <summary>
    /// Cue sheets split an album ripped to one file into tracks: the parser
    /// reads them as EAC and foobar2000 write them, and finds the audio file
    /// each FILE line means among the files next to the sheet.
    /// </summary>
    public class CueSheetTest
    {
        private const string Album = """
            REM GENRE Rock
            REM DATE 1994
            PERFORMER "The Band"
            TITLE "Live Album"
            FILE "The Band - Live Album.wav" WAVE
              TRACK 01 AUDIO
                TITLE "Intro"
                INDEX 01 00:00:00
              TRACK 02 AUDIO
                TITLE "Second Song"
                PERFORMER "The Band feat. Guest"
                INDEX 00 03:10:00
                INDEX 01 03:12:37
              TRACK 03 AUDIO
                TITLE "Closer"
                INDEX 01 07:45:74
            """;

        private static bool IsAudio(string name) => AudioDetailsController.IsAudio(name);

        [Test]
        public void ReadsTheAlbumTitle() =>
            Assert.That(CueSheet.Parse(Album).Title, Is.EqualTo("Live Album"));

        [Test]
        public void ReadsTheAlbumPerformer() =>
            Assert.That(CueSheet.Parse(Album).Performer, Is.EqualTo("The Band"));

        [Test]
        public void ReadsTheDateAndGenreRemarks()
        {
            var sheet = CueSheet.Parse(Album);
            Assert.That((sheet.Date, sheet.Genre), Is.EqualTo(("1994", "Rock")));
        }

        [Test]
        public void ReadsEveryAudioTrackInOrder() =>
            Assert.That(CueSheet.Parse(Album).Tracks.Select(t => t.Title), Is.EqualTo(new[] { "Intro", "Second Song", "Closer" }));

        [Test]
        public void TrackStartsAtIndexOneNotAtThePregap() =>
            Assert.That(CueSheet.Parse(Album).Tracks[1].Start, Is.EqualTo(192.493).Within(0.001));

        [Test]
        public void FramesAreSeventyFifthsOfASecond() =>
            Assert.That(CueSheet.ParseTime("07:45:74"), Is.EqualTo(465 + 74 / 75.0).Within(0.001));

        [Test]
        public void TrackWithoutIndexOneStartsAtIndexZero()
        {
            var sheet = CueSheet.Parse("FILE \"a.flac\" WAVE\nTRACK 01 AUDIO\nINDEX 00 00:02:00\n");
            Assert.That(sheet.Tracks[0].Start, Is.EqualTo(2));
        }

        [Test]
        public void TrackPerformerOverridesTheAlbumOne() =>
            Assert.That(CueSheet.Parse(Album).Tracks[1].Performer, Is.EqualTo("The Band feat. Guest"));

        [Test]
        public void TrackWithoutPerformerTakesTheAlbumOne() =>
            Assert.That(CueSheet.Parse(Album).Tracks[0].Performer, Is.EqualTo("The Band"));

        [Test]
        public void TrackEndsWhereTheNextOneStarts()
        {
            var sheet = CueSheet.Parse(Album);
            Assert.That(sheet.EndOf(sheet.Tracks[0]), Is.EqualTo(sheet.Tracks[1].Start));
        }

        [Test]
        public void LastTrackPlaysToTheEndOfTheFile()
        {
            var sheet = CueSheet.Parse(Album);
            Assert.That(sheet.EndOf(sheet.Tracks[2]), Is.Null);
        }

        [Test]
        public void LastTrackOfAFileEndsWithItsFileWhenTheSheetHasSeveral()
        {
            var sheet = CueSheet.Parse("FILE \"cd1.flac\" WAVE\nTRACK 01 AUDIO\nINDEX 01 00:00:00\nTRACK 02 AUDIO\nINDEX 01 03:00:00\n" +
                                       "FILE \"cd2.flac\" WAVE\nTRACK 03 AUDIO\nINDEX 01 00:00:00\n");
            Assert.That(sheet.EndOf(sheet.Tracks[1]), Is.Null);
        }

        [Test]
        public void SkipsDataTracks()
        {
            var sheet = CueSheet.Parse("FILE \"a.bin\" BINARY\nTRACK 01 MODE1/2352\nINDEX 01 00:00:00\nFILE \"a.flac\" WAVE\nTRACK 02 AUDIO\nINDEX 01 00:00:00\n");
            Assert.That(sheet.Tracks.Select(t => t.Number), Is.EqualTo(new[] { 2 }));
        }

        [Test]
        public void ReadsBareValuesWithoutQuotes() =>
            Assert.That(CueSheet.Parse("TITLE Album\nFILE album.flac WAVE\nTRACK 01 AUDIO\nINDEX 01 00:00:00\n").Files, Is.EqualTo(new[] { "album.flac" }));

        [Test]
        public void HandlesWindowsLineEndings() =>
            Assert.That(CueSheet.Parse(Album.Replace("\n", "\r\n")).Tracks, Has.Count.EqualTo(3));

        [Test]
        public void DecodesUtf8()
        {
            var bytes = Encoding.UTF8.GetBytes("TITLE \"Canción\"\n");
            Assert.That(CueSheet.Parse(bytes).Title, Is.EqualTo("Canción"));
        }

        [Test]
        public void DecodesUtf8WithBom()
        {
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("TITLE \"Canción\"\n")).ToArray();
            Assert.That(CueSheet.Parse(bytes).Title, Is.EqualTo("Canción"));
        }

        [Test]
        public void FallsBackToWindows1252()
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var bytes = Encoding.GetEncoding(1252).GetBytes("TITLE \"Canción\"\n");
            Assert.That(CueSheet.Parse(bytes).Title, Is.EqualTo("Canción"));
        }

        [Test]
        public void MatchesTheFileByExactNameIgnoringCase()
        {
            var sheet = CueSheet.Parse("FILE \"Album.FLAC\" WAVE\nTRACK 01 AUDIO\nINDEX 01 00:00:00\n");
            var found = sheet.MatchFiles("x.cue", new[] { "album.flac", "other.flac" }, IsAudio);
            Assert.That(found["Album.FLAC"], Is.EqualTo("album.flac"));
        }

        [Test]
        public void MatchesAConvertedFileWithAnotherExtension()
        {
            var sheet = CueSheet.Parse(Album);
            var found = sheet.MatchFiles("x.cue", new[] { "The Band - Live Album.flac", "cover.jpg" }, IsAudio);
            Assert.That(found["The Band - Live Album.wav"], Is.EqualTo("The Band - Live Album.flac"));
        }

        [Test]
        public void MatchesTheAudioFileNamedLikeTheSheet()
        {
            var sheet = CueSheet.Parse("FILE \"CDImage.wav\" WAVE\nTRACK 01 AUDIO\nINDEX 01 00:00:00\n");
            var found = sheet.MatchFiles("Album.cue", new[] { "Album.flac", "Bonus.flac" }, IsAudio);
            Assert.That(found["CDImage.wav"], Is.EqualTo("Album.flac"));
        }

        [Test]
        public void MatchesTheOnlyAudioFileInTheFolder()
        {
            var sheet = CueSheet.Parse("FILE \"CDImage.wav\" WAVE\nTRACK 01 AUDIO\nINDEX 01 00:00:00\n");
            var found = sheet.MatchFiles("Album.cue", new[] { "rip.flac", "Album.log" }, IsAudio);
            Assert.That(found["CDImage.wav"], Is.EqualTo("rip.flac"));
        }

        [Test]
        public void LeavesAFileUnmatchedWhenNothingFits()
        {
            var sheet = CueSheet.Parse("FILE \"CDImage.wav\" WAVE\nTRACK 01 AUDIO\nINDEX 01 00:00:00\n");
            var found = sheet.MatchFiles("Album.cue", new[] { "a.flac", "b.flac" }, IsAudio);
            Assert.That(found, Is.Empty);
        }

        [Test]
        public void DtoListsTheFilesThatWereNotFound()
        {
            var dto = AudioDetailsController.BuildCueDto("id", "Album.cue", CueSheet.Parse(Album), new[] { "a.flac", "b.flac" }, Describe);
            Assert.That(dto.MissingFiles, Is.EqualTo(new[] { "The Band - Live Album.wav" }));
        }

        [Test]
        public void DtoTracksCarryTheirAudioFile()
        {
            var dto = AudioDetailsController.BuildCueDto("id", "Album.cue", CueSheet.Parse(Album), new[] { "The Band - Live Album.flac" }, Describe);
            Assert.That(dto.Tracks.Select(t => t.File?.Name).Distinct(), Is.EqualTo(new[] { "The Band - Live Album.flac" }));
        }

        [Test]
        public void DtoTracksCarryTheirEnd()
        {
            var dto = AudioDetailsController.BuildCueDto("id", "Album.cue", CueSheet.Parse(Album), new[] { "The Band - Live Album.flac" }, Describe);
            Assert.That(dto.Tracks.Select(t => t.End), Is.EqualTo(new double?[] { 192.493, 465.987, null }).Within(0.001));
        }

        private static ApiFileDto Describe(string name) => new() { Id = name, Name = name, IsFile = true };
    }
}
