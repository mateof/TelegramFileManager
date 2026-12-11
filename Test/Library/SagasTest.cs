using Microsoft.Extensions.Logging.Abstractions;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Library;
using TelegramDownloader.Services.Library;

namespace Test.Library
{
    /// <summary>The sagas of the library: TMDB collections with movies in it, for what the user may see.</summary>
    public class SagasTest
    {
        [Test]
        public async Task SagasGroupTheirMoviesAndFollowTheAgeLimit()
        {
            var db = new FakeLibraryDb();
            var shrek = new LibraryCollectionRef { Id = "2150", Name = "Shrek", PosterUrl = "https://image.tmdb.org/t/p/original/s.jpg" };
            var alien = new LibraryCollectionRef { Id = "8091", Name = "Alien" };
            db.Items["s1"] = new LibraryItem { Id = "s1", Title = "Shrek", Year = 2001, Collection = shrek, Certifications = { ["ES"] = "A" } };
            db.Items["s2"] = new LibraryItem { Id = "s2", Title = "Shrek 2", Year = 2004, Collection = shrek, Certifications = { ["ES"] = "A" } };
            db.Items["a1"] = new LibraryItem { Id = "a1", Title = "Alien", Year = 1979, Collection = alien, Certifications = { ["ES"] = "18" } };
            db.Items["x"] = new LibraryItem { Id = "x", Title = "Suelta", Year = 2020 };

            var source = new FakeProviderSource();
            var scan = new LibraryScanService(db, source, NullLogger<LibraryScanService>.Instance);
            LibraryService As(string profile, int? maxAge = null) => new(db, scan, source, null!, NullLogger<LibraryService>.Instance, new FixedLibraryProfile(profile, maxAge));

            var all = await As(WebUser.AdminId).SagasAsync("http://x", includeHidden: true);
            Assert.That(all.Select(s => (s.Name, s.Owned)), Is.EqualTo(new[] { ("Alien", 1), ("Shrek", 2) }));
            var shrekSaga = all.Single(s => s.Id == "2150");
            Assert.Multiple(() =>
            {
                Assert.That(shrekSaga.FirstYear, Is.EqualTo(2001));
                Assert.That(shrekSaga.LastYear, Is.EqualTo(2004));
                Assert.That(shrekSaga.PosterUrl, Is.Not.Null);
            });

            var kid = await As("kid", maxAge: 12).SagasAsync("http://x", includeHidden: false);
            Assert.That(kid.Select(s => s.Name), Is.EqualTo(new[] { "Shrek" }), "Alien is above its age");
        }
    }
}
