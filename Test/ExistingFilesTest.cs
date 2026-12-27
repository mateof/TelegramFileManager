using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using TelegramDownloader.Data;
using TelegramDownloader.Data.db;
using TelegramDownloader.Models;
using TelegramDownloader.Models.FileSystem;
using TelegramDownloader.Models.Persistence;
using TelegramDownloader.Services;
using TelegramDownloader.Services.Transfers;
using TelegramDownloader.Services.Upload;

namespace Test
{
    /// <summary>What a transfer does when the destination already has the file.</summary>
    public class ExistingFilesTest
    {
        /// <summary>Answers every call with a completed task / default value, unless a handler is set.</summary>
        public class Fake : DispatchProxy
        {
            public readonly Dictionary<string, Func<object?[], object?>> On = new();
            public readonly List<(string Name, object?[] Args)> Calls = new();

            protected override object? Invoke(MethodInfo? method, object?[]? args)
            {
                args ??= Array.Empty<object?>();
                lock (Calls) Calls.Add((method!.Name, args));
                if (On.TryGetValue(method.Name, out var handler)) return handler(args);
                var type = method.ReturnType;
                if (type == typeof(void)) return null;
                if (type == typeof(Task)) return Task.CompletedTask;
                if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
                {
                    var result = type.GetGenericArguments()[0];
                    return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(result)
                        .Invoke(null, new[] { result.IsValueType ? Activator.CreateInstance(result) : null });
                }
                return type.IsValueType ? Activator.CreateInstance(type) : null;
            }
        }

        private string _root = "";
        private string _previousLocalDir = "";
        private Fake _telegram = null!;
        private Fake _db = null!;
        private Fake _persistence = null!;
        private TransactionInfoService _tis = null!;
        private FileServiceV2 _files = null!;

        [SetUp]
        public void SetUp()
        {
            _root = Directory.CreateTempSubdirectory("tfm-existing").FullName;
            _previousLocalDir = FileService.LOCALDIR;
            FileService.LOCALDIR = _root;
            var telegram = DispatchProxy.Create<ITelegramService, Fake>();
            var db = DispatchProxy.Create<IDbService, Fake>();
            var persistence = DispatchProxy.Create<ITaskPersistenceService, Fake>();
            _telegram = (Fake)(object)telegram;
            _db = (Fake)(object)db;
            _persistence = (Fake)(object)persistence;
            _telegram.On[nameof(ITelegramService.getChatName)] = _ => "chat";
            _tis = new TransactionInfoService(NullLogger<IFileService>.Instance);
            _files = new FileServiceV2(telegram, db, NullLogger<IFileService>.Instance, _tis, persistence);
        }

        [TearDown]
        public void TearDown()
        {
            FileService.LOCALDIR = _previousLocalDir;
            try { Directory.Delete(_root, true); } catch (IOException) { }
        }

        private string Write(string name, string content)
        {
            var path = Path.Combine(_root, name);
            File.WriteAllText(path, content);
            return path;
        }

        // ---- choosing where a download goes

        [TestCase("overwrite", true, ExistingFileAction.Overwrite)]
        [TestCase(" Skip-Same-Size ", true, ExistingFileAction.SkipSameSize)]
        [TestCase(null, true, ExistingFileAction.Skip)]
        [TestCase("auto", false, ExistingFileAction.Skip)]
        [TestCase("other", false, ExistingFileAction.Skip)]
        public void Values(string? value, bool valid, ExistingFileAction expected)
        {
            Assert.That(ExistingFileActions.TryParse(value, ExistingFileAction.Skip, allowAuto: false, out var action), Is.EqualTo(valid));
            Assert.That(action, Is.EqualTo(expected));
        }

        [TestCase(ExistingFileAction.Overwrite, 3, "a.txt", true)]
        [TestCase(ExistingFileAction.Overwrite, 9, "a.txt", true)]
        [TestCase(ExistingFileAction.Skip, 9, null, false)]
        [TestCase(ExistingFileAction.SkipSameSize, 3, null, false)]
        [TestCase(ExistingFileAction.SkipSameSize, 9, "a.txt", true)]
        [TestCase(ExistingFileAction.Rename, 3, "a (2).txt", false)]
        public void AFileAlreadyThere(ExistingFileAction action, long size, string? expected, bool keepOld)
        {
            Write("a.txt", "old");
            var target = new DownloadTargetPlanner(action).Take(_root, "a.txt", size);
            Assert.That(Path.GetFileName(target.Path), Is.EqualTo(expected));
            Assert.That(target.KeepOldUntilDone, Is.EqualTo(keepOld));
        }

        [TestCase(ExistingFileAction.Skip)]
        [TestCase(ExistingFileAction.SkipSameSize)]
        [TestCase(ExistingFileAction.Overwrite)]
        public void WhatAnUnfinishedDownloadLeftIsNotAFinishedFile(ExistingFileAction action)
        {
            var path = Write("a.txt", "old");
            var planner = new DownloadTargetPlanner(action, new[] { path });
            Assert.That(planner.StateOf(path, 3), Is.EqualTo(DownloadTargetState.Partial));
            Assert.That(planner.Take(_root, "a.txt", 3), Is.EqualTo(new DownloadTarget(path, false)));
        }

        [Test]
        public void NamesInUseByOtherDownloadsAreRespected()
        {
            var busy = Path.Combine(_root, "a.txt");
            Assert.That(new DownloadTargetPlanner(ExistingFileAction.SkipSameSize, isBusy: p => p == busy).Take(_root, "a.txt", 1).Skipped);

            var rename = new DownloadTargetPlanner(ExistingFileAction.Rename, isBusy: p => p == busy);
            Assert.That(Path.GetFileName(rename.Take(_root, "a.txt", 1).Path), Is.EqualTo("a (2).txt"));
            Assert.That(Path.GetFileName(rename.Take(_root, "a.txt", 1).Path), Is.EqualTo("a (3).txt"), "two files of the same request");
        }

        // ---- downloads through the real service

        private static BsonFileManagerModel ChannelFile(string name, long size)
            => new() { Id = "id-" + name, Name = name, IsFile = true, Size = size, MessageId = 7, FilterPath = "/", FilePath = "/" + name };

        private void ChannelSends(byte[] content, Func<DownloadModel, Task>? before = null)
        {
            _telegram.On[nameof(ITelegramService.getMessageFile)] = _ => Task.FromResult(new TL.Message
            {
                media = new TL.MessageMediaDocument { document = new TL.Document { size = content.Length } }
            });
            _telegram.On[nameof(ITelegramService.DownloadFileAndReturnWithOffset)] = args =>
            {
                async Task<Stream> Run()
                {
                    var stream = (Stream)args[1]!;
                    var model = (DownloadModel)args[4]!;
                    // As several connections do: the whole size is reserved first
                    stream.SetLength(content.Length);
                    if (before != null) await before(model);
                    stream.Write(content);
                    model.ProgressCallback(content.Length, content.Length);
                    return stream;
                }
                return Run();
            };
        }

        private async Task<DownloadModel?> Download(string name, long size, ExistingFileAction action, Action<DownloadModel>? started = null)
        {
            var file = ChannelFile(name, size);
            _db.On[nameof(IDbService.getFileById)] = _ => Task.FromResult(file);
            var planner = await _files.CreateDownloadTargetPlanner(action);
            var before = _tis.downloadModels.Count;
            await _files.downloadFile("1", new List<FsEntry> { file.ToFsEntry() }, _root, null, null, planner);
            var model = _tis.downloadModels.Concat(_tis.pendingDownloadModels).FirstOrDefault();
            if (model == null) return null;
            started?.Invoke(model);
            for (int i = 0; i < 200 && (model.IsRunning || model.state is StateTask.Working or StateTask.Pending); i++)
                await Task.Delay(50);
            await Task.Delay(100); // what listens to the end of the run
            return model;
        }

        private string[] Names() => Directory.GetFiles(_root).Select(f => Path.GetFileName(f)!).OrderBy(f => f, StringComparer.Ordinal).ToArray();

        [Test]
        public async Task OverwriteReplacesTheFileWhenItIsComplete()
        {
            var path = Write("a.txt", "old");
            string during = "";
            ChannelSends("new content"u8.ToArray(), _ => { during = File.ReadAllText(path); return Task.CompletedTask; });

            var model = await Download("a.txt", 11, ExistingFileAction.Overwrite);

            Assert.That(model!.state, Is.EqualTo(StateTask.Completed));
            Assert.That(during, Is.EqualTo("old"), "the old file stays while the new one downloads");
            Assert.That(File.ReadAllText(path), Is.EqualTo("new content"));
            Assert.That(Names(), Is.EqualTo(new[] { "a.txt" }));
        }

        [Test]
        public async Task AFailedOverwriteKeepsTheOldFileAndCanBeRetried()
        {
            var path = Write("a.txt", "old");
            bool fail = true;
            ChannelSends("new content"u8.ToArray(), _ => fail ? throw new IOException("no network") : Task.CompletedTask);

            var model = await Download("a.txt", 11, ExistingFileAction.Overwrite);
            Assert.That(model!.state, Is.EqualTo(StateTask.Error));
            Assert.That(File.ReadAllText(path), Is.EqualTo("old"));
            Assert.That(new FileInfo(model.WorkingPath).Length, Is.Zero, "the reserved size is given back");

            fail = false;
            model.RetryCallback();
            for (int i = 0; i < 100 && model.IsRunning; i++) await Task.Delay(50);
            Assert.That(File.ReadAllText(path), Is.EqualTo("new content"));
            Assert.That(Names(), Is.EqualTo(new[] { "a.txt" }));
        }

        [Test]
        public async Task ACanceledOverwriteLeavesOnlyTheOldFile()
        {
            var path = Write("a.txt", "old");
            var gate = new TaskCompletionSource();
            ChannelSends("new content"u8.ToArray(), _ => gate.Task);

            var model = await Download("a.txt", 11, ExistingFileAction.Overwrite, m => { m.Cancel(); gate.SetResult(); });

            Assert.That(model!.state, Is.EqualTo(StateTask.Canceled));
            Assert.That(File.ReadAllText(path), Is.EqualTo("old"));
            Assert.That(Names(), Is.EqualTo(new[] { "a.txt" }));
        }

        [Test]
        public async Task ACanceledNewDownloadDoesNotLookComplete()
        {
            var gate = new TaskCompletionSource();
            ChannelSends("new content"u8.ToArray(), _ => gate.Task);
            await Download("a.txt", 11, ExistingFileAction.Overwrite, m => { m.Cancel(); gate.SetResult(); });
            Assert.That(new FileInfo(Path.Combine(_root, "a.txt")).Length, Is.LessThan(11));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task ASplitFileAlsoReplacesTheOldOneAtTheEnd(bool secondPartFails)
        {
            var path = Write("big.bin", "old");
            int part = 0;
            ChannelSends("12345"u8.ToArray());
            _telegram.On[nameof(ITelegramService.DownloadFileAndReturnWithOffset)] = args =>
            {
                part++;
                if (secondPartFails && part == 2) return Task.FromException<Stream>(new IOException("no network"));
                var stream = (Stream)args[1]!;
                stream.Write("12345"u8);
                ((DownloadModel)args[4]!).ProgressCallback(5, 5);
                return Task.FromResult(stream);
            };
            var file = ChannelFile("big.bin", 10);
            file.isSplit = true;
            file.ListMessageId = new List<int> { 1, 2 };
            _db.On[nameof(IDbService.getFileById)] = _ => Task.FromResult(file);

            await _files.downloadFile("1", new List<FsEntry> { file.ToFsEntry() }, _root, null, null,
                await _files.CreateDownloadTargetPlanner(ExistingFileAction.Overwrite));
            string finished = secondPartFails ? nameof(ITaskPersistenceService.MarkError) : nameof(ITaskPersistenceService.MarkCompleted);
            for (int i = 0; i < 200; i++)
            {
                lock (_persistence.Calls)
                    if (_persistence.Calls.Any(c => c.Name == finished)) break;
                await Task.Delay(50);
            }

            Assert.That(File.ReadAllText(path), Is.EqualTo(secondPartFails ? "old" : "1234512345"));
            Assert.That(Names().Length, Is.EqualTo(secondPartFails ? 2 : 1), "the parts are kept to go on, only after a failure");
        }

        [Test]
        public async Task SkipQueuesNothingAndRenameKeepsBoth()
        {
            Write("a.txt", "old");
            ChannelSends("new"u8.ToArray());
            Assert.That(await Download("a.txt", 3, ExistingFileAction.SkipSameSize), Is.Null);

            await Download("a.txt", 3, ExistingFileAction.Rename);
            Assert.That(Names(), Is.EqualTo(new[] { "a (2).txt", "a.txt" }));
            Assert.That(File.ReadAllText(Path.Combine(_root, "a.txt")), Is.EqualTo("old"));
        }

        [Test]
        public async Task LeftoversComeFromTheSavedDownloads()
        {
            var partial = Write("partial.txt", "xxx");
            var finished = Write("finished.txt", "xxx");
            var kept = Write("kept.txt", "xxx");
            File.SetLastWriteTimeUtc(partial, DateTime.UtcNow.AddHours(-2));
            _persistence.On["get_" + nameof(ITaskPersistenceService.IsEnabled)] = _ => true;
            _persistence.On[nameof(ITaskPersistenceService.LoadPendingTasks)] = _ => Task.FromResult(new List<PersistedTaskModel>
            {
                new() { Type = TaskType.Download, DestinationPath = partial, LastUpdated = DateTime.UtcNow.AddHours(-2) },
                new() { Type = TaskType.Download, DestinationPath = finished, LastUpdated = DateTime.UtcNow.AddHours(-2) },
                new() { Type = TaskType.Download, DestinationPath = kept, WorkingPath = kept + ".1.tfmpart", LastUpdated = DateTime.UtcNow }
            });

            var planner = await _files.CreateDownloadTargetPlanner(ExistingFileAction.Skip);

            Assert.That(planner.StateOf(partial, 3), Is.EqualTo(DownloadTargetState.Partial));
            Assert.That(planner.StateOf(finished, 3), Is.EqualTo(DownloadTargetState.SameSize), "something else completed it afterwards");
            Assert.That(planner.StateOf(kept, 3), Is.EqualTo(DownloadTargetState.SameSize), "that download was writing apart");
        }

        [Test]
        public async Task ThePreviewCountsWhatIsAlreadyThere()
        {
            Directory.CreateDirectory(Path.Combine(_root, "album"));
            Write("album/1.mp3", "123");
            Write("album/2.mp3", "1");
            _db.On[nameof(IDbService.getAllFilesInDirectoryPath)] = args => Task.FromResult(
                (string)args[1]! == "/album/"
                    ? new List<BsonFileManagerModel> { ChannelFile("1.mp3", 3), ChannelFile("2.mp3", 3), ChannelFile("3.mp3", 3) }
                    : new List<BsonFileManagerModel>());
            var result = new DownloadPreviewResult();

            await _files.PreviewDownload("1", new List<FsEntry> { new() { Name = "album", FilterPath = "/", IsFile = false } }, _root, null,
                new DownloadTargetPlanner(ExistingFileAction.Overwrite), result);

            Assert.That((result.Files, result.Bytes, result.NewFiles, result.SameSize, result.DifferentSize), Is.EqualTo((3, 9L, 1, 1, 1)));
            Assert.That(result.Items.Select(i => (i.Path, i.State, i.ExistingSize)),
                Is.EqualTo(new[] { ("album/1.mp3", "same-size", 3L), ("album/2.mp3", "different-size", 1L) }));
        }

        [Test]
        public void AResumedDownloadLooksAtItsWorkingFile()
        {
            var fs = new FakeResumeFileSystem();
            fs.Files["/d/a.mkv"] = 500L << 20;
            fs.Files["/d/a.mkv.1.tfmpart"] = 30L << 20;
            var task = new PersistedTaskModel
            {
                InternalId = "x", Type = TaskType.Download, State = StateTask.Pending, ChannelId = "1", MessageId = 1,
                DestinationPath = "/d/a.mkv", WorkingPath = "/d/a.mkv.1.tfmpart", TotalSize = 100L << 20, TransmittedBytes = 40L << 20
            };
            Assert.That(TransferResumePlanner.Plan(task, ResumeTrigger.Startup, false, fs, "/d").ResumeOffset, Is.EqualTo(30L << 20));
        }

        // ---- uploads

        private static readonly DateTime T0 = new(2024, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        private static BsonFileManagerModel Indexed(string path, long size, DateTime modified, bool isFile = true)
            => new() { Id = path, FilePath = path, Name = Path.GetFileName(path), IsFile = isFile, Size = size, DateModified = modified, FilterPath = "/", MessageId = 1 };

        private static UploadFilePlan Plan(ExistingFileAction action, long size, DateTime? resumedSince, params BsonFileManagerModel[] index)
            => FolderUploadPlanning.PlanFile("/d/", "a.txt", size, T0, p => index.FirstOrDefault(x => x.FilePath == p), new UploadExistingRule(action, resumedSince));

        [TestCase(ExistingFileAction.Auto, UploadFileAction.SkipNewerInChannel)]
        [TestCase(ExistingFileAction.Overwrite, UploadFileAction.Replace)]
        [TestCase(ExistingFileAction.Skip, UploadFileAction.SkipExisting)]
        [TestCase(ExistingFileAction.SkipSameSize, UploadFileAction.SkipSameSize)]
        [TestCase(ExistingFileAction.Rename, UploadFileAction.KeepBoth)]
        public void AFileAlreadyInTheChannel(ExistingFileAction action, UploadFileAction expected)
        {
            Assert.That(Plan(action, 5, null, Indexed("/d/a.txt", 5, T0.AddDays(1))).Action, Is.EqualTo(expected));
            Assert.That(Plan(action, 5, null).Action, Is.EqualTo(UploadFileAction.New));
            Assert.That(Plan(action, 0, null, Indexed("/d/a.txt", 5, T0)).Action, Is.EqualTo(UploadFileAction.SkipEmpty));
        }

        [Test]
        public void KeepBothTakesTheFirstFreeNumber()
        {
            var plan = Plan(ExistingFileAction.Rename, 5, null, Indexed("/d/a.txt", 5, T0), Indexed("/d/a (2).txt", 5, T0));
            Assert.That((plan.Name, plan.TargetPath, plan.Existing), Is.EqualTo(("a (3).txt", "/d/a (3).txt", (BsonFileManagerModel?)null)));
        }

        [Test]
        public void AFolderWithThatNameIsNeverReplaced()
            => Assert.That(Plan(ExistingFileAction.Overwrite, 5, null, Indexed("/d/a.txt", 0, T0, isFile: false)).Action, Is.EqualTo(UploadFileAction.SkipExisting));

        [TestCase(ExistingFileAction.Overwrite)]
        [TestCase(ExistingFileAction.Rename)]
        public void AResumedTaskDoesNotSendAgainWhatItSent(ExistingFileAction action)
        {
            var started = T0.AddDays(2);
            var old = Indexed("/d/a.txt", 5, T0);
            Assert.That(Plan(action, 5, started, old).Action, Is.Not.EqualTo(UploadFileAction.SkipExisting));
            Assert.That(Plan(action, 5, started, Indexed("/d/a.txt", 5, started.AddMinutes(1))).Action, Is.EqualTo(UploadFileAction.SkipExisting));
            if (action == ExistingFileAction.Rename)
                Assert.That(Plan(action, 5, started, old, Indexed("/d/a (2).txt", 5, started.AddMinutes(1))).Action, Is.EqualTo(UploadFileAction.SkipExisting));
        }

        [Test]
        public void TheTaskRemembersTheOptionAfterARestart()
        {
            var record = TaskPersistenceMapper.ToPersistedTask(new InfoDownloadTaksModel { isUpload = true, ExistingFiles = ExistingFileAction.Rename });
            Assert.That(record.ExistingFiles, Is.EqualTo(ExistingFileAction.Rename));
        }

        [TestCase(ExistingFileAction.Rename, "a (2).txt")]
        [TestCase(ExistingFileAction.Skip, null)]
        public async Task TheUploadSendsAndIndexesTheChosenName(ExistingFileAction action, string? expected)
        {
            Write("a.txt", "hello");
            var index = new List<BsonFileManagerModel> { Indexed("/a.txt", 5, T0) };
            _db.On[nameof(IDbService.getDirectChildrenByFilePathPrefix)] = _ => Task.FromResult(index.ToList());
            _db.On[nameof(IDbService.getFileByPath)] = args => Task.FromResult(index.FirstOrDefault(x => x.FilePath == (string)args[1]!));
            _db.On[nameof(IDbService.getRootFolder)] = _ => Task.FromResult(new BsonFileManagerModel { Id = "root", FilterPath = "", FilterId = "", Name = "", HasChild = true });
            _db.On[nameof(IDbService.createEntry)] = args =>
            {
                index.Add((BsonFileManagerModel)args[1]!);
                return Task.FromResult(new List<BsonFileManagerModel>());
            };
            _telegram.On[nameof(ITelegramService.uploadFile)] = _ => Task.FromResult(new TL.Message { id = 99 });
            var task = new InfoDownloadTaksModel { tis = _tis, ExistingFiles = action, total = 1 };
            var files = new List<FsEntry> { new() { Name = "a.txt", FilterPath = "/", IsFile = true, Size = 5, DateModified = DateTime.Now } };
            task.files = files;

            await _files.UploadFileFromServer("1", "/", files, task);

            var sent = _telegram.Calls.Where(c => c.Name == nameof(ITelegramService.uploadFile)).Select(c => (string)c.Args[2]!).ToArray();
            Assert.That(sent, Is.EqualTo(expected == null ? Array.Empty<string>() : new[] { expected }));
            Assert.That(index.Skip(1).Select(x => (x.Name, x.FilePath)), Is.EqualTo(expected == null
                ? Array.Empty<(string, string)>()
                : new[] { (expected, "/" + expected) }));
            Assert.That(task.executed, Is.EqualTo(1));
        }
    }
}
