using TelegramDownloader.Services.Api;

namespace Test
{
    /// <summary>The server root and the old classic-UI page URLs go to the web app.</summary>
    public class LegacyUiRedirectsTest
    {
        [TestCase("/", "/app/")]
        [TestCase("", "/app/")]
        [TestCase("/setup", "/app/setup")]
        [TestCase("/config", "/app/settings")]
        [TestCase("/Config/", "/app/settings")]
        [TestCase("/downloads", "/app/transfers")]
        [TestCase("/logs", "/app/logs")]
        [TestCase("/loglist", "/app/logs")]
        [TestCase("/fetchdata", "/app/system")]
        [TestCase("/fetchdata/-100123", "/app/chat/-100123")]
        [TestCase("/filegrid/-100123", "/app/chat/-100123?view=media")]
        [TestCase("/fm/-100123", "/app/channels/-100123")]
        [TestCase("/local-files", "/app/local")]
        [TestCase("/localfm/-100123", "/app/local")]
        [TestCase("/shared/abc", "/app/shared/abc")]
        [TestCase("/shared-local/abc", "/app/local")]
        [TestCase("/tempfm/-100123", "/app/temp")]
        [TestCase("/shared/a b", "/app/shared/a%20b")]
        public void Old_urls_resolve_to_the_web_app(string path, string expected)
        {
            Assert.That(LegacyUiRedirects.Resolve(path), Is.EqualTo(expected));
        }

        [TestCase("/app")]
        [TestCase("/app/channels")]
        [TestCase("/api/file/GetFileStream/1/2/a.mp4")]
        [TestCase("/fm")]
        [TestCase("/fm/")]
        [TestCase("/fm/1/2")]
        [TestCase("/no-such-page")]
        [TestCase("/favicon.ico")]
        public void Other_paths_are_not_redirected(string path)
        {
            Assert.That(LegacyUiRedirects.Resolve(path), Is.Null);
        }

        [Test]
        public void Every_target_is_in_the_web_app()
        {
            Assert.That(LegacyUiRedirects.Routes.Select(r => r.Target), Has.All.StartWith("/app/"));
        }
    }
}
