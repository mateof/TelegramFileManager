using System.Formats.Tar;
using System.IO.Compression;
using TelegramDownloader.Controllers.Api.V1;
using TelegramDownloader.Services.Archives;

namespace Test
{
    /// <summary>Recognising archives and the volumes of multi-volume sets by name.</summary>
    public class ArchiveNamesTest
    {
        private string _dir = null!;

        [SetUp]
        public void SetUp() => _dir = Directory.CreateTempSubdirectory("tfm-names-").FullName;

        [TearDown]
        public void TearDown() => Directory.Delete(_dir, true);

        private void Touch(params string[] names)
        {
            foreach (var n in names) File.WriteAllText(Path.Combine(_dir, n), "x");
        }

        [TestCase("Fotos.zip", "Fotos")]
        [TestCase("Disco.rar", "Disco")]
        [TestCase("Backup.7z", "Backup")]
        [TestCase("src.tar.gz", "src")]
        [TestCase("src.tgz", "src")]
        public void A_single_archive_is_named_after_its_file(string name, string baseName)
        {
            var set = ArchiveNames.SetOf(name)!;
            Assert.That(set.BaseName, Is.EqualTo(baseName));
            Assert.That(set.FirstVolume, Is.EqualTo(name));
            Assert.That(set.IsMultiVolume, Is.False);
        }

        [TestCase("notes.txt")]
        [TestCase("song.mp3")]
        [TestCase("")]
        public void Other_files_are_not_archives(string name)
        {
            Assert.That(ArchiveNames.IsArchive(name), Is.False);
        }

        [Test]
        public void The_parts_of_a_rar_set_belong_together()
        {
            var one = ArchiveNames.SetOf("Peli.part1.rar")!;
            var two = ArchiveNames.SetOf("Peli.part2.rar")!;
            Assert.That(two.Key, Is.EqualTo(one.Key));
            Assert.That(two.FirstVolume, Is.EqualTo("Peli.part1.rar"));
            Assert.That(two.BaseName, Is.EqualTo("Peli"));
        }

        [Test]
        public void Numbered_7z_volumes_belong_together()
        {
            Assert.That(ArchiveNames.SetOf("a.7z.002")!.Key, Is.EqualTo(ArchiveNames.SetOf("a.7z.001")!.Key));
            Assert.That(ArchiveNames.SetOf("a.7z.002")!.FirstVolume, Is.EqualTo("a.7z.001"));
        }

        [Test]
        public void Old_style_rar_volumes_start_at_the_rar_file()
        {
            var set = ArchiveNames.SetOf("Disco.r00")!;
            Assert.That(set.Key, Is.EqualTo(ArchiveNames.SetOf("Disco.rar")!.Key));
            Assert.That(set.FirstVolume, Is.EqualTo("Disco.rar"));
        }

        [Test]
        public void Volumes_are_read_in_order_whatever_the_zero_padding()
        {
            Touch("v.part10.rar", "v.part2.rar", "v.part1.rar", "other.part1.rar");
            var volumes = ArchiveNames.VolumesIn(_dir, ArchiveNames.SetOf("v.part10.rar")!);
            Assert.That(volumes.Select(v => v.Name), Is.EqualTo(new[] { "v.part1.rar", "v.part2.rar", "v.part10.rar" }));
        }

        [Test]
        public void A_set_without_its_first_volume_has_no_volumes()
        {
            Touch("v.part2.rar", "v.part3.rar");
            Assert.That(ArchiveNames.VolumesIn(_dir, ArchiveNames.SetOf("v.part2.rar")!), Is.Empty);
        }

        [Test]
        public void A_split_zip_ends_with_the_zip_file()
        {
            Touch("s.zip", "s.z02", "s.z01");
            var volumes = ArchiveNames.VolumesIn(_dir, ArchiveNames.SetOf("s.z01")!);
            Assert.That(volumes.Select(v => v.Name), Is.EqualTo(new[] { "s.z01", "s.z02", "s.zip" }));
        }
    }

    /// <summary>Base of the tests that need a folder and run operations.</summary>
    public abstract class ArchiveTestBase
    {
        protected string Dir = null!;
        protected static string Fixture(string name) => Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "Archives", name);

        [SetUp]
        public void CreateDir() => Dir = Directory.CreateTempSubdirectory("tfm-archive-").FullName;

        [TearDown]
        public void DeleteDir()
        {
            try { Directory.Delete(Dir, true); } catch { }
        }

        protected static ArchiveOperation NewOperation() => new(ArchiveKinds.Extract, "test", null, false);

        protected string Copy(string fixture)
        {
            var target = Path.Combine(Dir, fixture);
            File.Copy(Fixture(fixture), target);
            return target;
        }

        protected static IReadOnlyList<FileInfo> Volumes(string path) =>
            ArchiveNames.VolumesIn(Path.GetDirectoryName(path)!, ArchiveNames.SetOf(path)!);

        protected Task Extract(string archive, string destination, ExtractOptions? options = null, ArchiveOperation? operation = null) =>
            ArchiveExtractor.ExtractAsync(Volumes(archive), destination, options ?? new ExtractOptions(), operation ?? NewOperation(), CancellationToken.None);

        protected string MakeZip(string name, params (string Entry, string Text)[] entries)
        {
            var path = Path.Combine(Dir, name);
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var (entry, text) in entries)
            {
                using var w = new StreamWriter(zip.CreateEntry(entry).Open());
                w.Write(text);
            }
            return path;
        }

        protected static async Task<ArchiveOperation> Finished(ArchiveOperation operation)
        {
            await operation.Completion.WaitAsync(TimeSpan.FromSeconds(30));
            return operation;
        }
    }

    /// <summary>Extracting: formats, volumes, passwords and the safety rules.</summary>
    public class ArchiveExtractorTest : ArchiveTestBase
    {
        [Test]
        public async Task Extracts_a_7z_with_its_folders()
        {
            var archive = Copy("plain.7z");
            await Extract(archive, Path.Combine(Dir, "out"));
            Assert.That(File.ReadAllText(Path.Combine(Dir, "out", "album", "readme.txt")), Is.EqualTo("Hola mundo\n"));
            Assert.That(File.ReadAllText(Path.Combine(Dir, "out", "album", "disc 2", "track.txt")), Is.EqualTo("pista dos\n"));
        }

        [Test]
        public async Task Extracts_a_multi_volume_7z_from_any_volume()
        {
            Copy("multi.7z.001");
            Copy("multi.7z.002");
            var last = Copy("multi.7z.003");
            await Extract(last, Path.Combine(Dir, "out"));
            Assert.That(new FileInfo(Path.Combine(Dir, "out", "big.bin")).Length, Is.EqualTo(40000));
            Assert.That(File.Exists(Path.Combine(Dir, "out", "album", "readme.txt")), Is.True);
        }

        [Test]
        public void A_missing_volume_stops_with_missing_volume()
        {
            Copy("multi.7z.001");
            var third = Copy("multi.7z.003");
            var ex = Assert.ThrowsAsync<ArchiveOperationException>(() => Extract(third, Path.Combine(Dir, "out")));
            Assert.That(ex!.Code, Is.AnyOf(ArchiveErrorCodes.MissingVolume, ArchiveErrorCodes.Corrupt));
        }

        [Test]
        public void A_protected_archive_without_password_asks_for_it()
        {
            var archive = Copy("secret.7z");
            var ex = Assert.ThrowsAsync<ArchiveOperationException>(() => Extract(archive, Path.Combine(Dir, "out")));
            Assert.That(ex!.Code, Is.EqualTo(ArchiveErrorCodes.PasswordRequired));
        }

        [Test]
        public void A_wrong_password_is_reported()
        {
            var archive = Copy("secret.zip");
            var ex = Assert.ThrowsAsync<ArchiveOperationException>(() => Extract(archive, Path.Combine(Dir, "out"), new ExtractOptions { Password = "nope" }));
            Assert.That(ex!.Code, Is.EqualTo(ArchiveErrorCodes.WrongPassword));
        }

        [Test]
        public void A_wrong_password_for_encrypted_names_is_reported()
        {
            var archive = Copy("secret.7z");
            var ex = Assert.ThrowsAsync<ArchiveOperationException>(() => Extract(archive, Path.Combine(Dir, "out"), new ExtractOptions { Password = "nope" }));
            Assert.That(ex!.Code, Is.EqualTo(ArchiveErrorCodes.WrongPassword));
        }

        [Test]
        public async Task Extracts_an_aes_zip_with_its_password()
        {
            var archive = Copy("secret.zip");
            await Extract(archive, Path.Combine(Dir, "out"), new ExtractOptions { Password = "1234" });
            Assert.That(File.ReadAllText(Path.Combine(Dir, "out", "album", "readme.txt")), Is.EqualTo("Hola mundo\n"));
        }

        [Test]
        public async Task Extracts_a_7z_with_encrypted_names_with_its_password()
        {
            var archive = Copy("secret.7z");
            await Extract(archive, Path.Combine(Dir, "out"), new ExtractOptions { Password = "1234" });
            Assert.That(File.Exists(Path.Combine(Dir, "out", "album", "disc 2", "track.txt")), Is.True);
        }

        [Test]
        public async Task Entries_that_climb_out_of_the_destination_are_not_written()
        {
            var archive = MakeZip("evil.zip", ("../escaped.txt", "x"), ("ok.txt", "fine"), ("a/../../also.txt", "x"));
            var operation = NewOperation();
            await Extract(archive, Path.Combine(Dir, "out"), operation: operation);
            Assert.That(File.Exists(Path.Combine(Dir, "escaped.txt")), Is.False);
            Assert.That(File.Exists(Path.Combine(Dir, "also.txt")), Is.False);
            Assert.That(File.ReadAllText(Path.Combine(Dir, "out", "ok.txt")), Is.EqualTo("fine"));
            Assert.That(operation.Snapshot().FailedCount, Is.EqualTo(2));
        }

        [Test]
        public void Absolute_entry_paths_are_refused()
        {
            Assert.That(ArchiveExtractor.TryTargetPath(Dir, "/etc/passwd", out _, out var reason), Is.False);
            Assert.That(reason, Is.Not.Null);
            Assert.That(ArchiveExtractor.TryTargetPath(Dir, "C:/Windows/x.dll", out _, out _), Is.False);
        }

        [Test]
        public async Task Links_in_a_tar_are_not_created()
        {
            var path = Path.Combine(Dir, "links.tar");
            using (var file = File.Create(path))
            using (var tar = new TarWriter(file, TarEntryFormat.Pax))
            {
                tar.WriteEntry(new PaxTarEntry(TarEntryType.SymbolicLink, "passwd") { LinkName = "/etc/passwd" });
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "real.txt") { DataStream = new MemoryStream("ok"u8.ToArray()) });
            }
            var operation = NewOperation();
            await Extract(path, Path.Combine(Dir, "out"), operation: operation);
            Assert.That(File.Exists(Path.Combine(Dir, "out", "passwd")), Is.False);
            Assert.That(File.ReadAllText(Path.Combine(Dir, "out", "real.txt")), Is.EqualTo("ok"));
            Assert.That(operation.Snapshot().Failed.Single().Reason, Does.Contain("Links"));
        }

        [Test]
        public void Stops_before_starting_when_the_disk_has_no_room()
        {
            var archive = MakeZip("big.zip", ("a.txt", new string('a', 10_000)));
            var ex = Assert.ThrowsAsync<ArchiveOperationException>(() =>
                Extract(archive, Path.Combine(Dir, "out"), new ExtractOptions { FreeSpace = 5_000, ReserveBytes = 0 }));
            Assert.That(ex!.Code, Is.EqualTo(ArchiveErrorCodes.NotEnoughSpace));
            Assert.That(File.Exists(Path.Combine(Dir, "out", "a.txt")), Is.False);
        }

        [Test]
        public async Task Existing_files_are_kept_and_the_new_one_renamed_by_default()
        {
            var archive = MakeZip("a.zip", ("note.txt", "new"));
            Directory.CreateDirectory(Path.Combine(Dir, "out"));
            File.WriteAllText(Path.Combine(Dir, "out", "note.txt"), "old");
            await Extract(archive, Path.Combine(Dir, "out"));
            Assert.That(File.ReadAllText(Path.Combine(Dir, "out", "note.txt")), Is.EqualTo("old"));
            Assert.That(File.ReadAllText(Path.Combine(Dir, "out", "note (1).txt")), Is.EqualTo("new"));
        }

        [Test]
        public async Task Skip_leaves_existing_files_alone()
        {
            var archive = MakeZip("a.zip", ("note.txt", "new"));
            Directory.CreateDirectory(Path.Combine(Dir, "out"));
            File.WriteAllText(Path.Combine(Dir, "out", "note.txt"), "old");
            await Extract(archive, Path.Combine(Dir, "out"), new ExtractOptions { Overwrite = OverwriteMode.Skip });
            Assert.That(File.ReadAllText(Path.Combine(Dir, "out", "note.txt")), Is.EqualTo("old"));
            Assert.That(File.Exists(Path.Combine(Dir, "out", "note (1).txt")), Is.False);
        }

        [Test]
        public async Task Overwrite_replaces_existing_files()
        {
            var archive = MakeZip("a.zip", ("note.txt", "new"));
            Directory.CreateDirectory(Path.Combine(Dir, "out"));
            File.WriteAllText(Path.Combine(Dir, "out", "note.txt"), "old");
            await Extract(archive, Path.Combine(Dir, "out"), new ExtractOptions { Overwrite = OverwriteMode.Overwrite });
            Assert.That(File.ReadAllText(Path.Combine(Dir, "out", "note.txt")), Is.EqualTo("new"));
        }

        [Test]
        public async Task Reports_the_totals_and_the_progress()
        {
            var archive = MakeZip("a.zip", ("one.txt", "12345"), ("two.txt", "123"));
            var operation = NewOperation();
            await Extract(archive, Path.Combine(Dir, "out"), operation: operation);
            var s = operation.Snapshot();
            Assert.That((s.TotalFiles, s.TotalBytes, s.ProcessedFiles, s.ProcessedBytes), Is.EqualTo((2, 8L, 2, 8L)));
        }

        [Test]
        public void A_damaged_file_is_reported_as_not_an_archive_or_corrupt()
        {
            var path = Path.Combine(Dir, "broken.zip");
            File.WriteAllText(path, "this is not a zip file at all");
            var ex = Assert.ThrowsAsync<ArchiveOperationException>(() => Extract(path, Path.Combine(Dir, "out")));
            Assert.That(ex!.Code, Is.AnyOf(ArchiveErrorCodes.Unsupported, ArchiveErrorCodes.Corrupt));
        }

        [Test]
        public void Lists_the_entries_and_totals_without_extracting()
        {
            var listing = ArchiveExtractor.List(Volumes(Copy("plain.7z")), null);
            Assert.That(listing.Format, Is.EqualTo("7z"));
            Assert.That(listing.FileCount, Is.EqualTo(2));
            Assert.That(listing.TotalSize, Is.EqualTo(21));
            Assert.That(listing.Entries.Select(e => e.Path), Does.Contain("album/disc 2/track.txt"));
            Assert.That(Directory.GetFiles(Dir), Has.Length.EqualTo(1));
        }

        [Test]
        public void Listing_an_archive_with_encrypted_names_needs_the_password()
        {
            var ex = Assert.Throws<ArchiveOperationException>(() => ArchiveExtractor.List(Volumes(Copy("secret.7z")), null));
            Assert.That(ex!.Code, Is.EqualTo(ArchiveErrorCodes.PasswordRequired));
        }
    }

    /// <summary>Compressing and the background operations around both.</summary>
    public class ArchiveOperationServiceTest : ArchiveTestBase
    {
        private ArchiveOperationService _service = null!;

        [SetUp]
        public void CreateService() => _service = new ArchiveOperationService(new ArchiveOperationRegistry(), Microsoft.Extensions.Logging.Abstractions.NullLogger<ArchiveOperationService>.Instance);

        private void Folder(string path, params (string Name, string Text)[] files)
        {
            Directory.CreateDirectory(Path.Combine(Dir, path));
            foreach (var (name, text) in files) File.WriteAllText(Path.Combine(Dir, path, name), text);
        }

        [Test]
        public async Task Extracts_into_a_folder_named_after_the_archive()
        {
            Copy("plain.7z");
            var operation = await Finished(_service.StartExtract(Dir, "plain.7z", new ExtractRequestOptions()));
            Assert.That(operation.Phase, Is.EqualTo(ArchivePhases.Done));
            Assert.That(operation.Destination, Is.EqualTo("plain"));
            Assert.That(File.Exists(Path.Combine(Dir, "plain", "album", "readme.txt")), Is.True);
        }

        [Test]
        public async Task Deletes_every_volume_after_a_complete_extraction_when_asked()
        {
            Copy("multi.7z.001");
            Copy("multi.7z.002");
            Copy("multi.7z.003");
            var operation = await Finished(_service.StartExtract(Dir, "multi.7z.002", new ExtractRequestOptions { DeleteArchive = true }));
            Assert.That(operation.Snapshot().ArchivesDeleted, Is.True);
            Assert.That(Directory.GetFiles(Dir), Is.Empty);
            Assert.That(File.Exists(Path.Combine(Dir, "multi", "big.bin")), Is.True);
        }

        [Test]
        public async Task Keeps_the_archive_when_an_entry_failed()
        {
            MakeZip("evil.zip", ("../x.txt", "x"), ("ok.txt", "ok"));
            var operation = await Finished(_service.StartExtract(Dir, "evil.zip", new ExtractRequestOptions { DeleteArchive = true }));
            Assert.That(operation.Snapshot().ArchivesDeleted, Is.False);
            Assert.That(File.Exists(Path.Combine(Dir, "evil.zip")), Is.True);
        }

        [Test]
        public async Task A_failed_extraction_keeps_the_archive_and_says_why()
        {
            Copy("secret.7z");
            var operation = await Finished(_service.StartExtract(Dir, "secret.7z", new ExtractRequestOptions { DeleteArchive = true }));
            var s = operation.Snapshot();
            Assert.That((s.Phase, s.ErrorCode), Is.EqualTo((ArchivePhases.Failed, ArchiveErrorCodes.PasswordRequired)));
            Assert.That(File.Exists(Path.Combine(Dir, "secret.7z")), Is.True);
        }

        [Test]
        public async Task Refuses_an_archive_outside_the_root()
        {
            var operation = await Finished(_service.StartExtract(Dir, "../elsewhere.zip", new ExtractRequestOptions()));
            Assert.That(operation.Snapshot().ErrorCode, Is.EqualTo(ArchiveErrorCodes.NotFound));
        }

        [TestCase(CompressFormats.Zip)]
        [TestCase(CompressFormats.TarGz)]
        public async Task A_compressed_folder_extracts_back_the_same(string format)
        {
            Folder("docs/sub", ("b.txt", "bee"));
            Folder("docs", ("a.txt", "ay"));
            var compress = await Finished(_service.StartCompress(Dir, new[] { "docs" }, new CompressRequestOptions { Format = format }));
            Assert.That(compress.Phase, Is.EqualTo(ArchivePhases.Done), compress.Snapshot().Error);
            Assert.That(compress.Destination, Is.EqualTo("docs" + CompressFormats.Extension(format)));

            await Extract(Path.Combine(Dir, compress.Destination!), Path.Combine(Dir, "back"));
            Assert.That(File.ReadAllText(Path.Combine(Dir, "back", "docs", "a.txt")), Is.EqualTo("ay"));
            Assert.That(File.ReadAllText(Path.Combine(Dir, "back", "docs", "sub", "b.txt")), Is.EqualTo("bee"));
        }

        [Test]
        public async Task Creates_7z_archives_with_7zip()
        {
            if (!SevenZipTool.Available) Assert.Ignore("7-Zip is not installed");
            Folder("docs", ("a.txt", "ay"));
            var compress = await Finished(_service.StartCompress(Dir, new[] { "docs/a.txt" }, new CompressRequestOptions { Format = CompressFormats.SevenZip }));
            Assert.That(compress.Phase, Is.EqualTo(ArchivePhases.Done), compress.Snapshot().Error);
            await Extract(Path.Combine(Dir, "docs", "a.7z"), Path.Combine(Dir, "back"));
            Assert.That(File.ReadAllText(Path.Combine(Dir, "back", "a.txt")), Is.EqualTo("ay"));
        }

        [Test]
        public async Task A_taken_name_gets_a_number()
        {
            Folder("docs", ("a.txt", "ay"));
            File.WriteAllText(Path.Combine(Dir, "docs", "a.zip"), "already here");
            var compress = await Finished(_service.StartCompress(Dir, new[] { "docs/a.txt" }, new CompressRequestOptions()));
            Assert.That(compress.Destination, Is.EqualTo("docs/a (1).zip"));
            Assert.That(File.ReadAllText(Path.Combine(Dir, "docs", "a.zip")), Is.EqualTo("already here"));
        }

        [Test]
        public async Task Several_items_are_named_after_their_folder()
        {
            Folder("Vacaciones", ("1.jpg", "1"), ("2.jpg", "2"));
            var compress = await Finished(_service.StartCompress(Dir, new[] { "Vacaciones/1.jpg", "Vacaciones/2.jpg" }, new CompressRequestOptions()));
            Assert.That(compress.Destination, Is.EqualTo("Vacaciones/Vacaciones.zip"));
        }

        [Test]
        public async Task A_cancelled_compression_leaves_no_archive()
        {
            Folder("docs", ("a.txt", new string('a', 1000)));
            var registry = new ArchiveOperationRegistry();
            var blocker = new TaskCompletionSource();
            // Holds the queue so the compression is still queued when cancelled
            registry.Start(ArchiveKinds.Extract, "blocker", null, false, (_, _) => blocker.Task);
            var service = new ArchiveOperationService(registry, Microsoft.Extensions.Logging.Abstractions.NullLogger<ArchiveOperationService>.Instance);
            var compress = service.StartCompress(Dir, new[] { "docs" }, new CompressRequestOptions());
            compress.Cancel();
            blocker.SetResult();
            await Finished(compress);
            Assert.That(compress.Phase, Is.EqualTo(ArchivePhases.Cancelled));
            Assert.That(Directory.GetFiles(Dir, "*.zip*", SearchOption.AllDirectories), Is.Empty);
        }

        [Test]
        public async Task Operations_run_one_at_a_time()
        {
            var registry = new ArchiveOperationRegistry();
            var first = new TaskCompletionSource();
            var a = registry.Start(ArchiveKinds.Extract, "a", null, false, (_, _) => first.Task);
            var b = registry.Start(ArchiveKinds.Extract, "b", null, false, (_, _) => Task.CompletedTask);
            await Task.Delay(100);
            Assert.That(b.Phase, Is.EqualTo(ArchivePhases.Queued));
            first.SetResult();
            await Finished(b);
            Assert.That((a.Phase, b.Phase), Is.EqualTo((ArchivePhases.Done, ArchivePhases.Done)));
        }
    }

    /// <summary>When a downloaded archive is extracted.</summary>
    public class AutoExtractCoordinatorTest
    {
        private readonly List<string> _started = new();
        private readonly HashSet<string> _onDisk = new(StringComparer.OrdinalIgnoreCase);
        private AutoExtractCoordinator _coordinator = null!;
        private static readonly string Folder = Path.Combine(Path.GetTempPath(), "dl");
        private static string P(string name) => Path.Combine(Folder, name);

        [SetUp]
        public void SetUp()
        {
            _started.Clear();
            _onDisk.Clear();
            _coordinator = new AutoExtractCoordinator((path, _) => _started.Add(Path.GetFileName(path)),
                (folder, set) => _onDisk.Contains(set.FirstVolume) || _onDisk.Any(n => set.Contains(n) && ArchiveNames.VolumeNumber(n) == 1));
        }

        private void Download(AutoExtractTag tag, params string[] names)
        {
            foreach (var n in names) _coordinator.Expected(P(n), tag);
        }

        private void Finish(AutoExtractTag tag, string name)
        {
            _onDisk.Add(name);
            _coordinator.Ready(P(name), tag);
        }

        [Test]
        public void A_single_archive_is_extracted_when_it_finishes()
        {
            var tag = AutoExtractTag.New(false, null);
            Download(tag, "fotos.zip");
            Finish(tag, "fotos.zip");
            Assert.That(_started, Is.EqualTo(new[] { "fotos.zip" }));
        }

        [Test]
        public void A_multi_volume_set_waits_for_its_last_volume()
        {
            var tag = AutoExtractTag.New(false, null);
            Download(tag, "peli.part1.rar", "peli.part2.rar", "peli.part3.rar");
            Finish(tag, "peli.part3.rar");
            Finish(tag, "peli.part1.rar");
            Assert.That(_started, Is.Empty);
            Finish(tag, "peli.part2.rar");
            Assert.That(_started, Has.Count.EqualTo(1));
        }

        [Test]
        public void A_failed_volume_keeps_the_set_from_being_extracted()
        {
            var tag = AutoExtractTag.New(false, null);
            Download(tag, "a.7z.001", "a.7z.002");
            _coordinator.Abandoned(P("a.7z.002"), tag);
            Finish(tag, "a.7z.001");
            Assert.That(_started, Is.Empty);
        }

        [Test]
        public void A_retried_volume_that_completes_releases_the_set()
        {
            var tag = AutoExtractTag.New(false, null);
            Download(tag, "a.7z.001", "a.7z.002");
            _coordinator.Abandoned(P("a.7z.002"), tag);
            Finish(tag, "a.7z.001");
            Finish(tag, "a.7z.002");
            Assert.That(_started, Has.Count.EqualTo(1));
        }

        [Test]
        public void A_set_is_extracted_once()
        {
            var tag = AutoExtractTag.New(false, null);
            Download(tag, "x.zip");
            Finish(tag, "x.zip");
            _coordinator.Ready(P("x.zip"), tag);
            Assert.That(_started, Has.Count.EqualTo(1));
        }

        [Test]
        public void Waits_for_the_first_volume_when_it_is_not_on_disk()
        {
            var tag = AutoExtractTag.New(false, null);
            Download(tag, "b.part2.rar");
            Finish(tag, "b.part2.rar");
            Assert.That(_started, Is.Empty);
        }

        [Test]
        public void Other_files_of_the_download_are_ignored()
        {
            var tag = AutoExtractTag.New(false, null);
            Download(tag, "song.mp3", "y.zip");
            Finish(tag, "y.zip");
            Assert.That(_started, Is.EqualTo(new[] { "y.zip" }));
        }

        [Test]
        public void A_resumed_volume_keeps_the_password_of_its_request()
        {
            AutoExtractTag? used = null;
            var coordinator = new AutoExtractCoordinator((_, t) => used = t, (_, _) => true);
            var original = new AutoExtractTag("g1", true, "secret");
            coordinator.Expected(P("c.zip"), original);
            coordinator.Ready(P("c.zip"), new AutoExtractTag("g1", true));
            Assert.That(used!.Password, Is.EqualTo("secret"));
        }
    }

    /// <summary>The local folder a channel download goes to when the channel folders are kept.</summary>
    public class TransfersTargetFolderTest
    {
        [TestCase("/music/rock/", "music/rock")]
        [TestCase("/", "")]
        [TestCase("Files/", "")]
        [TestCase(null, "")]
        public void Channel_folders_map_to_local_folders(string? filterPath, string expected)
        {
            Assert.That(TransfersController.ChannelFolderOf(filterPath), Is.EqualTo(expected));
        }
    }
}
