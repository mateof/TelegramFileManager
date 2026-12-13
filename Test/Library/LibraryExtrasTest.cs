using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using TelegramDownloader.Models;
using TelegramDownloader.Models.Api;
using TelegramDownloader.Models.Library;
using TelegramDownloader.Services.Library;

namespace Test.Library
{
    /// <summary>Cast and crew, trailers, sagas, recommendations, age ratings, missing and next episodes.</summary>
    public class LibraryExtrasTest
    {
        private sealed class CannedHandler : HttpMessageHandler
        {
            public List<string> Requests { get; } = new();
            public Func<string, string?> Respond { get; set; } = _ => null;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var url = request.RequestUri!.ToString();
                Requests.Add(url);
                var json = Respond(url);
                return Task.FromResult(json == null
                    ? new HttpResponseMessage(HttpStatusCode.NotFound)
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") });
            }
        }

        private GeneralConfig _previous = null!;

        [SetUp]
        public void SetUp()
        {
            _previous = GeneralConfigStatic.config;
            GeneralConfigStatic.config = new GeneralConfig { LibraryEnabled = true, LibraryLanguage = "es-ES" };
        }

        [TearDown]
        public void TearDown() => GeneralConfigStatic.config = _previous;

        private const string MovieJson = """
        {"id":603,"title":"Matrix","release_date":"1999-03-30","overview":"Neo...","runtime":136,
         "belongs_to_collection":{"id":2344,"name":"Matrix: Colección","poster_path":"/c.jpg","backdrop_path":"/cb.jpg"},
         "external_ids":{"imdb_id":"tt0133093"},
         "credits":{
           "cast":[{"id":2,"name":"Carrie-Anne Moss","character":"Trinity","order":1,"profile_path":"/moss.jpg"},
                   {"id":1,"name":"Keanu Reeves","character":"Neo","order":0,"profile_path":"/keanu.jpg"}],
           "crew":[{"id":9,"name":"Lana Wachowski","job":"Director","department":"Directing"},
                   {"id":9,"name":"Lana Wachowski","job":"Writer","department":"Writing"},
                   {"id":10,"name":"Lilly Wachowski","job":"Director","department":"Directing"},
                   {"id":11,"name":"Someone","job":"Editor","department":"Editing"}]},
         "videos":{"results":[
           {"key":"es1","site":"YouTube","type":"Trailer","iso_639_1":"es","iso_3166_1":"ES","official":true,"name":"Tráiler"},
           {"key":"en1","site":"YouTube","type":"Trailer","iso_639_1":"en","iso_3166_1":"US","official":true},
           {"key":"clip","site":"YouTube","type":"Clip","iso_639_1":"en"},
           {"key":"dm","site":"Dailymotion","type":"Trailer","iso_639_1":"en"}]},
         "release_dates":{"results":[
           {"iso_3166_1":"ES","release_dates":[{"certification":"","type":1},{"certification":"18","type":3}]},
           {"iso_3166_1":"US","release_dates":[{"certification":"R","type":3}]},
           {"iso_3166_1":"FR","release_dates":[{"certification":"","type":3}]}]},
         "recommendations":{"results":[{"id":604},{"id":605}]}}
        """;

        [Test]
        public async Task TmdbBringsTheExtrasOfAMovieInTheSameRequest()
        {
            var handler = new CannedHandler { Respond = url => url.Contains("/movie/603") ? MovieJson : null };
            var tmdb = new TmdbProvider(new HttpClient(handler), "key", "es-ES", NullLogger.Instance);

            var item = await tmdb.GetItemAsync(LibraryKind.Movie, "603", CancellationToken.None);

            Assert.That(handler.Requests, Has.Count.EqualTo(1));
            Assert.That(handler.Requests[0], Does.Contain("append_to_response=external_ids%2Ccredits%2Cvideos%2Crelease_dates%2Crecommendations")
                .And.Contain("include_video_language=es%2Cgl%2Cen%2Cnull"));
            Assert.Multiple(() =>
            {
                var cast = item!.Credits.Where(c => c.Role == LibraryCreditRole.Actor).ToList();
                Assert.That(cast.Select(c => c.Name), Is.EqualTo(new[] { "Keanu Reeves", "Carrie-Anne Moss" }), "billing order");
                Assert.That(cast[0].Character, Is.EqualTo("Neo"));
                Assert.That(cast[0].ProfileUrl, Is.EqualTo(TmdbProvider.ImageBase + "/keanu.jpg"));
                Assert.That(item.Credits.Where(c => c.Role == LibraryCreditRole.Director).Select(c => c.Name), Is.EqualTo(new[] { "Lana Wachowski", "Lilly Wachowski" }));
                var writer = item.Credits.Single(c => c.Role == LibraryCreditRole.Writer);
                Assert.That((writer.PersonId, writer.Job), Is.EqualTo(("9", "Writer")));
                Assert.That(item.Credits.Any(c => c.Name == "Someone"), Is.False, "only directors and writers of the crew");

                Assert.That(item.Videos.Select(v => v.Key), Is.EqualTo(new[] { "es1", "en1" }), "trailers and teasers of YouTube and Vimeo");
                Assert.That((item.Videos[0].Language, item.Videos[0].Official), Is.EqualTo(("es", true)));

                Assert.That(item.Certifications, Is.EqualTo(new Dictionary<string, string> { ["ES"] = "18", ["US"] = "R" }));
                Assert.That(item.Recommendations, Is.EqualTo(new[] { "604", "605" }));
                Assert.That(item.Collection!.Id, Is.EqualTo("2344"));
                Assert.That(item.Collection.Name, Is.EqualTo("Matrix: Colección"));
                Assert.That(item.ExtrasVersion, Is.EqualTo(LibraryExtras.Version));
            });
        }

        [Test]
        public async Task TmdbBringsTheCastOfEverySeasonAndTheCreatorsOfASeries()
        {
            const string json = """
            {"id":1396,"name":"Breaking Bad","first_air_date":"2008-01-20","overview":"...",
             "created_by":[{"id":66633,"name":"Vince Gilligan","profile_path":"/vg.jpg"}],
             "aggregate_credits":{"cast":[
               {"id":17419,"name":"Bryan Cranston","order":0,"total_episode_count":62,
                "roles":[{"character":"Walter White","episode_count":62},{"character":"Heisenberg","episode_count":5}]}]},
             "content_ratings":{"results":[{"iso_3166_1":"ES","rating":"16"},{"iso_3166_1":"US","rating":"TV-MA"}]}}
            """;
            var handler = new CannedHandler { Respond = url => url.Contains("/tv/1396") ? json : null };
            var tmdb = new TmdbProvider(new HttpClient(handler), "key", "es-ES", NullLogger.Instance);

            var item = await tmdb.GetItemAsync(LibraryKind.Series, "1396", CancellationToken.None);

            Assert.That(handler.Requests[0], Does.Contain("aggregate_credits").And.Contain("content_ratings"));
            var actor = item!.Credits.Single(c => c.Role == LibraryCreditRole.Actor);
            Assert.That((actor.Character, actor.EpisodeCount), Is.EqualTo(("Walter White / Heisenberg", (int?)62)));
            Assert.That(item.Credits.Single(c => c.Role == LibraryCreditRole.Creator).Name, Is.EqualTo("Vince Gilligan"));
            Assert.That(item.Certifications["ES"], Is.EqualTo("16"));
            Assert.That(item.Collection, Is.Null);
        }

        [Test]
        public async Task APersonWithoutASpanishBiographyGetsTheEnglishOne()
        {
            var handler = new CannedHandler
            {
                Respond = url => !url.Contains("/person/1") ? null
                    : url.Contains("language=en-US")
                        ? """{"id":1,"name":"Keanu Reeves","biography":"Keanu Charles Reeves is..."}"""
                        : """{"id":1,"name":"Keanu Reeves","biography":"","birthday":"1964-09-02","place_of_birth":"Beirut, Lebanon","known_for_department":"Acting","profile_path":"/k.jpg"}"""
            };
            var tmdb = new TmdbProvider(new HttpClient(handler), "key", "es-ES", NullLogger.Instance);

            var person = await tmdb.GetPersonAsync("1", CancellationToken.None);

            Assert.That(person!.Biography, Is.EqualTo("Keanu Charles Reeves is..."));
            Assert.That(person.Birthday, Is.EqualTo(new DateTime(1964, 9, 2)));
            Assert.That(person.PlaceOfBirth, Is.EqualTo("Beirut, Lebanon"));
        }

        [Test]
        public async Task TheMoviesOfACollectionAreInReleaseOrder()
        {
            var handler = new CannedHandler
            {
                Respond = url => url.Contains("/collection/2344")
                    ? """{"id":2344,"name":"Matrix","parts":[{"id":624860,"title":"Resurrections"},{"id":604,"title":"Reloaded","release_date":"2003-05-15"},{"id":603,"title":"Matrix","release_date":"1999-03-30"}]}"""
                    : null
            };
            var tmdb = new TmdbProvider(new HttpClient(handler), "key", "es-ES", NullLogger.Instance);

            var collection = await tmdb.GetCollectionAsync("2344", CancellationToken.None);

            Assert.That(collection!.Parts.Select(p => p.Id), Is.EqualTo(new[] { "603", "604", "624860" }), "the one without a date goes last");
        }

        [TestCase("es-ES", "18", "ES")]
        [TestCase("gl", "18", "ES")]
        [TestCase("en-GB", "R", "US")]
        [TestCase("ja-JP", "R", "US")]
        public void TheCertificationIsTheOneOfTheLibraryCountry(string language, string rating, string country)
        {
            var ratings = new Dictionary<string, string> { ["ES"] = "18", ["US"] = "R" };
            Assert.That(LibraryCertifications.Pick(ratings, language), Is.EqualTo(((string?)rating, (string?)country)));
        }

        [Test]
        public void MissingEpisodesAreTheAiredOnesWithoutAFile()
        {
            var past = DateTime.UtcNow.AddDays(-30);
            var known = Enumerable.Range(1, 6).Select(n => new LibraryEpisode { Season = 1, Number = n, Title = $"E{n}", AirDate = n <= 5 ? past : DateTime.UtcNow.AddDays(7) }).ToList();
            var files = new List<LibraryFile>
            {
                new() { Season = 1, Episode = 1 },
                // "S01E02-E03": one file, two episodes
                new() { Season = 1, Episode = 2, Parsed = new ParsedName { Episode = 2, EpisodeEnd = 3 } }
            };
            var season = new ApiLibrarySeasonDto { Number = 1 };

            LibraryService.AddMissingEpisodes(season, files, known);

            Assert.That(season.AiredEpisodeCount, Is.EqualTo(5), "episode 6 airs next week");
            Assert.That(season.MissingEpisodes.Select(e => e.Number), Is.EqualTo(new[] { 4, 5 }));

            var specials = new ApiLibrarySeasonDto { Number = 0 };
            LibraryService.AddMissingEpisodes(specials, files, known.Select(e => new LibraryEpisode { Season = 0, Number = e.Number, AirDate = past }).ToList());
            Assert.That(specials.MissingEpisodes, Is.Empty, "specials are not counted as missing");
        }

        [Test]
        public void TheNextEpisodeIsTheFirstUnwatchedAfterTheLastWatched()
        {
            LibraryFile File(int season, int episode, long size = 1) => new() { ChannelId = 1, FileId = $"{season}x{episode}:{size}", Season = season, Episode = episode, Size = size };
            WatchState Watched(int season, int episode) => new() { Season = season, Episode = episode, Completed = true };
            var files = new List<LibraryFile> { File(1, 1), File(1, 2), File(1, 3, 5), File(1, 3, 9), File(2, 1), File(0, 1) };

            Assert.That(LibraryService.NextEpisodeFile(files, new List<WatchState>()), Is.Null, "nothing watched: nothing to follow");
            Assert.That(LibraryService.NextEpisodeFile(files, new() { Watched(1, 1), Watched(1, 2) })!.FileId, Is.EqualTo("1x3:9"), "the biggest version");
            Assert.That(LibraryService.NextEpisodeFile(files, new() { Watched(1, 1), Watched(1, 3) })!.FileId, Is.EqualTo("2x1:1"), "after the last one watched");
            Assert.That(LibraryService.NextEpisodeFile(files, new() { Watched(2, 1) })!.FileId, Is.EqualTo("0x1:1"), "specials go last");
            Assert.That(LibraryService.NextEpisodeFile(files, new() { Watched(2, 1), Watched(0, 1) }), Is.Null);
        }

        private (FakeLibraryDb Db, LibraryService Library) NewLibrary()
        {
            var db = new FakeLibraryDb();
            var source = new FakeProviderSource();
            var scan = new LibraryScanService(db, source, NullLogger<LibraryScanService>.Instance);
            return (db, new LibraryService(db, scan, source, null!, NullLogger<LibraryService>.Instance));
        }

        private static LibraryItem Movie(FakeLibraryDb db, string tmdb, string title, int year, params LibraryCredit[] credits)
        {
            var item = new LibraryItem { Kind = LibraryKind.Movie, Provider = "tmdb", ProviderId = tmdb, Title = title, SortTitle = title.ToLowerInvariant(), Year = year, Credits = credits.ToList() };
            item.ExternalIds["tmdb"] = tmdb;
            db.Items[item.Id] = item;
            return item;
        }

        [Test]
        public async Task APersonPageListsTheTitlesOfTheLibraryTheyAreIn()
        {
            var (db, library) = NewLibrary();
            Movie(db, "603", "Matrix", 1999, new LibraryCredit { PersonId = "1", Name = "Keanu Reeves", Role = LibraryCreditRole.Actor, Character = "Neo", ProfileUrl = TmdbProvider.ImageBase + "/k.jpg" });
            Movie(db, "245891", "John Wick", 2014,
                new LibraryCredit { PersonId = "1", Name = "Keanu Reeves", Role = LibraryCreditRole.Actor, Character = "John Wick" },
                new LibraryCredit { PersonId = "1", Name = "Keanu Reeves", Role = LibraryCreditRole.Director, Job = "Director" });
            Movie(db, "550", "Fight Club", 1999, new LibraryCredit { PersonId = "287", Name = "Brad Pitt" });

            var person = await library.PersonAsync("1", "http://h", false, CancellationToken.None);

            Assert.That(person!.Name, Is.EqualTo("Keanu Reeves"), "without TMDB the name comes from the credits");
            Assert.That(person.ProfileUrl, Does.StartWith("http://h/api/v1/library/images/"));
            Assert.That(person.Credits.Select(c => c.Item.Title), Is.EqualTo(new[] { "John Wick", "Matrix" }), "newest first");
            Assert.That(person.Credits[0].Roles, Is.EquivalentTo(new[] { LibraryCreditRole.Actor, LibraryCreditRole.Director }));
            Assert.That(person.Credits[0].Character, Is.EqualTo("John Wick"));
            Assert.That(await library.PersonAsync("999", "http://h", false, CancellationToken.None), Is.Null);
        }

        [Test]
        public async Task TheDetailOfATitleHasItsRecommendationsAndItsSaga()
        {
            var (db, library) = NewLibrary();
            var matrix = Movie(db, "603", "Matrix", 1999);
            matrix.Recommendations = new List<string> { "605", "999", "604" };
            matrix.Collection = new LibraryCollectionRef { Id = "2344", Name = "Matrix" };
            matrix.Certifications = new Dictionary<string, string> { ["ES"] = "18" };
            Movie(db, "604", "Reloaded", 2003).Collection = new LibraryCollectionRef { Id = "2344", Name = "Matrix" };
            Movie(db, "605", "Revolutions", 2003);

            var detail = await library.GetItemDetailAsync(matrix.Id, "http://h");
            Assert.That(detail!.Recommendations.Select(r => r.Title), Is.EqualTo(new[] { "Revolutions", "Reloaded" }), "TMDB order, only the owned ones");
            Assert.That(detail.Collection!.Owned, Is.EqualTo(2));
            Assert.That((detail.Certification, detail.CertificationCountry), Is.EqualTo(("18", "ES")));

            var saga = await library.CollectionAsync("2344", "http://h", false, CancellationToken.None);
            Assert.That(saga!.Parts.Select(p => p.Title), Is.EqualTo(new[] { "Matrix", "Reloaded" }), "without TMDB: the owned ones, by year");
            Assert.That((saga.Owned, saga.Total), Is.EqualTo((2, 2)));
        }

        [Test]
        public async Task ASeriesListsTheAiredSeasonsItHasNoFileOf()
        {
            var (db, library) = NewLibrary();
            var past = DateTime.UtcNow.AddYears(-1);
            var dark = new LibraryItem
            {
                Kind = LibraryKind.Series, Provider = "tmdb", ProviderId = "70523", Title = "Dark",
                Seasons =
                {
                    new LibrarySeason { Number = 1, EpisodeCount = 3, AirDate = past },
                    new LibrarySeason { Number = 2, EpisodeCount = 8, AirDate = past },
                    new LibrarySeason { Number = 3, EpisodeCount = 8, AirDate = DateTime.UtcNow.AddYears(1) }
                }
            };
            db.Items[dark.Id] = dark;
            db.Files["1:a"] = new LibraryFile { ChannelId = 1, FileId = "a", ItemId = dark.Id, Status = LibraryFileStatus.Matched, Season = 1, Episode = 1 };
            await db.UpsertEpisodes(Enumerable.Range(1, 3).Select(n => new LibraryEpisode { ItemId = dark.Id, Season = 1, Number = n, AirDate = past }));

            var detail = await library.GetItemDetailAsync(dark.Id, "http://h");

            Assert.That(detail!.Seasons.Single().MissingEpisodes.Select(e => e.Number), Is.EqualTo(new[] { 2, 3 }));
            Assert.That(detail.MissingSeasons.Select(s => s.Number), Is.EqualTo(new[] { 2 }), "season 3 has not aired");
            Assert.That(detail.MissingEpisodeCount, Is.EqualTo(2 + 8));
        }

        [Test]
        public async Task SurpriseMeOnlyPicksUnwatchedTitlesAndNotTheSameAgain()
        {
            var (db, library) = NewLibrary();
            var a = Movie(db, "1", "A", 2000);
            var b = Movie(db, "2", "B", 2001);
            var c = Movie(db, "3", "C", 2002);
            db.Watch["1:c"] = new WatchState { Id = "1:c", ChannelId = 1, FileId = "c", ItemId = c.Id, Completed = true };

            var filter = new LibraryItemsFilter { Kind = LibraryKind.Movie, Watch = LibraryWatchFilter.Unwatched };
            for (int i = 0; i < 20; i++)
            {
                var pick = await library.RandomAsync(filter, "http://h", excludeId: a.Id);
                Assert.That(pick!.Id, Is.EqualTo(b.Id));
            }
            Assert.That(await library.RandomAsync(new LibraryItemsFilter { MinYear = 2010 }, "http://h"), Is.Null);
        }

        [Test]
        public async Task TheItemsCanBeFilteredByYearRatingRuntimeAndWatchState()
        {
            var (db, library) = NewLibrary();
            var a = Movie(db, "1", "A", 1995); a.Rating = 8.1; a.Runtime = 90;
            var b = Movie(db, "2", "B", 2005); b.Rating = 6.0; b.Runtime = 150;
            var c = Movie(db, "3", "C", 2015); c.Rating = 7.5; c.Runtime = 100;
            db.Watch["1:c"] = new WatchState { Id = "1:c", ChannelId = 1, FileId = "c", ItemId = c.Id, Completed = true };

            async Task<string[]> Titles(LibraryItemsFilter f) => (await library.ListItemsAsync(f, "title", false, "http://h")).Select(i => i.Title).ToArray();

            Assert.That(await Titles(new() { MinYear = 2000, MaxYear = 2009 }), Is.EqualTo(new[] { "B" }));
            Assert.That(await Titles(new() { MinRating = 7 }), Is.EqualTo(new[] { "A", "C" }));
            Assert.That(await Titles(new() { MaxRuntime = 100 }), Is.EqualTo(new[] { "A", "C" }));
            Assert.That(await Titles(new() { Watch = LibraryWatchFilter.Watched }), Is.EqualTo(new[] { "C" }));
            Assert.That(await Titles(new() { Watch = LibraryWatchFilter.Unwatched }), Is.EqualTo(new[] { "A", "B" }));
        }

        [Test]
        public void TheBackfillAlsoFindsTheItemsStoredBeforeTheExtrasExisted()
        {
            var filter = TelegramDownloader.Data.db.LibraryDbService.NeedsExtras(LibraryExtras.Version);
            var serializer = MongoDB.Bson.Serialization.BsonSerializer.SerializerRegistry.GetSerializer<LibraryItem>();
            var rendered = filter.Render(new MongoDB.Driver.RenderArgs<LibraryItem>(serializer, MongoDB.Bson.Serialization.BsonSerializer.SerializerRegistry));
            Assert.That(rendered.ToString(), Does.Contain("\"$exists\" : false"), "documents without the field");
            Assert.That(rendered.ToString(), Does.Contain("\"$lt\" : 1"));
        }

        /// <summary>A TMDB stand-in that answers with extras.</summary>
        private sealed class ExtrasProvider : IMetadataProvider
        {
            public string Id => "tmdb";
            public ProviderDescriptor Descriptor { get; } = new() { Id = "tmdb", Name = "tmdb" };
            public int ItemCalls;
            public Task<IReadOnlyList<ProviderCandidate>> SearchAsync(string kind, string query, int? year, CancellationToken ct) => Task.FromResult<IReadOnlyList<ProviderCandidate>>(new List<ProviderCandidate>());
            public Task<IReadOnlyList<LibraryEpisode>> GetSeasonAsync(string providerId, int season, CancellationToken ct) => Task.FromResult<IReadOnlyList<LibraryEpisode>>(new List<LibraryEpisode>());
            public Task<ProviderCandidate?> FindByImdbAsync(string imdbId, string? kind, CancellationToken ct) =>
                Task.FromResult<ProviderCandidate?>(imdbId == "tt1" ? new ProviderCandidate { ProviderId = "77" } : null);
            public Task EnrichAsync(LibraryItem item, CancellationToken ct) => Task.CompletedTask;
            public Task<LibraryItem?> GetItemAsync(string kind, string providerId, CancellationToken ct)
            {
                ItemCalls++;
                return Task.FromResult<LibraryItem?>(new LibraryItem
                {
                    Credits = { new LibraryCredit { PersonId = "5", Name = "Actor" } },
                    Videos = { new LibraryVideo { Key = "k", Site = "YouTube", Type = "Trailer" } }
                });
            }
        }

        [Test]
        public async Task TheBackfillGetsTheExtrasOfTheOlderTitlesOnce()
        {
            var db = new FakeLibraryDb();
            var tmdb = new ExtrasProvider();
            var source = new FakeProviderSource();
            source.Providers.Add(tmdb);
            var scan = new LibraryScanService(db, source, NullLogger<LibraryScanService>.Instance);
            var backfill = new LibraryExtrasBackfill(db, source, scan, NullLogger<LibraryExtrasBackfill>.Instance);

            // Identified by OMDb before the extras existed: TMDB is found through IMDb
            var omdb = new LibraryItem { Kind = LibraryKind.Movie, Provider = "omdb", ProviderId = "tt1", Title = "Old" };
            omdb.ExternalIds["imdb"] = "tt1";
            db.Items[omdb.Id] = omdb;
            // TMDB does not know this one
            var unknown = new LibraryItem { Kind = LibraryKind.Movie, Provider = "omdb", ProviderId = "tt2", Title = "Unknown" };
            unknown.ExternalIds["imdb"] = "tt2";
            db.Items[unknown.Id] = unknown;

            Assert.That(await backfill.RunPassAsync(CancellationToken.None), Is.EqualTo(1));
            Assert.That(omdb.Credits.Single().Name, Is.EqualTo("Actor"));
            Assert.That(omdb.Videos, Has.Count.EqualTo(1));
            Assert.That(omdb.ExternalIds["tmdb"], Is.EqualTo("77"));
            Assert.That(omdb.ExtrasVersion, Is.EqualTo(LibraryExtras.Version));
            Assert.That(unknown.ExtrasVersion, Is.EqualTo(LibraryExtras.Version), "not asked again");

            Assert.That(await backfill.RunPassAsync(CancellationToken.None), Is.Zero);
            Assert.That(tmdb.ItemCalls, Is.EqualTo(1));
        }
    }
}
