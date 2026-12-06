using Microsoft.Extensions.Logging.Abstractions;
using TelegramDownloader.Data;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Api;
using TelegramDownloader.Services;
using TelegramDownloader.Services.Api;
using TelegramDownloader.Services.Transfers;

namespace Test
{
    /// <summary>Current speed, time left, connections and the files a folder upload still has to send.</summary>
    public class TransferLiveInfoTest
    {
        private const int MB = 1024 * 1024;

        private static TransactionInfoService NewService() => new(NullLogger<IFileService>.Instance);

        [Test]
        public void RateIsTheSpeedOfTheLastSecondsNotTheAverage()
        {
            long now = 0;
            var meter = new TransferRateMeter(() => now);
            // 10 s at 1 MB/s (a part every 250 ms)...
            for (int i = 0; i < 40; i++)
            {
                meter.Add(MB / 4);
                now += 250;
            }
            Assert.That(meter.BytesPerSecond, Is.EqualTo(MB).Within(MB / 5));
            // ...then 5 s at 4 MB/s: the speed is the new one, not the average.
            for (int i = 0; i < 20; i++)
            {
                meter.Add(MB);
                now += 250;
            }
            Assert.That(meter.BytesPerSecond, Is.EqualTo(4L * MB).Within(MB));
        }

        [Test]
        public void RateDropsToZeroWhenNothingMoves()
        {
            long now = 0;
            var meter = new TransferRateMeter(() => now);
            meter.Add(10L * MB);
            now += 6000;
            Assert.That(meter.BytesPerSecond, Is.Zero);
        }

        [Test]
        public void YoungTransferIsNotUnderestimated()
        {
            long now = 0;
            var meter = new TransferRateMeter(() => now);
            meter.Add(MB);
            now += 1000;
            meter.Add(MB);
            // 2 MB in 1 s of life: 2 MB/s, not 2 MB over the 5 s window.
            Assert.That(meter.BytesPerSecond, Is.EqualTo(2L * MB).Within(MB / 10));
        }

        [Test]
        public void ResetForgetsThePreviousRun()
        {
            long now = 0;
            var meter = new TransferRateMeter(() => now);
            meter.Add(5L * MB);
            meter.Reset();
            Assert.That(meter.BytesPerSecond, Is.Zero);
        }

        [Test]
        public void RunningDownloadReportsSpeedTimeLeftAndConnections()
        {
            var tis = NewService();
            var dm = new DownloadModel { tis = tis, name = "film.mkv", _size = 100L * MB, state = StateTask.Working };
            tis.addToDownloadList(dm);
            dm.Connections = TransferConnectionInfo.Multi(4);
            dm.ProgressCallback(10L * MB, dm._size);

            var dto = TransferDto.FromDownload(dm);
            Assert.That(dto.BytesPerSecond, Is.GreaterThan(0));
            Assert.That(dto.SecondsLeft, Is.Not.Null.And.GreaterThan(0));
            Assert.That(dto.Connections, Is.EqualTo(4));
            Assert.That(dto.ConnectionsReason, Is.EqualTo(TransferConnectionReasons.Multi));
        }

        [Test]
        public void ParallelPartsCountForTheSpeedBeforeTheyAreContiguous()
        {
            var tis = NewService();
            var dm = new DownloadModel { tis = tis, name = "film.mkv", _size = 100L * MB, state = StateTask.Working };
            // Parts far from the start: nothing confirmed yet, but data is moving.
            dm.ReportParallelProgress(0, 4 * MB, dm._size);
            Assert.That(dm._transmitted, Is.Zero);
            Assert.That(dm.Rate.BytesPerSecond, Is.GreaterThan(0));
        }

        [Test]
        public void QueuedDownloadHasNoSpeed()
        {
            var tis = NewService();
            var dm = new DownloadModel { tis = tis, name = "a.bin", _size = 10L * MB, state = StateTask.Working };
            dm.ProgressCallback(MB, dm._size);
            var dto = TransferDto.FromDownload(dm, isQueued: true);
            Assert.That(dto.BytesPerSecond, Is.Zero);
            Assert.That(dto.SecondsLeft, Is.Null);
        }

        [Test]
        public void SingleConnectionReasonReachesTheUpload()
        {
            var um = new UploadModel { tis = NewService(), name = "b.bin", _size = 10L * MB, state = StateTask.Working };
            um.Connections = TransferConnectionInfo.Single(TransferConnectionReasons.TooSmall);
            var dto = TransferDto.FromUpload(um);
            Assert.That(dto.Connections, Is.EqualTo(1));
            Assert.That(dto.ConnectionsReason, Is.EqualTo(TransferConnectionReasons.TooSmall));
        }

        private static InfoDownloadTaksModel RunningFolderUpload(TransactionInfoService tis)
        {
            var task = new InfoDownloadTaksModel
            {
                tis = tis,
                isUpload = true,
                channelId = "123",
                toPath = "/backup/",
                total = 5,
                totalSize = 50L * MB,
                state = StateTask.Working
            };
            tis.addToInfoDownloadTaskList(task);
            return task;
        }

        [Test]
        public void PlannedFilesAreListedAsQueuedUploadsUntilTheyStart()
        {
            var tis = NewService();
            var task = RunningFolderUpload(tis);
            task.SetPlannedUploads(new[]
            {
                new PlannedUpload("/docs/a.pdf", "/backup/a.pdf", "a.pdf", 10L * MB),
                new PlannedUpload("/docs/b.pdf", "/backup/b.pdf", "b.pdf", 20L * MB),
                new PlannedUpload("/docs/c.pdf", "/backup/c.pdf", "c.pdf", 5L * MB)
            });

            var snapshot = TransferSnapshotBuilder.BuildSnapshot(tis);
            Assert.That(snapshot.QueuedUploads.Select(u => u.Name), Is.EqualTo(new[] { "a.pdf", "b.pdf", "c.pdf" }));
            Assert.That(snapshot.QueuedUploads.All(u => u.TaskId == task._internalId && u.State == "Pending"), Is.True);
            Assert.That(snapshot.Summary.QueuedUploads, Is.EqualTo(3));
            var taskDto = snapshot.Tasks.Single();
            Assert.That(taskDto.PendingItems, Is.EqualTo(3));
            Assert.That(taskDto.PendingBytes, Is.EqualTo(35L * MB));

            // a.pdf starts: it is no longer waiting.
            task.TakePlannedUpload("/docs/a.pdf");
            snapshot = TransferSnapshotBuilder.BuildSnapshot(tis);
            Assert.That(snapshot.QueuedUploads.Select(u => u.Name), Is.EqualTo(new[] { "b.pdf", "c.pdf" }));
            Assert.That(snapshot.Tasks.Single().PendingItems, Is.EqualTo(2));
        }

        [Test]
        public void PlannedFilesAreGoneWhenTheTaskIsCanceled()
        {
            var tis = NewService();
            var task = RunningFolderUpload(tis);
            task.SetPlannedUploads(new[] { new PlannedUpload("/x/a", "/backup/a", "a", MB) });
            task.cancelTask();
            Assert.That(TransferSnapshotBuilder.BuildSnapshot(tis).QueuedUploads, Is.Empty);
        }

        [Test]
        public void TaskProgressAndTimeLeftFollowTheFileBeingSent()
        {
            var tis = NewService();
            var task = RunningFolderUpload(tis);
            task.AddOne(10L * MB); // a first file done
            var um = new UploadModel { tis = tis, name = "big.iso", _size = 40L * MB, state = StateTask.Working };
            task.addUpload(um);
            um.ProgressCallback(8L * MB, um._size);

            var dto = TransferDto.FromBatch(task);
            Assert.That(dto.Transmitted, Is.EqualTo(18L * MB), "done files plus what the current file already sent");
            Assert.That(dto.BytesPerSecond, Is.GreaterThan(0));
            Assert.That(dto.SecondsLeft, Is.Not.Null);
        }

        [Test]
        public void ReadsTheWaitsTelegramImposesFromTheWTelegramLog()
        {
            Assert.That(TelegramThrottleMonitor.Parse("             → RpcError 420 FLOOD_PREMIUM_WAIT_5       #1A2B"), Is.EqualTo(("FLOOD_PREMIUM_WAIT_5", 5)));
            Assert.That(TelegramThrottleMonitor.Parse("             → RpcError 420 FLOOD_WAIT_12              #0001"), Is.EqualTo(("FLOOD_WAIT_12", 12)));
            Assert.That(TelegramThrottleMonitor.Parse("             → RpcError 400 FILE_REFERENCE_EXPIRED     #0002"), Is.Null);
            Assert.That(TelegramThrottleMonitor.Parse("Connected to DC4"), Is.Null);
        }

        [Test]
        public void CountsEveryWait()
        {
            long waits = TelegramThrottleMonitor.Waits;
            long seconds = TelegramThrottleMonitor.WaitSeconds;
            TelegramThrottleMonitor.Observe(4, "→ RpcError 420 FLOOD_PREMIUM_WAIT_3 #1");
            TelegramThrottleMonitor.Observe(4, "→ RpcError 420 FLOOD_PREMIUM_WAIT_2 #2");
            TelegramThrottleMonitor.Observe(4, "→ RpcError 400 BAD #3");
            Assert.That(TelegramThrottleMonitor.Waits - waits, Is.EqualTo(2));
            Assert.That(TelegramThrottleMonitor.WaitSeconds - seconds, Is.EqualTo(5));
        }
    }
}
