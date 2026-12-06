namespace TelegramDownloader.Services.Transfers
{
    /// <summary>
    /// Why a transfer uses the connections it uses. Reported with each
    /// transfer, so the user can see whether the multi-connection mode really
    /// took part in it and, when it did not, why.
    /// </summary>
    public static class TransferConnectionReasons
    {
        /// <summary>Several connections share the transfer.</summary>
        public const string Multi = "multi";
        /// <summary>The multi-connection mode is off in the settings.</summary>
        public const string Disabled = "disabled";
        /// <summary>The file is smaller than the minimum size of the mode.</summary>
        public const string TooSmall = "too-small";
        /// <summary>The extra connections could not be opened.</summary>
        public const string Unavailable = "unavailable";
        /// <summary>The multi-connection transfer failed and went on with one connection.</summary>
        public const string Fallback = "fallback";
        /// <summary>This kind of transfer cannot be split (a photo, a target that is not a file...).</summary>
        public const string NotSupported = "not-supported";
    }

    /// <summary>Connections a transfer uses right now and why.</summary>
    public sealed record TransferConnectionInfo(int Connections, string Reason)
    {
        public static TransferConnectionInfo Single(string reason) => new(1, reason);
        public static TransferConnectionInfo Multi(int connections) => new(connections, TransferConnectionReasons.Multi);
    }
}
