using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using TelegramDownloader.Controllers.Api.V1;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Api;
using TelegramDownloader.Models.Library;
using TelegramDownloader.Services.Library;
using TelegramDownloader.Services.WebAuth;
using Test.Library;

namespace Test
{
    /// <summary>Downloads to watch offline: who may download, and progress sent later.</summary>
    public class OfflineDownloadsTest
    {
        [Test]
        public void OnlyTheAdministratorAndUsersGivenThePermissionMayDownload()
        {
            Assert.That(CurrentUser.Admin.CanDownload, Is.True);
            Assert.That(CurrentUser.From(new WebUser { Name = "ana" }).CanDownload, Is.False, "nothing by default");
            var given = new WebUser { Name = "eva", Permissions = { CanDownload = true } };
            Assert.That(CurrentUser.From(given).CanDownload, Is.True);
            Assert.That(given.Clone().Permissions.CanDownload, Is.True);
            Assert.That(ApiUserPermissionsDto.From(given.Permissions).CanDownload, Is.True);
            Assert.That(CurrentUser.Nobody.CanDownload, Is.False);
        }

        private static MediaController Controller(CurrentUser user)
        {
            var http = new DefaultHttpContext();
            http.Items[CurrentUserHttpContextExtensions.ItemKey] = user;
            return new MediaController(null!, null!, NullLogger<MediaController>.Instance)
            {
                ControllerContext = new ControllerContext { HttpContext = http }
            };
        }

        [Test]
        public async Task AttachmentsAreRefusedWithoutThePermission()
        {
            var user = CurrentUser.From(new WebUser { Name = "ana" });

            var file = await Controller(user).Content("1", "f", disposition: "attachment");
            var message = await Controller(user).MessageContent("1", 5, disposition: "ATTACHMENT");

            Assert.That((file as ObjectResult)?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
            Assert.That((message as ObjectResult)?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
        }

        private static (LibraryService Library, FakeLibraryDb Db) Library()
        {
            var db = new FakeLibraryDb();
            db.Items["serie"] = new LibraryItem { Id = "serie", Title = "Serie", Kind = LibraryKind.Series };
            db.Files[LibraryFile.KeyOf(1, "e1")] = new LibraryFile { ChannelId = 1, FileId = "e1", FileName = "e1.mkv", ItemId = "serie", Season = 1, Episode = 1, Status = LibraryFileStatus.Matched };
            var source = new FakeProviderSource();
            var scan = new LibraryScanService(db, source, NullLogger<LibraryScanService>.Instance);
            return (new LibraryService(db, scan, source, null!, NullLogger<LibraryService>.Instance), db);
        }

        [Test]
        public async Task ProgressSavedOfflineKeepsTheTimeItWasPlayed()
        {
            var (library, db) = Library();
            var monday = DateTime.UtcNow.AddDays(-3);

            var state = await library.UpdateWatchAsync(1, "e1", new LibraryWatchUpdateRequest { PositionMs = 600_000, DurationMs = 3_000_000, PlayedAt = monday });

            Assert.That(state!.LastPlayedAt, Is.EqualTo(monday));
            Assert.That(state.FirstPlayedAt, Is.EqualTo(monday));
            Assert.That(db.Watch.Values.Single().PositionMs, Is.EqualTo(600_000));
        }

        [Test]
        public async Task OlderProgressNeverOverwritesANewerOne()
        {
            var (library, db) = Library();
            await library.UpdateWatchAsync(1, "e1", new LibraryWatchUpdateRequest { PositionMs = 900_000, DurationMs = 3_000_000 });

            // Watched offline days ago, sent now: the newer position stays.
            var stale = await library.UpdateWatchAsync(1, "e1", new LibraryWatchUpdateRequest { PositionMs = 100_000, DurationMs = 3_000_000, PlayedAt = DateTime.UtcNow.AddDays(-2) });
            Assert.That(stale!.PositionMs, Is.EqualTo(900_000));
            Assert.That(stale.Completed, Is.False);

            // Finished offline: it still counts as watched.
            var finished = await library.UpdateWatchAsync(1, "e1", new LibraryWatchUpdateRequest { PositionMs = 3_000_000, DurationMs = 3_000_000, Completed = true, PlayedAt = DateTime.UtcNow.AddDays(-1) });
            Assert.That(finished!.Completed, Is.True);
            Assert.That(finished.PlayCount, Is.EqualTo(1));
            Assert.That(db.Watch.Values.Single().PositionMs, Is.EqualTo(900_000));
        }

        [Test]
        public void ATimeFromTheFutureIsNow()
        {
            var now = new DateTime(2026, 12, 11, 20, 0, 0, DateTimeKind.Utc);
            Assert.That(LibraryService.PlayedAtOf(null, now), Is.EqualTo(now));
            Assert.That(LibraryService.PlayedAtOf(now.AddHours(5), now), Is.EqualTo(now));
            Assert.That(LibraryService.PlayedAtOf(new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Unspecified), now).Kind, Is.EqualTo(DateTimeKind.Utc));
        }
    }
}
