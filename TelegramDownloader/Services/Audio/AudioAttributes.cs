using TL;

namespace TelegramDownloader.Services.Audio
{
    /// <summary>The audio details Telegram keeps for a document: duration in seconds, title, performer and whether it has a cover.</summary>
    public sealed record AudioAttributes(int? Duration, string? Title, string? Performer, bool HasCover)
    {
        public static readonly AudioAttributes None = new(null, null, null, false);

        public static AudioAttributes From(Message message)
        {
            if (message.media is not MessageMediaDocument { document: TL.Document doc }) return None;
            var audio = doc.attributes?.OfType<DocumentAttributeAudio>().FirstOrDefault();
            if (audio == null) return None;
            return new AudioAttributes(
                audio.duration > 0 ? audio.duration : null,
                string.IsNullOrWhiteSpace(audio.title) ? null : audio.title.Trim(),
                string.IsNullOrWhiteSpace(audio.performer) ? null : audio.performer.Trim(),
                doc.thumbs != null && doc.thumbs.Length > 0);
        }
    }
}
