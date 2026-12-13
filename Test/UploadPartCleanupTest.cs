using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using TelegramDownloader.Controllers.Api.V1;
using TelegramDownloader.Data;
using TelegramDownloader.Data.db;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Persistence;
using TelegramDownloader.Services;
using TelegramDownloader.Services.Transfers;

namespace Test
{
    /// <summary>
    /// Parts of a split file that an upload sent and then abandoned are
    /// deleted from the channel; the ones a file uses are kept.
    /// </summary>
    public class UploadPartCleanupTest
    {
        /// <summary>Records what the task model and the endpoints ask to delete.</summary>
        private sealed class RecordingCleaner : IUploadPartCleaner
        {
            public readonly List<(string Channel, List<int> Ids, string Reason)> Calls = new();

            public Task<int> DeleteUnusedAsync(string channelId, IEnumerable<int> messageIds, string reason)
            {
                var ids = messageIds.ToList();
                lock (Calls)
                    Calls.Add((channelId, ids, reason));
                return Task.FromResult(ids.Count);
            }
        }

        /// <summary>Channel index: the message ids some file uses; also the persisted tasks.</summary>
        public class FakeDb : DispatchProxy
        {
            public HashSet<int> Indexed = new();
            public List<PersistedTaskModel> Tasks = new();
            public bool Fail;

            protected override object? Invoke(MethodInfo? method, object?[]? args)
            {
                args ??= Array.Empty<object?>();
                switch (method!.Name)
                {
                    case nameof(IDbService.existItemByTelegramId):
                        if (Fail) return Task.FromException<bool>(new InvalidOperationException("db down"));
                        return Task.FromResult(Indexed.Contains((int)args[1]!));
                    case nameof(IDbService.GetTaskByInternalId):
                        return Task.FromResult(Tasks.FirstOrDefault(t => t.InternalId == (string)args[0]!));
                    case nameof(IDbService.GetAllPendingTasks):
                        return Task.FromResult(Tasks.ToList());
                    case nameof(IDbService.DeleteTask):
                        Tasks.RemoveAll(t => t.InternalId == (string)args[0]!);
                        return Task.CompletedTask;
                    case nameof(IDbService.ClearAllTasks):
                        Tasks.Clear();
                        return Task.CompletedTask;
                }
                throw new NotSupportedException(method.Name);
            }
        }

        /// <summary>Channel: what was deleted, and which messages still exist.</summary>
        public class FakeTelegram : DispatchProxy
        {
            public readonly List<(string Chat, List<int> Ids)> Deleted = new();
            public HashSet<int> Existing = new();

            protected override object? Invoke(MethodInfo? method, object?[]? args)
            {
                args ??= Array.Empty<object?>();
                switch (method!.Name)
                {
                    case nameof(ITelegramService.deleteFiles):
                        Deleted.Add(((string)args[0]!, ((IReadOnlyList<int>)args[1]!).ToList()));
                        return Task.CompletedTask;
                    case nameof(ITelegramService.getMessageFile):
                        return Task.FromResult(Existing.Contains((int)args[1]!) ? new TL.Message { id = (int)args[1]! } : null);
                }
                throw new NotSupportedException(method.Name);
            }
        }

        private static (IDbService Db, FakeDb FakeDb) Db()
        {
            var proxy = DispatchProxy.Create<IDbService, FakeDb>();
            return (proxy, (FakeDb)(object)proxy);
        }

        private static (ITelegramService Telegram, FakeTelegram FakeTelegram) Telegram()
        {
            var proxy = DispatchProxy.Create<ITelegramService, FakeTelegram>();
            return (proxy, (FakeTelegram)(object)proxy);
        }

        private static PersistedUploadProgress Progress(string path, params int[] ids) => new()
        {
            FilePath = path,
            Mode = UploadedPartMode.Memory,
            ChunkSize = 400,
            Parts = ids.Select((id, i) => new PersistedUploadedPart { Index = i, MessageId = id }).ToList()
        };

        private static InfoDownloadTaksModel NewTask(RecordingCleaner cleaner) => new()
        {
            isUpload = true,
            channelId = "100",
            toPath = "/",
            PartCleaner = cleaner,
            tis = new TransactionInfoService(NullLogger<IFileService>.Instance)
        };

        private static async Task Until(Func<bool> condition)
        {
            for (int i = 0; i < 100 && !condition(); i++)
                await System.Threading.Tasks.Task.Delay(20);
        }

        [Test]
        public async Task OnlyMessagesNoFileUsesAreDeleted()
        {
            var (db, fakeDb) = Db();
            var (telegram, fakeTelegram) = Telegram();
            fakeDb.Indexed.Add(12);
            var cleaner = new UploadPartCleaner(db, telegram, NullLogger<UploadPartCleaner>.Instance);

            int deleted = await cleaner.DeleteUnusedAsync("100", new[] { 11, 12, 13, 11, 0 }, "test");

            Assert.That(deleted, Is.EqualTo(2));
            Assert.That(fakeTelegram.Deleted.Single(), Is.EqualTo(("100", new List<int> { 11, 13 })));
        }

        [Test]
        public async Task NothingToDeleteNeverCallsTelegramAndFailuresAreSwallowed()
        {
            var (db, fakeDb) = Db();
            var (telegram, fakeTelegram) = Telegram();
            var cleaner = new UploadPartCleaner(db, telegram, NullLogger<UploadPartCleaner>.Instance);

            fakeDb.Indexed.UnionWith(new[] { 1, 2 });
            Assert.That(await cleaner.DeleteUnusedAsync("100", new[] { 1, 2 }, "test"), Is.EqualTo(0));
            Assert.That(await cleaner.DeleteUnusedAsync("100", Array.Empty<int>(), "test"), Is.EqualTo(0));
            Assert.That(await cleaner.DeleteUnusedAsync(null!, new[] { 3 }, "test"), Is.EqualTo(0));
            Assert.That(fakeTelegram.Deleted, Is.Empty);

            // Without the index it cannot tell an orphan apart: it keeps everything.
            fakeDb.Fail = true;
            Assert.That(await cleaner.DeleteUnusedAsync("100", new[] { 3 }, "test"), Is.EqualTo(0));
            Assert.That(fakeTelegram.Deleted, Is.Empty);
        }

        [Test]
        public async Task CancelingAQueuedTaskDeletesThePartsItSent()
        {
            var cleaner = new RecordingCleaner();
            var idt = NewTask(cleaner);
            idt.RestoreUploadInProgress(Progress("/big.mkv", 21, 22));

            idt.cancelTask();
            await Until(() => cleaner.Calls.Count > 0);

            Assert.That(cleaner.Calls.Single().Channel, Is.EqualTo("100"));
            Assert.That(cleaner.Calls.Single().Ids, Is.EqualTo(new[] { 21, 22 }));
            Assert.That(idt.GetUploadInProgress(), Is.Null);

            idt.cancelTask(); // a second cancel has nothing left to delete
            await System.Threading.Tasks.Task.Delay(50);
            Assert.That(cleaner.Calls, Has.Count.EqualTo(1));
        }

        [Test]
        public async Task CancelingARunningTaskWaitsForTheRunToEnd()
        {
            var cleaner = new RecordingCleaner();
            var idt = NewTask(cleaner);
            var run = new TaskCompletionSource();
            idt.callbacks = new Callbacks { callback = () => run.Task };
            idt.RetryCallback();
            idt.RestoreUploadInProgress(Progress("/big.mkv", 31));

            idt.cancelTask();
            await System.Threading.Tasks.Task.Delay(100);
            Assert.That(cleaner.Calls, Is.Empty, "a part may still be on its way");

            run.SetResult();
            await Until(() => cleaner.Calls.Count > 0);
            Assert.That(cleaner.Calls.Single().Ids, Is.EqualTo(new[] { 31 }));
        }

        [Test]
        public async Task AFailedRunKeepsThePartsForTheResume()
        {
            var cleaner = new RecordingCleaner();
            var idt = NewTask(cleaner);
            idt.callbacks = new Callbacks { callback = () => System.Threading.Tasks.Task.FromException(new IOException("network")) };
            idt.RestoreUploadInProgress(Progress("/big.mkv", 41));

            idt.RetryCallback();
            await Until(() => idt.state == StateTask.Error);
            await System.Threading.Tasks.Task.Delay(50);

            Assert.That(cleaner.Calls, Is.Empty);
            Assert.That(idt.GetUploadInProgress()!.Parts.Single().MessageId, Is.EqualTo(41));
        }

        [Test]
        public async Task PartsOfAFileThatChangedAreDeletedWhenItIsSentAgain()
        {
            var cleaner = new RecordingCleaner();
            var idt = NewTask(cleaner);
            var file = new FileInfo(Path.GetTempFileName());
            try
            {
                File.WriteAllBytes(file.FullName, new byte[1000]);
                file.Refresh();
                await idt.RecordUploadedPartAsync(file, UploadedPartMode.Memory, 400, 0, 51);
                await idt.RecordUploadedPartAsync(file, UploadedPartMode.Memory, 400, 1, 52);
                Assert.That(cleaner.Calls, Is.Empty, "same file: the parts are reused");

                File.AppendAllText(file.FullName, "changed");
                file.Refresh();
                await idt.RecordUploadedPartAsync(file, UploadedPartMode.Memory, 400, 0, 61);
                await Until(() => cleaner.Calls.Count > 0);

                Assert.That(cleaner.Calls.Single().Ids, Is.EqualTo(new[] { 51, 52 }));
                Assert.That(idt.GetUploadInProgress()!.Parts.Single().MessageId, Is.EqualTo(61));
            }
            finally
            {
                File.Delete(file.FullName);
            }
        }

        private static Task<PersistedUploadProgress> Validate(ITelegramService telegram, RecordingCleaner cleaner, PersistedTaskModel task)
        {
            var coordinator = new TaskResumeCoordinator(null!, null!, null!, telegram, NullLogger<TaskResumeCoordinator>.Instance, cleaner);
            var method = typeof(TaskResumeCoordinator).GetMethod("ValidateUploadedPartsAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
            return (Task<PersistedUploadProgress>)method.Invoke(coordinator, new object[] { task })!;
        }

        [Test]
        public async Task ResumeDeletesThePartsItCannotReuse()
        {
            var (telegram, fakeTelegram) = Telegram();
            var file = new FileInfo(Path.GetTempFileName());
            try
            {
                File.WriteAllBytes(file.FullName, new byte[1000]);
                file.Refresh();
                PersistedUploadProgress progress = new()
                {
                    FilePath = file.FullName,
                    FileSize = file.Length,
                    LastWriteTicksUtc = file.LastWriteTimeUtc.Ticks,
                    Mode = UploadedPartMode.Memory,
                    ChunkSize = 400,
                    Parts = { new() { Index = 0, MessageId = 71 }, new() { Index = 1, MessageId = 72 } }
                };
                var task = new PersistedTaskModel { InternalId = "t", ChannelId = "100", CurrentFile = progress };

                // Both parts are there: reused, nothing deleted.
                fakeTelegram.Existing.UnionWith(new[] { 71, 72 });
                var cleaner = new RecordingCleaner();
                Assert.That(await Validate(telegram, cleaner, task), Is.Not.Null);
                Assert.That(cleaner.Calls, Is.Empty);

                // One part is gone: the file is sent again and the other one goes.
                fakeTelegram.Existing.Remove(72);
                Assert.That(await Validate(telegram, cleaner, task), Is.Null);
                Assert.That(cleaner.Calls.Single().Ids, Is.EqualTo(new[] { 71, 72 }));

                // The file changed: same.
                fakeTelegram.Existing.Add(72);
                File.AppendAllText(file.FullName, "changed");
                cleaner = new RecordingCleaner();
                Assert.That(await Validate(telegram, cleaner, task), Is.Null);
                Assert.That(cleaner.Calls.Single().Reason, Does.Contain("changed"));
            }
            finally
            {
                File.Delete(file.FullName);
            }
        }

        private static TransfersController Controller(IDbService db, TransactionInfoService tis, RecordingCleaner cleaner) =>
            new(tis, null!, db, null!, null!, NullLogger<TransfersController>.Instance, cleaner);

        [Test]
        public async Task DeletingASavedTaskDeletesItsParts()
        {
            var (db, fakeDb) = Db();
            var tis = new TransactionInfoService(NullLogger<IFileService>.Instance);
            var cleaner = new RecordingCleaner();
            fakeDb.Tasks.Add(new PersistedTaskModel { InternalId = "a", ChannelId = "100", CurrentFile = Progress("/a", 81, 82) });
            fakeDb.Tasks.Add(new PersistedTaskModel { InternalId = "b", ChannelId = "200", CurrentFile = Progress("/b", 91) });
            fakeDb.Tasks.Add(new PersistedTaskModel { InternalId = "c", ChannelId = "300" });

            await Controller(db, tis, cleaner).DeletePersisted("a");
            Assert.That(cleaner.Calls.Single(), Is.EqualTo(("100", new List<int> { 81, 82 }, "the task was deleted")).Using<(string, List<int>, string)>(
                (x, y) => x.Item1 == y.Item1 && x.Item2.SequenceEqual(y.Item2) && x.Item3 == y.Item3));
            Assert.That(fakeDb.Tasks.Select(t => t.InternalId), Is.EqualTo(new[] { "b", "c" }));

            await Controller(db, tis, cleaner).ClearPersisted();
            Assert.That(cleaner.Calls.Select(c => c.Channel), Is.EqualTo(new[] { "100", "200" }));
            Assert.That(fakeDb.Tasks, Is.Empty);
        }

        [Test]
        public async Task ATaskStillLoadedKeepsItsPartsWhenItsRecordIsDeleted()
        {
            var (db, fakeDb) = Db();
            var tis = new TransactionInfoService(NullLogger<IFileService>.Instance);
            var live = new InfoDownloadTaksModel { _internalId = "live", channelId = "100", state = StateTask.Error, tis = tis };
            tis.addToInfoDownloadTaskList(live);
            var cleaner = new RecordingCleaner();
            fakeDb.Tasks.Add(new PersistedTaskModel { InternalId = "live", ChannelId = "100", CurrentFile = Progress("/a", 81) });

            await Controller(db, tis, cleaner).DeletePersisted("live");

            Assert.That(cleaner.Calls, Is.Empty, "it can still be retried; canceling it deletes them");
        }
    }
}
