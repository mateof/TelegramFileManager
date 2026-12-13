using TelegramDownloader.Data;

namespace Test
{
    /// <summary>What the Telegram client is told when it asks for its settings while signing in.</summary>
    public class TelegramLoginConfigTest
    {
        private static string Ask(string what, bool qrLogin, Func<string> askQrPassword) =>
            TelegramService.LoginConfig(what, "123", "hash", "/data/WTelegram.session", qrLogin, askQrPassword);

        [Test]
        public void ThePhoneLoginLeavesThePasswordToTheWebSoItAsksForIt()
        {
            // Answering here would block the request waiting for a QR password that never comes.
            Assert.That(Ask("password", qrLogin: false, () => throw new InvalidOperationException("must not wait")), Is.Null);
        }

        [Test]
        public void TheQrLoginWaitsForThePasswordTypedInTheWeb()
        {
            Assert.That(Ask("password", qrLogin: true, () => "secret"), Is.EqualTo("secret"));
        }

        [Test]
        public void TheAppKeysAndTheSessionAreAlwaysGiven()
        {
            Assert.That(Ask("api_id", false, () => "x"), Is.EqualTo("123"));
            Assert.That(Ask("api_hash", false, () => "x"), Is.EqualTo("hash"));
            Assert.That(Ask("session_pathname", false, () => "x"), Is.EqualTo("/data/WTelegram.session"));
            Assert.That(Ask("verification_code", false, () => "x"), Is.Null);
            Assert.That(Ask("phone_number", true, () => "x"), Is.Null);
        }
    }
}
