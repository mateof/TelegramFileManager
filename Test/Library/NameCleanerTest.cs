using TelegramDownloader.Models;
using TelegramDownloader.Models.Library;
using TelegramDownloader.Services.Library;

namespace Test.Library
{
    /// <summary>The name cleanup rules applied before the library looks for a title.</summary>
    public class NameCleanerTest
    {
        private static NameCleaner Only(params string[] presets) => NameCleaner.Create(presets, null);

        private static NameCleaner Custom(string pattern, string mode = NameCleaner.Remove, string? replacement = null) =>
            NameCleaner.Create(Array.Empty<string>(), new[] { new LibraryCleanupRule { Pattern = pattern, Mode = mode, Replacement = replacement } });

        [Test]
        public void NewpctNameGetsItsTitleWithTheDefaults()
        {
            var p = MediaNameParser.Parse("Atlantis1M1080.www.newpct.com.mkv", cleaner: NameCleaner.Create(null, null));
            Assert.That(p.Title, Is.EqualTo("Atlantis1"));
        }

        [TestCase("Atlantis1M1080.www.newpct.com", "Atlantis1M1080")]
        [TestCase("Dune (2021) [www.DivxTotal.com] 1080p", "Dune (2021) [ ] 1080p")]
        [TestCase("Some.Movie.2019.www.mejortorrent.org.1080p", "Some Movie 2019 1080p")]
        public void WebAddressesAreAlwaysRemoved(string name, string cleaned)
        {
            Assert.That(NameCleaner.Basic.Clean(name), Is.EqualTo(cleaned));
        }

        [Test]
        public void WithoutCleanupRulesTheParserStillDropsTheAddress()
        {
            Assert.That(MediaNameParser.Parse("Interstellar.2014.www.newpct.com.mkv").Title, Is.EqualTo("Interstellar"));
        }

        [TestCase("websites", "Dune DonTorrent.com", "Dune")]
        [TestCase("websites", "Dune.2021.1080p.DonTorrent.com", "Dune.2021.1080p")]
        [TestCase("websites", "The.Net.1995", "The.Net.1995")]
        [TestCase("websites", "The Net (1995)", "The Net (1995)")]
        [TestCase("glued-quality", "Atlantis1M1080", "Atlantis1")]
        [TestCase("glued-quality", "TenetHDTV720p Castellano", "Tenet")]
        [TestCase("glued-quality", "Tenet1080p", "Tenet")]
        [TestCase("glued-quality", "Room1080", "Room")]
        [TestCase("glued-quality", "Tenet 1080p", "Tenet 1080p")]
        [TestCase("glued-quality", "Serie1080p S01E02", "Serie S01E02")]
        [TestCase("parentheses", "Up (Castellano) (2009)", "Up (2009)")]
        [TestCase("brackets", "[HDO] Titanic [1080p] [1997]", "Titanic [1997]")]
        [TestCase("cut-parenthesis", "Dune (2021) Parte 1 [4K]", "Dune (2021)")]
        [TestCase("cut-parenthesis", "Dune (Parte 1) 2021 [4K]", "Dune (2021)")]
        [TestCase("cut-parenthesis", "Serie (Castellano) 1x02", "Serie 1x02")]
        [TestCase("cut-parenthesis", "(HDO) Dune (Dual)", "(HDO) Dune")]
        [TestCase("cut-bracket", "Dune [Dual] extras", "Dune")]
        [TestCase("channel-prefix", "@PelisHD - Dune", "Dune")]
        [TestCase("channel-prefix", "[HDO] Dune", "Dune")]
        [TestCase("channel-prefix", "[2019] Dune", "[2019] Dune")]
        [TestCase("channel-prefix", "Alien: Romulus", "Alien: Romulus")]
        [TestCase("mentions", "Dune #estreno @canal", "Dune")]
        [TestCase("leading-number", "03 - Alien", "Alien")]
        [TestCase("leading-number", "01. Alien", "Alien")]
        [TestCase("leading-number", "2012 (2009)", "2012 (2009)")]
        [TestCase("leading-number", "300.2006", "300.2006")]
        [TestCase("cut-dash", "Alien - Grupo - Dual", "Alien")]
        [TestCase("cut-dash", "Breaking Bad - 1x02 - Cat's in the Bag", "Breaking Bad 1x02")]
        public void BuiltInRule(string preset, string name, string cleaned)
        {
            Assert.That(Only(preset).Clean(name), Is.EqualTo(cleaned));
        }

        [Test]
        public void DottedNamesStayParseableAfterARemoval()
        {
            var p = MediaNameParser.Parse("Some.Movie.[HDO].2019.mkv", cleaner: Only("brackets"));
            Assert.Multiple(() =>
            {
                Assert.That(p.Title, Is.EqualTo("Some Movie"));
                Assert.That(p.Year, Is.EqualTo(2019));
            });
        }

        [Test]
        public void CustomRemoveRule()
        {
            Assert.That(Custom(@"M\d{3,4}.*").Clean("Atlantis1M1080.newpct"), Is.EqualTo("Atlantis1"));
            Assert.That(Custom("Castellano", replacement: "").Clean("Dune Castellano 2021"), Is.EqualTo("Dune 2021"));
        }

        [TestCase("Dune 4K HDR (2021)", "Dune (2021)")]
        [TestCase("Dune.2021.4k.HDR", "Dune.2021")]
        [TestCase("Dune4K Castellano", "Dune")]
        [TestCase("[4K] Dune", "[4K] Dune")]
        public void CutAt4K(string name, string cleaned)
        {
            Assert.That(Custom(@"(?<=\w.*)4k(?![a-z0-9])", NameCleaner.Cut).Clean(name), Is.EqualTo(cleaned));
        }

        [TestCase("Dune BD 1080p", "Dune")]
        [TestCase("Dune.2021.BD-Rip", "Dune.2021")]
        [TestCase("Dune [BD1080]", "Dune")]
        [TestCase("Bad Boys", "Bad Boys")]
        public void CutAtBD(string name, string cleaned)
        {
            Assert.That(Custom(@"(?<![a-z])bd(?![a-z])", NameCleaner.Cut).Clean(name), Is.EqualTo(cleaned));
        }

        [Test]
        public void CustomCutRuleKeepsYearAndEpisode()
        {
            Assert.That(Custom("Grupo", NameCleaner.Cut).Clean("Serie Grupo 2019 S02E03 x"), Is.EqualTo("Serie S02E03 (2019)"));
        }

        [Test]
        public void CustomRulesRunInOrderAfterThePresets()
        {
            var cleaner = NameCleaner.Create(new[] { "brackets" }, new[]
            {
                new LibraryCleanupRule { Pattern = "uno", Replacement = "dos" },
                new LibraryCleanupRule { Pattern = "dos", Replacement = "tres" },
                new LibraryCleanupRule { Pattern = "tres", Replacement = "nada", Enabled = false }
            });
            var trace = cleaner.Run("uno [x]");
            Assert.Multiple(() =>
            {
                Assert.That(trace.Result, Is.EqualTo("tres"));
                Assert.That(trace.Changes.Select(c => c.Rule), Is.EqualTo(new[] { "brackets", "custom:1", "custom:2" }));
            });
        }

        [TestCase("", "pattern is empty")]
        [TestCase("(abc", "invalid regular expression")]
        public void InvalidRulesAreRefusedAndSkipped(string pattern, string error)
        {
            var rule = new LibraryCleanupRule { Pattern = pattern };
            Assert.That(NameCleaner.Validate(rule), Does.StartWith(error));
            Assert.That(NameCleaner.Create(Array.Empty<string>(), new[] { rule }).Clean("Dune (abc"), Is.EqualTo("Dune (abc"));
        }

        [Test]
        public void UnknownModeIsRefused()
        {
            Assert.That(NameCleaner.Validate(new LibraryCleanupRule { Pattern = "x", Mode = "zap" }), Is.EqualTo("mode must be remove or cut"));
        }

        [Test]
        public void SlowPatternGivesUpInsteadOfBlocking()
        {
            var cleaner = Custom(@"(a+)+$");
            var name = new string('a', 40) + "!";
            Assert.That(cleaner.Clean(name), Is.EqualTo(name));
        }

        [Test]
        public void FoldersAreCleanedToo()
        {
            var p = MediaNameParser.Parse("1x02.mkv", "/Series/[HDO] The Bear/Temporada 1/", cleaner: Only("brackets"));
            Assert.That(p.Title, Is.EqualTo("The Bear"));
        }

        [Test]
        public void DefaultsWhenNothingWasChosen()
        {
            Assert.That(NameCleaner.DefaultPresets, Is.EqualTo(new[] { "websites", "channel-prefix", "mentions", "glued-quality", "brackets" }));
            var config = new GeneralConfig();
            Assert.That(NameCleaner.For(config), Is.SameAs(NameCleaner.For(config)));
        }

        [Test]
        public void ChangedNameIsLookedUpAgainButNotManualOrPinnedOnes()
        {
            var old = new LibraryFile { Status = LibraryFileStatus.Matched, Parsed = new ParsedName { Title = "Atlantis1M1080 www newpct com" } };
            var now = new ParsedName { Title = "Atlantis1" };
            Assert.Multiple(() =>
            {
                Assert.That(LibraryScanService.NameChanged(old, now), Is.True);
                Assert.That(LibraryScanService.NameChanged(old, new ParsedName { Title = "atlantis1m1080 www.newpct com" }), Is.False);
                old.Locked = true;
                Assert.That(LibraryScanService.NameChanged(old, now), Is.False);
                old.Locked = false;
                old.RuleTitle = "tmdb:1";
                Assert.That(LibraryScanService.NameChanged(old, now), Is.False);
            });
        }
    }
}
