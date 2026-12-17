#nullable disable
using System.Collections.Generic;
using System.Reflection.Metadata;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using System.Threading.Tasks;
using TelegramDownloader.Data.db;
using TelegramDownloader.Models;
using TelegramDownloader.Services;
using TL;
using TelegramDownloader.Services.Transfers;
using TL.Layer23;
using TL.Methods;
using WTelegram;

namespace TelegramDownloader.Data
{
    public class TelegramService : ITelegramService
    {
        public static bool isPremium = false;
        public static int splitSizeGB = 2;
        private const int FILESPLITSIZE = 524288; // 512 * 1024;
        private TransactionInfoService _tis { get; set; }
        private IDbService _db { get; set; }
        private ITaskPersistenceService _persistence { get; set; }
        private static WTelegram.Client client = null;
        private static Messages_Chats chats = null;
        private static List<ChatViewBase> favouriteChannels = new List<ChatViewBase>();
        // Guards client creation; the guarded sections are synchronous.
        private static readonly object clientInitLock = new object();
        private ILogger<IFileService> _logger { get; set; }

        // Event that fires when user successfully logs in
        public static event EventHandler OnUserLoggedIn;

        // Completed the first time a login finishes (session restored on startup
        // or interactive login), after the chats are loaded: from then on the
        // channels can be resolved and transfers can run.
        private static readonly TaskCompletionSource sessionReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// Completes once the Telegram session is usable (logged in and chats
        /// loaded). Never faults; it simply stays pending until a login happens.
        /// </summary>
        public static Task WhenSessionReady => sessionReady.Task;


        public TelegramService(TransactionInfoService tis, IDbService db, ILogger<IFileService> logger, ITaskPersistenceService persistence)
        {
            _tis = tis;
            _db = db;
            _logger = logger;
            _persistence = persistence;
            // createDownloadFolder();
            Monitor.Enter(clientInitLock);
            try
            {
                if (client == null && HasValidCredentials())
                {
                    try
                    {
                        newClient();
                    }
                    catch (WTelegram.WTException ex) when (ex.Message.Contains("session file"))
                    {
                        // Session file is corrupted - delete it and create a new one
                        _logger.LogWarning("Session file corrupted during startup, deleting: {Message}", ex.Message);
                        var sessionPath = UserService.USERDATAFOLDER + "/WTelegram.session";
                        if (File.Exists(sessionPath))
                        {
                            File.Delete(sessionPath);
                            _logger.LogInformation("Deleted corrupted session file: {Path}", sessionPath);
                        }
                        // Create new client with fresh session
                        newClient();
                        _logger.LogInformation("Telegram client initialized with new session");
                    }
                }
                else if (!HasValidCredentials())
                {
                    _logger.LogWarning("TelegramService: Credentials not configured - setup required");
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "TelegramService: Could not initialize client - setup may be required");
            }
            finally
            {
                Monitor.Exit(clientInitLock);
            }
        }

        private static bool HasValidCredentials()
        {
            var apiId = GeneralConfigStatic.tlconfig?.api_id ?? Environment.GetEnvironmentVariable("api_id");
            var apiHash = GeneralConfigStatic.tlconfig?.hash_id ?? Environment.GetEnvironmentVariable("hash_id");
            return !string.IsNullOrWhiteSpace(apiId) && !string.IsNullOrWhiteSpace(apiHash);
        }

        public bool IsConfigured => HasValidCredentials() && client != null;

        /// <summary>
        /// Initializes or reinitializes the Telegram client.
        /// Call this after setup is complete to create the client with new credentials.
        /// </summary>
        public void InitializeClient()
        {
            if (client != null)
            {
                _logger.LogInformation("Client already initialized");
                return;
            }

            if (!HasValidCredentials())
            {
                _logger.LogWarning("Cannot initialize client - credentials not configured");
                return;
            }

            Monitor.Enter(clientInitLock);
            try
            {
                if (client == null) // Double-check after acquiring lock
                {
                    _logger.LogInformation("Initializing Telegram client after setup");
                    try
                    {
                        newClient();
                        _logger.LogInformation("Telegram client initialized successfully");
                    }
                    catch (WTelegram.WTException ex) when (ex.Message.Contains("session file"))
                    {
                        // Session file is corrupted - delete it and create a new one
                        _logger.LogWarning("Session file corrupted, deleting and creating new session: {Message}", ex.Message);
                        var sessionPath = UserService.USERDATAFOLDER + "/WTelegram.session";
                        if (File.Exists(sessionPath))
                        {
                            File.Delete(sessionPath);
                            _logger.LogInformation("Deleted corrupted session file: {Path}", sessionPath);
                        }
                        // Create new client with fresh session
                        newClient();
                        _logger.LogInformation("Telegram client initialized with new session");
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to initialize Telegram client: {Message}", ex.Message);
                throw;
            }
            finally
            {
                Monitor.Exit(clientInitLock);
            }
        }

        private void createDownloadFolder()
        {
            if (!Directory.Exists(Path.Combine(Path.Combine(Environment.CurrentDirectory, "download"))))
            {
                Directory.CreateDirectory(Path.Combine(Path.Combine(Environment.CurrentDirectory, "download")));
            }
        }

        private void newClient()
        {
            // Snapshot the session file BEFORE the client opens (and locks) it,
            // so the multi-connection download pool can clone the session even
            // while the live file is held exclusively by this client.
            try
            {
                string mainSession = UserService.USERDATAFOLDER + "/WTelegram.session";
                if (File.Exists(mainSession))
                    File.Copy(mainSession, mainSession + ".snapshot", overwrite: true);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not snapshot the session file");
            }
            string apiId = GeneralConfigStatic.tlconfig?.api_id ?? Environment.GetEnvironmentVariable("api_id");
            string apiHash = GeneralConfigStatic.tlconfig?.hash_id ?? Environment.GetEnvironmentVariable("hash_id");
            // Custom config callback instead of the convenience constructor: the
            // QR login flow (LoginWithQRCode) asks for the 2FA password through
            // Config("password") - with the default config that prompt would go
            // to the console. Route it to the web UI instead.
            string sessionPath = UserService.USERDATAFOLDER + "/WTelegram.session";
            client = new WTelegram.Client(what => LoginConfig(what, apiId, apiHash, sessionPath, qrLoginActive, RequestLoginPassword));
            ApplyConfiguredParallelTransfers(client);
            // The WTelegram log goes to the terminal only when asked, but the
            // waits Telegram imposes are always watched (see TelegramThrottleMonitor).
            consoleWTelegramLog ??= WTelegram.Helpers.Log;
            Action<int, string> terminal = GeneralConfigStatic.config.ShouldShowLogInTerminal ? consoleWTelegramLog : null;
            TelegramThrottleMonitor.Logger = _logger;
            WTelegram.Helpers.Log = (lvl, str) =>
            {
                TelegramThrottleMonitor.Observe(lvl, str);
                terminal?.Invoke(lvl, str);
            };

        }

        // WTelegram's own console logger, kept before it is replaced.
        private static Action<int, string> consoleWTelegramLog;

        // WTelegramClient requests file parts through a per-client semaphore that
        // defaults to 2 parts in flight, capping transfers at ~1MB per round-trip.
        // Tracks the value applied to each client instance (main client and the
        // media-DC clients WTelegram creates internally, which do NOT inherit the
        // main client's ParallelTransfers).
        private static readonly ConditionalWeakTable<WTelegram.Client, StrongBox<int>> appliedParallelTransfers = new();
        private const int WTELEGRAM_DEFAULT_PARALLEL_TRANSFERS = 2;

        public static int GetConfiguredParallelTransfers()
        {
            return Math.Clamp(GeneralConfigStatic.config?.ParallelTransfers ?? 4, 1, 16);
        }

        private static void ApplyConfiguredParallelTransfers(WTelegram.Client c)
        {
            if (c == null)
                return;
            int desired = GetConfiguredParallelTransfers();
            int delta;
            lock (appliedParallelTransfers)
            {
                StrongBox<int> applied = appliedParallelTransfers.GetOrCreateValue(c);
                if (applied.Value == 0)
                    applied.Value = WTELEGRAM_DEFAULT_PARALLEL_TRANSFERS;
                delta = desired - applied.Value;
                if (delta == 0)
                    return;
                applied.Value = desired;
            }
            try
            {
                // The ParallelTransfers setter adjusts the semaphore relative to its
                // CURRENT count, which is lower while parts are in flight. Applying
                // our delta on top of the current value keeps the configured maximum
                // correct even if a transfer is running on this client.
                c.ParallelTransfers = c.ParallelTransfers + delta;
            }
            catch (Exception)
            {
                // Never let a tuning failure break a transfer.
            }
        }

        /// <summary>
        /// Resolves the client instance that WTelegram's DownloadFileAsync will use
        /// for the given file DC (dc_id == 0 means the main client) and applies the
        /// configured chunk parallelism to it before the transfer starts.
        /// </summary>
        private async Task PrepareTransferClientAsync(int dcId)
        {
            try
            {
                WTelegram.Client c = dcId == 0 ? client : await client.GetClientForDC(-dcId, true);
                ApplyConfiguredParallelTransfers(c);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not prepare transfer client for DC {DcId}", dcId);
            }
        }

        #region Multi-connection transfers

        // Telegram enforces its throughput limit PER CONNECTION (~5-6 MB/s), so a
        // single MTProto connection cannot go faster regardless of how many chunks
        // are pipelined. Official clients reach high speeds by opening several
        // sessions to the file's DC and splitting the file between them.
        //
        // This pool holds CLONES of the main session: each pool client loads a
        // copy of the main session file, sharing its fully-authorized auth key,
        // while WTelegram assigns a fresh MTProto session id per client instance
        // (the id is transient, never persisted). The server sees them as extra
        // connections of the existing authorization - the exact model official
        // clients use for parallel downloads - so no new authorization is
        // created, nothing shows up in the account's device list, and the
        // auth.exportAuthorization/importAuthorization route (whose imported
        // sessions turned out to be limited: file requests work but probe RPCs
        // and re-exports answer AUTH_KEY_UNREGISTERED) is not needed at all.
        //
        // The same pool serves the downloads, the uploads and the streaming.
        private class DownloadPool
        {
            public readonly SemaphoreSlim initLock = new SemaphoreSlim(1, 1);
            public readonly List<WTelegram.Client> clients = new List<WTelegram.Client>();
            /// <summary>When opening the pool last failed; it is not retried for a while.</summary>
            public DateTime? bootstrapFailedAt;
        }

        private static readonly DownloadPool downloadPool = new DownloadPool();
        private static readonly TimeSpan PoolRetryDelay = TimeSpan.FromMinutes(10);

        /// <summary>Upload part size: Telegram accepts at most 512 KB per saveFilePart.</summary>
        private const int UPLOAD_PART_SIZE = 512 * 1024;
        /// <summary>Files up to this size are sent as "small" files (saveFilePart).</summary>
        private const long SMALL_UPLOAD_MAX_SIZE = 10L * 1024 * 1024;

        // Set when Telegram refused a file uploaded through several connections:
        // the uploads go on with one connection until the next restart.
        private static volatile bool multiUploadRejected;

        public static int GetConfiguredDownloadConnections()
        {
            return Math.Clamp(GeneralConfigStatic.config?.DownloadConnections ?? 4, 2, 8);
        }

        public static int GetConfiguredUploadConnections()
        {
            return Math.Clamp(GeneralConfigStatic.config?.UploadConnections ?? 4, 2, 8);
        }

        /// <summary>
        /// Chunk size for upload.getFile: Telegram only accepts limits that are
        /// divisible by 4KB and divide 1MB evenly, so the configured value is
        /// snapped to 128/256/512/1024 KB. 512 is WTelegramClient's own default;
        /// 1024 (app default) halves the number of round-trips.
        /// </summary>
        private static int GetConfiguredPartSize()
        {
            int kb = GeneralConfigStatic.config?.MultiConnectionPartSizeKB ?? 1024;
            if (kb >= 1024) return 1024 * 1024;
            if (kb >= 512) return 512 * 1024;
            if (kb >= 256) return 256 * 1024;
            return 128 * 1024;
        }

        private static int GetConfiguredBlockSize(int partSize)
        {
            int mb = Math.Clamp(GeneralConfigStatic.config?.MultiConnectionBlockSizeMB ?? 4, 1, 16);
            return Math.Max(mb * 1024 * 1024, partSize);
        }

        private static long GetConfiguredMinFileSize()
        {
            return Math.Max(1, GeneralConfigStatic.config?.MultiConnectionMinFileSizeMB ?? 32) * 1024L * 1024L;
        }

        /// <summary>
        /// Why a transfer of <paramref name="size"/> bytes cannot use several
        /// connections (a <see cref="TransferConnectionReasons"/> code), or null
        /// when it can.
        /// </summary>
        private static string MultiConnectionBlocker(long size, bool upload)
        {
            GeneralConfig cfg = GeneralConfigStatic.config;
            bool enabled = upload
                ? cfg != null && cfg.EnableMultiConnectionUploads && !multiUploadRejected
                : cfg != null && cfg.EnableMultiConnectionDownloads;
            if (!enabled)
                return TransferConnectionReasons.Disabled;
            if (size < GetConfiguredMinFileSize())
                return TransferConnectionReasons.TooSmall;
            return null;
        }

        private async Task<List<WTelegram.Client>> GetDownloadPoolAsync(int count)
        {
            if (downloadPool.bootstrapFailedAt is DateTime failed && DateTime.UtcNow - failed < PoolRetryDelay)
                return new List<WTelegram.Client>();
            await downloadPool.initLock.WaitAsync();
            try
            {
                downloadPool.clients.RemoveAll(c =>
                {
                    if (!c.Disconnected) return false;
                    try { c.Dispose(); } catch { }
                    return true;
                });
                while (downloadPool.clients.Count < count)
                {
                    WTelegram.Client pc = await CreateDownloadPoolClientAsync(downloadPool.clients.Count);
                    if (pc == null)
                    {
                        // Do not retry the bootstrap on every transfer if the
                        // server refuses it.
                        if (downloadPool.clients.Count == 0)
                            downloadPool.bootstrapFailedAt = DateTime.UtcNow;
                        break;
                    }
                    downloadPool.bootstrapFailedAt = null;
                    downloadPool.clients.Add(pc);
                }
                return downloadPool.clients.Take(count).ToList();
            }
            finally
            {
                downloadPool.initLock.Release();
            }
        }

        private async Task<WTelegram.Client> CreateDownloadPoolClientAsync(int index)
        {
            string mainSessionPath = UserService.USERDATAFOLDER + "/WTelegram.session";
            string sessionPath = Path.Combine(UserService.USERDATAFOLDER, $"WTelegram_dl_{index}.session");
            try
            {
                // Clone the main session file. Always copy fresh so leftovers from
                // older bootstrap strategies (or a re-login of the main account)
                // are overwritten. The file is encrypted with a key derived from
                // the same api_hash, so the clone can read it as its own.
                CopySessionWithRetry(mainSessionPath, sessionPath);

                string apiId = GeneralConfigStatic.tlconfig?.api_id ?? Environment.GetEnvironmentVariable("api_id");
                string apiHash = GeneralConfigStatic.tlconfig?.hash_id ?? Environment.GetEnvironmentVariable("hash_id");
                WTelegram.Client pc = new WTelegram.Client(what => what switch
                {
                    "api_id" => apiId,
                    "api_hash" => apiHash,
                    "session_pathname" => sessionPath,
                    _ => null
                });
                try
                {
                    await pc.ConnectAsync();
                    if (pc.UserId == 0)
                        throw new InvalidOperationException("Cloned session has no logged-in user");
                    _logger.LogInformation("Transfer pool client {Index} ready (cloned session, user {UserId}, DC {Dc})", index, pc.UserId, pc.TLConfig?.this_dc);
                    return pc;
                }
                catch
                {
                    try { pc.Dispose(); } catch { }
                    throw;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not create transfer pool client {Index}: {Error} - falling back to single-connection transfers", index, ex.Message);
                return null;
            }
        }

        private static void CopySessionWithRetry(string source, string destination)
        {
            // The main client keeps its session file open (often exclusively), so
            // File.Copy cannot read it. Try a share-friendly stream copy of the
            // live file first, then fall back to the snapshot taken at startup
            // before the client opened the file. Session state staleness is fine:
            // the auth key never changes and salts are renegotiated automatically.
            IOException lastError = null;
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    using (FileStream src = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (FileStream dst = new FileStream(destination, FileMode.Create, FileAccess.Write))
                        src.CopyTo(dst);
                    return;
                }
                catch (IOException ex)
                {
                    lastError = ex;
                    Thread.Sleep(150 * attempt);
                }
            }
            string snapshot = source + ".snapshot";
            if (File.Exists(snapshot))
            {
                File.Copy(snapshot, destination, overwrite: true);
                return;
            }
            throw lastError;
        }

        /// <summary>
        /// Opens up to <paramref name="count"/> pool connections to the DC of a
        /// file. The clone's home DC is the account's home DC, so files there are
        /// served by the clone's own connection; for files on other DCs, the
        /// clone is a fully logged session and WTelegram's GetClientForDC handles
        /// the cross-DC authorization automatically. Fewer than 2 means the
        /// multi-connection mode is not available right now.
        /// </summary>
        private async Task<List<WTelegram.Client>> OpenFileConnectionsAsync(int dcId, int count)
        {
            List<WTelegram.Client> connections = new List<WTelegram.Client>();
            try
            {
                foreach (WTelegram.Client owner in await GetDownloadPoolAsync(count))
                {
                    try
                    {
                        connections.Add(await FileConnectionAsync(owner, dcId));
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Pool connection unavailable for DC {Dc}: {Error}", dcId, ex.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Transfer pool unavailable for DC {Dc}", dcId);
            }
            return connections;
        }

        /// <summary>
        /// A connection of <paramref name="owner"/> to the <b>media</b> endpoint of
        /// DC <paramref name="dcId"/>, the one Telegram publishes for file
        /// transfers and that WTelegram's own downloads and uploads use. The
        /// pool used to ask for the regular endpoint (the account's main
        /// connection when the file is on the home DC), which also carries the
        /// updates of the account. Falls back to the regular endpoint when the
        /// media one cannot be opened.
        /// </summary>
        private async Task<WTelegram.Client> FileConnectionAsync(WTelegram.Client owner, int dcId)
        {
            try
            {
                return await owner.GetClientForDC(-Math.Abs(dcId), true);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Media endpoint of DC {Dc} not available, using the regular one: {Error}", dcId, ex.Message);
                return await owner.GetClientForDC(Math.Abs(dcId), true);
            }
        }

        /// <summary>
        /// Opens up to <paramref name="count"/> pool connections to the media DC
        /// of the account's home DC, where uploads go (as WTelegram does).
        /// </summary>
        private async Task<List<WTelegram.Client>> OpenUploadConnectionsAsync(int count)
        {
            List<WTelegram.Client> connections = new List<WTelegram.Client>();
            try
            {
                foreach (WTelegram.Client owner in await GetDownloadPoolAsync(count))
                {
                    try
                    {
                        int homeDc = owner.TLConfig?.this_dc ?? 0;
                        connections.Add(homeDc != 0 ? await owner.GetClientForDC(-homeDc, true) : owner);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Pool upload connection unavailable: {Error}", ex.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Transfer pool unavailable for uploads");
            }
            return connections;
        }

        private bool IsPremiumAccount() => client?.User?.flags.HasFlag(TL.User.Flags.premium) == true;

        /// <summary>
        /// Downloads a document into <paramref name="target"/>, written from its
        /// current position, which holds the file byte <paramref name="offset"/>
        /// (the bytes before it are already there: a resume). Uses several
        /// connections when the settings allow it and the target is a file, and
        /// records on the model which connections it used and why.
        /// </summary>
        private async Task DownloadDocumentAsync(TL.Document document, Stream target, DownloadModel model, long offset = 0)
        {
            if (offset > 0 && offset >= document.size)
            {
                model.ProgressCallback(document.size, document.size);
                return;
            }
            string blocker = MultiConnectionBlocker(document.size, upload: false);
            if (blocker == null && target is not FileStream)
                blocker = TransferConnectionReasons.NotSupported;
            if (blocker == null)
            {
                long? resumeAt = await TryMultiConnectionDownloadAsync(document, (FileStream)target, model, offset);
                if (resumeAt == null)
                    return;
                // Not available or failed: one connection, from what is already on disk.
                offset = resumeAt.Value;
            }
            else
            {
                model.Connections = TransferConnectionInfo.Single(blocker);
            }

            if (offset == 0)
            {
                await PrepareTransferClientAsync(document.dc_id);
                await client.DownloadFileAsync(document, target, (PhotoSizeBase)null, model.ProgressCallback);
            }
            else
            {
                await DownloadSequentialFromAsync(document, target, model, offset);
            }
        }

        /// <summary>One connection, part after part, from <paramref name="offset"/> to the end of the file.</summary>
        private async Task DownloadSequentialFromAsync(TL.Document document, Stream targetStream, DownloadModel model, long offset)
        {
            long currentOffset = offset;
            long totalSize = document.size;
            var location = new InputDocumentFileLocation
            {
                id = document.id,
                access_hash = document.access_hash,
                file_reference = document.file_reference,
                thumb_size = ""
            };

            _logger.LogInformation("Resuming download from offset {Offset} of {TotalSize} bytes", currentOffset, totalSize);
            if (currentOffset >= totalSize)
            {
                model.ProgressCallback(totalSize, totalSize);
                return;
            }

            while (currentOffset < totalSize)
            {
                int chunkSize = FILESPLITSIZE;
                if (currentOffset + chunkSize > totalSize)
                {
                    long remaining = totalSize - currentOffset;
                    chunkSize = (int)((remaining + 4095) / 4096 * 4096);
                    if (chunkSize > FILESPLITSIZE)
                        chunkSize = FILESPLITSIZE;
                }

                Upload_FileBase file = null;
                try
                {
                    file = await client.Upload_GetFile(location, currentOffset, limit: chunkSize);
                }
                catch (RpcException ex) when (ex.Code == 303 && ex.Message == "FILE_MIGRATE_X")
                {
                    _logger.LogWarning("DC migration required, switching to DC {DC}", -ex.X);
                    var dcClient = await client.GetClientForDC(-ex.X, true);
                    file = await dcClient.Upload_GetFile(location, currentOffset, limit: chunkSize);
                }
                catch (RpcException ex) when (ex.Code == 400 && ex.Message == "OFFSET_INVALID")
                {
                    _logger.LogError(ex, "OFFSET_INVALID at offset {Offset} - file may have changed", currentOffset);
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Download error at offset {Offset}", currentOffset);
                    throw;
                }

                if (file is Upload_File uploadFile)
                {
                    var fileBytes = uploadFile.bytes;
                    if (fileBytes.Length == 0)
                    {
                        _logger.LogInformation("Received empty chunk - download complete at offset {Offset}", currentOffset);
                        break;
                    }

                    await targetStream.WriteAsync(fileBytes, 0, fileBytes.Length);
                    currentOffset += fileBytes.Length;
                    // ProgressCallback updates _transmitted itself (and counts the
                    // speed from the previous value).
                    model.ProgressCallback(currentOffset, totalSize);
                    continue;
                }

                throw new InvalidOperationException("Unexpected file type returned from Telegram API.");
            }
        }

        /// <summary>
        /// Downloads a document by splitting it in blocks served concurrently by
        /// several pool connections, writing each part at its absolute offset.
        /// <paramref name="startOffset"/> is the byte the destination position
        /// stands for (a resume: the bytes before it are already written).
        /// Returns null when the file is complete; otherwise the offset the
        /// caller must go on from with one connection (the destination is left
        /// positioned there): the pool is not available or the transfer failed
        /// in a recoverable way.
        /// </summary>
        private async Task<long?> TryMultiConnectionDownloadAsync(TL.Document document, FileStream dest, DownloadModel model, long startOffset = 0)
        {
            long size = document.size;
            List<WTelegram.Client> transfers = await OpenFileConnectionsAsync(document.dc_id, GetConfiguredDownloadConnections());
            if (transfers.Count < 2)
            {
                model.Connections = TransferConnectionInfo.Single(TransferConnectionReasons.Unavailable);
                _logger.LogWarning("Multi-connection download not available for {Name}: {Count} pool connection(s) - using one connection", model.name, transfers.Count);
                return startOffset;
            }

            var location = new InputDocumentFileLocation
            {
                id = document.id,
                access_hash = document.access_hash,
                file_reference = document.file_reference,
                thumb_size = ""
            };

            // Capture the tuning values once so a config change mid-download
            // cannot desynchronize offsets.
            int partSize = GetConfiguredPartSize();
            int blockSize = GetConfiguredBlockSize(partSize);
            // Requests kept in flight on each connection (block ÷ part).
            int lanesPerConnection = Math.Max(1, blockSize / partSize);
            // A request must not cross a 1 MB boundary: start at a part boundary
            // (the few bytes before the resume point are written again, the same).
            long first = startOffset / partSize * partSize;
            long partCount = (size - first + partSize - 1) / partSize;
            long waitsBefore = TelegramThrottleMonitor.Waits;
            long waitSecondsBefore = TelegramThrottleMonitor.WaitSeconds;

            _logger.LogInformation("Multi-connection download - FileName: {Name}, Size: {SizeMB:F2}MB, From: {FromMB:F2}MB, Connections: {Connections}, Part: {PartKB}KB, Requests in flight per connection: {InFlight}, File DC: {Dc}, Premium: {Premium}",
                model.name, size / (1024.0 * 1024.0), first / (1024.0 * 1024.0), transfers.Count, partSize / 1024, lanesPerConnection, document.dc_id, IsPremiumAccount());

            bool[] partDone = new bool[partCount];
            long confirmedParts = 0;
            long nextPart = -1;
            long[] perConnection = new long[transfers.Count];
            long retries = 0, slowParts = 0;
            object progressLock = new object();
            using CancellationTokenSource cts = new CancellationTokenSource();
            // Parts of a split file share one destination: this part starts
            // before the stream position by the bytes it already has.
            long baseOffset = dest.Position - startOffset;
            dest.SetLength(baseOffset + size);
            var handle = dest.SafeFileHandle;
            DateTime started = DateTime.Now;
            model.Connections = TransferConnectionInfo.Multi(transfers.Count);

            long Confirmed()
            {
                lock (progressLock)
                    return Math.Min(size, first + confirmedParts * (long)partSize);
            }

            void PartReceived(long part, int bytes)
            {
                long confirmed;
                lock (progressLock)
                {
                    partDone[part] = true;
                    while (confirmedParts < partCount && partDone[confirmedParts])
                        confirmedParts++;
                    confirmed = Math.Min(size, first + confirmedParts * (long)partSize);
                }
                // Throws when the task gets canceled or paused, stopping the lanes.
                model.ReportParallelProgress(Math.Max(startOffset, confirmed), bytes, size);
            }

            async Task DownloadPart(WTelegram.Client pc, int connection, long part)
            {
                long offset = first + part * partSize;
                int expected = (int)Math.Min(partSize, size - offset);
                for (int attempt = 1; ; attempt++)
                {
                    cts.Token.ThrowIfCancellationRequested();
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    try
                    {
                        Upload_FileBase resp = await pc.Upload_GetFile(location, offset, limit: partSize);
                        if (resp is not Upload_File chunk)
                            throw new InvalidOperationException($"Unexpected {resp?.GetType().Name} from Upload_GetFile (CDN-served files are not supported)");
                        if (chunk.bytes.Length < expected)
                            throw new InvalidOperationException($"Short chunk at offset {offset}: {chunk.bytes.Length} < {expected}");
                        if (watch.Elapsed > SlowPartThreshold)
                        {
                            Interlocked.Increment(ref slowParts);
                            _logger.LogDebug("Slow part of {Name}: {OffsetMB:F0}MB took {Seconds:F1}s on connection {Connection}", model.name, offset / (1024.0 * 1024.0), watch.Elapsed.TotalSeconds, connection + 1);
                        }
                        RandomAccess.Write(handle, chunk.bytes.AsSpan(0, expected), baseOffset + offset);
                        Interlocked.Add(ref perConnection[connection], expected);
                        PartReceived(part, expected);
                        return;
                    }
                    catch (Exception ex) when (ex is not TransferStoppedException && attempt < 3 && !cts.IsCancellationRequested)
                    {
                        Interlocked.Increment(ref retries);
                        _logger.LogDebug("Part of {Name} at {OffsetMB:F0}MB failed on connection {Connection} (attempt {Attempt}): {Error}", model.name, offset / (1024.0 * 1024.0), connection + 1, attempt, ex.Message);
                        await Task.Delay(1000 * attempt);
                    }
                }
            }

            // Each lane keeps one request in flight and takes the next part as
            // soon as its own arrives: a slow part (or a wait Telegram imposes on
            // it) holds only that lane, not the whole connection. The previous
            // design waited for every part of a block before asking for more,
            // which drained the connection each time and made it crawl.
            async Task Lane(WTelegram.Client pc, int connection)
            {
                try
                {
                    while (!cts.IsCancellationRequested)
                    {
                        long part = Interlocked.Increment(ref nextPart);
                        if (part >= partCount)
                            return;
                        await DownloadPart(pc, connection, part);
                    }
                }
                catch
                {
                    cts.Cancel();
                    throw;
                }
            }

            var lanes = new List<Task>();
            for (int c = 0; c < transfers.Count; c++)
                for (int l = 0; l < lanesPerConnection; l++)
                {
                    WTelegram.Client pc = transfers[c];
                    int connection = c;
                    lanes.Add(Task.Run(() => Lane(pc, connection)));
                }

            try
            {
                await Task.WhenAll(lanes);
                await dest.FlushAsync();
                double seconds = Math.Max(0.001, (DateTime.Now - started).TotalSeconds);
                double mb = (size - first) / (1024.0 * 1024.0);
                _logger.LogInformation("Multi-connection download completed - FileName: {Name}, {SizeMB:F1}MB in {Seconds:F1}s = {Speed:F1} MB/s over {Connections} connections (MB per connection: {PerConnection}). Telegram waits: {Waits} ({WaitSeconds} s), retried parts: {Retries}, parts slower than {Slow} s: {SlowParts}",
                    model.name, mb, seconds, mb / seconds, transfers.Count, string.Join(", ", perConnection.Select(b => (b / (1024.0 * 1024.0)).ToString("F0"))),
                    TelegramThrottleMonitor.Waits - waitsBefore, TelegramThrottleMonitor.WaitSeconds - waitSecondsBefore, Interlocked.Read(ref retries), SlowPartThreshold.TotalSeconds, Interlocked.Read(ref slowParts));
                return null;
            }
            catch (Exception ex)
            {
                // Paused or canceled: it is not a failure to fall back from. The
                // exception may be the cancellation of another lane.
                model.throwIfStopped();
                // Keep what is confirmed (contiguous from the start) and go on
                // from there with one connection.
                long keep = Math.Max(startOffset, Confirmed());
                Exception cause = lanes.Where(t => t.IsFaulted).Select(t => t.Exception.GetBaseException()).FirstOrDefault(e => e is not OperationCanceledException) ?? ex;
                _logger.LogWarning(cause, "Multi-connection download failed, going on with one connection from {OffsetMB:F1}MB - FileName: {Name}", keep / (1024.0 * 1024.0), model.name);
                dest.SetLength(baseOffset + keep);
                dest.Position = baseOffset + keep;
                model._transmitted = keep;
                model.Connections = TransferConnectionInfo.Single(TransferConnectionReasons.Fallback);
                return keep;
            }
        }

        /// <summary>A part slower than this is counted (and logged at debug level).</summary>
        private static readonly TimeSpan SlowPartThreshold = TimeSpan.FromSeconds(10);

        /// <summary>
        /// Sends a file to Telegram (the parts only; the message is sent by the
        /// caller) with several connections when the settings allow it, else
        /// with WTelegram's own upload, and records on the model which
        /// connections it used and why. Returns the input file and whether
        /// several connections sent it.
        /// </summary>
        private async Task<(InputFileBase File, bool Multi)> UploadPartsAsync(Stream file, string fileName, UploadModel um)
        {
            long length = file.CanSeek ? file.Length : -1;
            string blocker = length < 0 ? TransferConnectionReasons.NotSupported : MultiConnectionBlocker(length, upload: true);
            if (blocker == null)
            {
                long start = file.Position;
                try
                {
                    InputFileBase sent = await TryMultiConnectionUploadAsync(file, fileName, um, length - start);
                    if (sent != null)
                        return (sent, true);
                    blocker = TransferConnectionReasons.Unavailable;
                }
                catch (Exception ex) when (ex is not TransferStoppedException && um.state != StateTask.Canceled)
                {
                    _logger.LogWarning(ex, "Multi-connection upload failed, sending {Name} again with one connection", fileName);
                    blocker = TransferConnectionReasons.Fallback;
                }
                // From the start again, with a new file id.
                file.Position = start;
                um._transmitted = 0;
            }
            um.Connections = TransferConnectionInfo.Single(blocker);
            ApplyConfiguredParallelTransfers(client);
            return (await client.UploadFileAsync(new Services.Streams.PausableUploadStream(file, um), fileName, um.ProgressCallback), false);
        }

        /// <summary>
        /// Sends the parts of a file through several pool connections. The file
        /// is read in order (the reads pause with the upload and feed the hash
        /// of CheckHash), and each connection keeps several parts in flight.
        /// Null when the pool is not available (nothing was read).
        /// </summary>
        private async Task<InputFileBase> TryMultiConnectionUploadAsync(Stream file, string fileName, UploadModel um, long length)
        {
            List<WTelegram.Client> connections = await OpenUploadConnectionsAsync(GetConfiguredUploadConnections());
            if (connections.Count < 2)
            {
                _logger.LogWarning("Multi-connection upload not available for {Name}: {Count} pool connection(s) - using one connection", fileName, connections.Count);
                return null;
            }

            int totalParts = (int)Math.Max(1, (length + UPLOAD_PART_SIZE - 1) / UPLOAD_PART_SIZE);
            bool isBig = length > SMALL_UPLOAD_MAX_SIZE;
            long fileId = Random.Shared.NextInt64(long.MinValue, long.MaxValue);
            int perConnection = GetConfiguredParallelTransfers();
            var source = new Services.Streams.PausableUploadStream(file, um);
            var readLock = new SemaphoreSlim(1, 1);
            object progressLock = new object();
            int nextPart = 0;
            long sentBytes = 0;
            long[] perLane = new long[connections.Count];
            using var cts = new CancellationTokenSource();
            DateTime started = DateTime.Now;
            um.Connections = TransferConnectionInfo.Multi(connections.Count);
            _logger.LogInformation("Multi-connection upload - FileName: {Name}, Size: {SizeMB:F2}MB, Connections: {Connections}, Parts in flight per connection: {InFlight}, Premium: {Premium}",
                fileName, length / (1024.0 * 1024.0), connections.Count, perConnection, IsPremiumAccount());

            // The next part of the file, read in order; null at the end.
            async Task<(int Index, byte[] Bytes)?> ReadNext()
            {
                await readLock.WaitAsync(cts.Token);
                try
                {
                    if (nextPart >= totalParts)
                        return null;
                    int index = nextPart;
                    byte[] bytes = new byte[Math.Min(UPLOAD_PART_SIZE, length - (long)index * UPLOAD_PART_SIZE)];
                    int read = 0;
                    while (read < bytes.Length)
                    {
                        int n = await source.ReadAsync(bytes.AsMemory(read), cts.Token);
                        if (n == 0)
                            throw new IOException($"The file ended before the expected size ({(long)index * UPLOAD_PART_SIZE + read} < {length})");
                        read += n;
                    }
                    nextPart++;
                    return (index, bytes);
                }
                finally
                {
                    readLock.Release();
                }
            }

            async Task Send(WTelegram.Client c, int lane, int index, byte[] bytes)
            {
                for (int attempt = 1; ; attempt++)
                {
                    cts.Token.ThrowIfCancellationRequested();
                    try
                    {
                        if (isBig)
                            await c.Upload_SaveBigFilePart(fileId, index, totalParts, bytes);
                        else
                            await c.Upload_SaveFilePart(fileId, index, bytes);
                        break;
                    }
                    catch (Exception) when (attempt < 3 && !cts.IsCancellationRequested)
                    {
                        await Task.Delay(1000 * attempt);
                    }
                }
                Interlocked.Add(ref perLane[lane], bytes.Length);
                lock (progressLock)
                {
                    sentBytes += bytes.Length;
                    // Throws when the upload is canceled, stopping every lane.
                    um.ProgressCallback(sentBytes, length);
                }
            }

            async Task Lane(WTelegram.Client c, int lane)
            {
                try
                {
                    while (!cts.IsCancellationRequested)
                    {
                        var part = await ReadNext();
                        if (part == null)
                            return;
                        await Send(c, lane, part.Value.Index, part.Value.Bytes);
                    }
                }
                catch
                {
                    cts.Cancel();
                    throw;
                }
            }

            var lanes = new List<Task>();
            for (int i = 0; i < connections.Count; i++)
                for (int j = 0; j < perConnection; j++)
                {
                    WTelegram.Client c = connections[i];
                    int lane = i;
                    lanes.Add(Task.Run(() => Lane(c, lane)));
                }
            try
            {
                await Task.WhenAll(lanes);
            }
            catch
            {
                // The first real error, not the cancellations it caused.
                Exception first = lanes.Where(t => t.IsFaulted).Select(t => t.Exception.GetBaseException())
                    .FirstOrDefault(e => e is not OperationCanceledException) ?? lanes.FirstOrDefault(t => t.IsFaulted)?.Exception.GetBaseException();
                if (first is TransferStoppedException || um.state == StateTask.Canceled)
                    throw new TransferStoppedException($"Canceled {fileName}");
                throw first ?? new IOException("The multi-connection upload was interrupted");
            }

            double seconds = Math.Max(0.001, (DateTime.Now - started).TotalSeconds);
            double mb = length / (1024.0 * 1024.0);
            _logger.LogInformation("Multi-connection upload completed - FileName: {Name}, {SizeMB:F1}MB in {Seconds:F1}s = {Speed:F1} MB/s over {Connections} connections (MB per connection: {PerConnection})",
                fileName, mb, seconds, mb / seconds, connections.Count, string.Join(", ", perLane.Select(b => (b / (1024.0 * 1024.0)).ToString("F0"))));
            return isBig
                ? new InputFileBig { id = fileId, parts = totalParts, name = fileName }
                : new TL.InputFile { id = fileId, parts = totalParts, name = fileName };
        }

        /// <summary>
        /// Connections for streaming <paramref name="document"/> ahead of the
        /// reader: the pool when the multi-connection downloads are on and the
        /// file is big enough, else none (one request at a time, as before).
        /// </summary>
        private async Task<List<WTelegram.Client>> StreamingConnectionsAsync(TL.Document document)
        {
            if (MultiConnectionBlocker(document.size, upload: false) != null)
                return new List<WTelegram.Client>();
            var connections = await OpenFileConnectionsAsync(document.dc_id, GetConfiguredDownloadConnections());
            return connections.Count >= 2 ? connections : new List<WTelegram.Client>();
        }

        /// <summary>
        /// Streams <paramref name="limit"/> bytes from <paramref name="offset"/>
        /// with several requests in flight spread over the pool connections,
        /// yielding the chunks in order. Same chunks as the one-at-a-time path.
        /// </summary>
        private async IAsyncEnumerable<byte[]> StreamChunksParallelAsync(TL.Document document, List<WTelegram.Client> connections, long offset, long limit, [EnumeratorCancellation] CancellationToken ct)
        {
            var location = new InputDocumentFileLocation
            {
                id = document.id,
                access_hash = document.access_hash,
                file_reference = document.file_reference,
                thumb_size = ""
            };
            int window = connections.Count * 2;
            long end = offset + limit;
            long next = offset;
            int turn = 0;
            var queue = new Queue<Task<byte[]>>();

            async Task<byte[]> Fetch(WTelegram.Client c, long at)
            {
                for (int attempt = 1; ; attempt++)
                {
                    try
                    {
                        Upload_FileBase resp = await c.Upload_GetFile(location, at, limit: FILESPLITSIZE);
                        if (resp is not Upload_File part)
                            throw new InvalidOperationException("Unexpected file type returned.");
                        return part.bytes;
                    }
                    catch (Exception) when (attempt < 3 && !ct.IsCancellationRequested)
                    {
                        await Task.Delay(500 * attempt);
                    }
                }
            }

            void Fill()
            {
                while (queue.Count < window && next < end && next < document.size)
                {
                    queue.Enqueue(Fetch(connections[turn++ % connections.Count], next));
                    next += FILESPLITSIZE;
                }
            }

            try
            {
                Fill();
                while (queue.Count > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    byte[] bytes = await queue.Dequeue();
                    if (bytes.Length == 0)
                        yield break;
                    yield return bytes;
                    // Telegram returns fewer bytes than requested only at end of file
                    if (bytes.Length < FILESPLITSIZE)
                        yield break;
                    Fill();
                }
            }
            finally
            {
                // Requests still in flight (the reader stopped or seeked): their
                // results are not needed, only observed.
                foreach (Task<byte[]> pending in queue)
                    _ = pending.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            }
        }

        #endregion

        // 2FA password bridge for the QR login flow: WTelegram asks for the
        // password via Config("password") on a background task; the UI is
        // notified through QrPasswordNeeded and supplies the value with
        // ProvideQrLoginPassword, unblocking the pending request.
        private static TaskCompletionSource<string> qrPasswordRequest;
        public static event EventHandler QrPasswordNeeded;

        // True while a QR login runs: only then is the 2FA password asked through
        // the QR bridge. The phone login (client.Login) must get null instead, so
        // that WTelegram returns the "password" step to the web; answering from
        // the bridge there blocked the request until the 5 minute timeout.
        private static volatile bool qrLoginActive;

        /// <summary>The values the WTelegram client asks for through its config callback.</summary>
        public static string LoginConfig(string what, string apiId, string apiHash, string sessionPath, bool qrLogin, Func<string> askQrPassword) => what switch
        {
            "api_id" => apiId,
            "api_hash" => apiHash,
            "session_pathname" => sessionPath,
            "password" => qrLogin ? askQrPassword() : null,
            _ => null
        };

        private static string RequestLoginPassword()
        {
            TaskCompletionSource<string> tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            qrPasswordRequest = tcs;
            try
            {
                QrPasswordNeeded?.Invoke(null, EventArgs.Empty);
            }
            catch (Exception)
            {
            }
            // Blocks the QR login background task, never the UI thread.
            if (!tcs.Task.Wait(TimeSpan.FromMinutes(5)))
                throw new TimeoutException("2FA password was not provided in time");
            return tcs.Task.Result;
        }

        public void ProvideQrLoginPassword(string password)
        {
            qrPasswordRequest?.TrySetResult(password);
        }

        public async Task<User> CallQrGenerator(Action<string> func, CancellationToken ct, bool logoutFirst = false)
        {
            // WTelegramClient 4.4.11+ also passes the QR code expiration time; callers only need the tg:// URL.
            User user;
            qrLoginActive = true;
            try
            {
                user = await client.LoginWithQRCode((url, _expires) => func(url), logoutFirst: logoutFirst, ct: ct);
            }
            finally
            {
                qrLoginActive = false;
            }
            if (user != null)
                await CompleteLogin();
            return user;
        }

        public async Task<User> GetUser()
        {
            return client.User;
        }

        public static void SetSplitSizeGB()
        {
            if (GeneralConfigStatic.config.SplitSize > 0)
            {
                splitSizeGB = GeneralConfigStatic.config.SplitSize;
            } else
            {
                if (client.User.flags.HasFlag(User.Flags.premium))
                {
                    // isPremium = true;
                    splitSizeGB = 4;
                    return;
                }
                splitSizeGB = 2;
            }
        }

        async Task<string> DoLogin(string loginInfo) // (add this method to your code)
        {
            _logger.LogInformation("Starting login process");
            if (client.User == null)
                switch (await client.Login(loginInfo)) // returns which config is needed to continue login
                {
                    case "phone_number":
                        _logger.LogInformation("Login requires phone number");
                        return "phone";
                    case "verification_code":
                        _logger.LogInformation("Login requires verification code");
                        return "vc";
                    case "name":
                        _logger.LogInformation("Login requires name (sign-up)");
                        return "name";    // if sign-up is required (first/last_name)
                    case "password":
                        _logger.LogInformation("Login requires 2FA password");
                        return "pass"; // if user has enabled 2FA
                    default: break;
                }
            return await CompleteLogin();
        }

        /// <summary>
        /// Post-login initialization shared by the interactive login flow and the
        /// QR login flow: loads chats, resolves premium limits and notifies
        /// subscribers.
        /// </summary>
        private async Task<string> CompleteLogin()
        {
            await getAllChats();
            SetSplitSizeGB();
            if (client.User.flags.HasFlag(User.Flags.premium))
            {
                isPremium = true;
                // splitSizeGB = 4;
            }
            _logger.LogInformation("Login successful - User: {UserId}, Premium: {IsPremium}", client.User.id, isPremium);

            sessionReady.TrySetResult();

            // Fire the login event to notify subscribers
            try
            {
                OnUserLoggedIn?.Invoke(this, EventArgs.Empty);
                _logger.LogInformation("OnUserLoggedIn event fired");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error firing OnUserLoggedIn event");
            }

            return "ok";
        }
        /// <summary>
        /// check if channel exist
        /// </summary>
        /// <param name="id">channel Id</param>
        /// <returns>true if exist and false if not exist</returns>
        public bool checkChannelExist(string id)
        {
            return chats == null ? false : chats.chats[Convert.ToInt64(id)] != null;
        }


        public async Task<string> checkAuth(string number, bool isPhone = false)
        {
            // Return early if client is not initialized (setup required)
            if (client == null)
            {
                _logger.LogWarning("checkAuth called but client is null - setup required");
                return "setup_required";
            }

            _logger.LogInformation("Checking authentication - IsPhone: {IsPhone}", isPhone);
            if (client.UserId != 0 && number == null)
            {
                UserData ud = await UserService.getUserDataFromFile();
                if (ud != null)
                {
                    try
                    {
                        _logger.LogInformation("Attempting auto-login with saved user data");
                        return await DoLogin(ud.phone);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Auto-login failed, resetting client");
                        client.Dispose();
                        newClient();
                        return "phone";
                    }

                }
                else
                {
                    // No saved phone (e.g. the session was created via QR login):
                    // try to restore the session directly - Login(null) completes
                    // silently when the stored session is still authorized and
                    // returns the "phone" step otherwise.
                    try
                    {
                        _logger.LogInformation("No saved user data found, attempting session restore");
                        return await DoLogin(null) ?? "phone";
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Session restore without saved user data failed, requesting phone");
                        return "phone";
                    }
                }

            }
            if (isPhone && number != null)
            {
                _logger.LogInformation("Saving new phone number for authentication");
                await UserService.setUserDataToFile(new UserData(number));
            }
            try
            {
                if (number == null)
                    return "phone";
                return await DoLogin(number);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Login failed for number, resetting client");
                client.Dispose();
                newClient();
                return null;
            }

        }

        public async Task sendVerificationCode(string vc)
        {
            await DoLogin(vc);
        }

        // Single automatic restore attempt per process, shared by every caller
        // (startup service and concurrent API requests await the same task). A
        // failed attempt is NOT retried automatically: retrying checkAuth with
        // a saved phone on a revoked session would trigger a new verification
        // code on every call - the interactive (web) login is required then.
        private static Task<bool> autoRestoreTask = null;
        private static readonly object autoRestoreLock = new object();

        public Task<bool> TryRestoreSessionAsync()
        {
            if (client == null)
                return Task.FromResult(false);
            if (client.User != null)
                return Task.FromResult(true);
            // UserId == 0 means the session file holds no authorized user:
            // there is nothing to restore, interactive login is required.
            if (client.UserId == 0)
                return Task.FromResult(false);
            lock (autoRestoreLock)
            {
                autoRestoreTask ??= RestoreSessionAsync();
                return autoRestoreTask;
            }
        }

        private async Task<bool> RestoreSessionAsync()
        {
            try
            {
                _logger.LogInformation("Restoring previous Telegram session automatically");
                string result = await checkAuth(null);
                if (result == "ok")
                {
                    _logger.LogInformation("Telegram session restored automatically");
                    return true;
                }
                _logger.LogWarning("Automatic session restore not completed (result: {Result}) - interactive login required", result);
                return false;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Automatic session restore failed - interactive login required");
                return false;
            }
        }

        public bool checkUserLogin()
        {

            return client.User != null;
        }

        public async Task logOff()
        {
            _logger.LogInformation("User logging off");
            try
            {
                await client.Auth_LogOut();
            }
            catch (Exception ex)
            {
                // A session already closed from another device still has to be
                // cleared here, or the sign-out could never finish.
                _logger.LogWarning(ex, "Telegram refused the sign-out, clearing the local session anyway");
            }
            UserService.deleteUserDataToFile();
            client.Dispose();
            // Start the next login from a fresh session file: the old one keeps the
            // signed-out user id, and the status check would try to restore it.
            string sessionPath = UserService.USERDATAFOLDER + "/WTelegram.session";
            foreach (string path in new[] { sessionPath, sessionPath + ".snapshot" })
            {
                try
                {
                    if (File.Exists(path)) File.Delete(path);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Could not delete the session file {Path}", path);
                }
            }
            chats = null;
            newClient();
            _logger.LogInformation("User logged off successfully");
        }

        public async Task<InvitationInfo?> getInvitationHash(long id)
        {
            var peer = chats.chats[id];
            var invites = await client.Messages_GetExportedChatInvites(peer, client.User);
            if (invites != null && invites.invites.Count() > 0)
            {
                
                if (invites.invites.FirstOrDefault() is ChatInviteExported invi)
                {
                    return buildInvitationInfo(invi);
                }
            }
            var invitation = await client.Messages_ExportChatInvite(peer);
            if(invitation is ChatInviteExported inv)
            {
                return buildInvitationInfo(inv);
            }
            return null;
        }

        private InvitationInfo buildInvitationInfo(ChatInviteExported invi)
        {
            var hash = invi.link.Split("/").LastOrDefault();
            if (hash[0] == '+')
                return new InvitationInfo(hash.Substring(1), invi.link);
            return new InvitationInfo(hash, invi.link);
        }

        public async Task joinChatInvitationHash(string? hash)
        {
            await client.Messages_ImportChatInvite(hash);
        }

        public bool isInChat(long id)
        {
            try
            {
                var _chat = chats.chats[id];
                return true;
            } catch(Exception)
            {
                return false;
            }
        }

        public string getChatName(long id)
        {
            if (chats == null)
                return "";
            var peer = chats.chats[id];
            return peer.Title;
        }

        public bool isMyChat(long id)
        {
            if (chats == null)
                return false;
            var peer = chats.chats[id];
            if (peer is TL.Channel channel)
            {
                // Si es un canal, checkea la propiedad 'creator'
                bool canPost = channel.admin_rights != null;
                return canPost;
            }
            return true;
        }

        public bool isChannelOwner(long id)
        {
            if (chats == null)
                return false;
            var peer = chats.chats[id];
            if (peer is TL.Channel channel)
            {
                return channel.IsActive && channel.flags.HasFlag(TL.Channel.Flags.creator);
            }
            return false;
        }

        public async Task LeaveChannel(long id)
        {
            try
            {
                _logger.LogInformation("Leaving channel with ID: {Id}", id);
                var peer = chats.chats[id];
                if (peer is TL.Channel channel)
                {
                    var inputChannel = new InputChannel(channel.id, channel.access_hash);
                    await client.Channels_LeaveChannel(inputChannel);
                    _logger.LogInformation("Successfully left channel: {Id}", id);
                }
                else
                {
                    throw new Exception("The specified chat is not a channel");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error leaving channel: {Id}", id);
                throw;
            }
        }

        public async Task DeleteChannel(long id)
        {
            try
            {
                _logger.LogInformation("Deleting channel with ID: {Id}", id);
                var peer = chats.chats[id];
                if (peer is TL.Channel channel)
                {
                    if (!channel.flags.HasFlag(TL.Channel.Flags.creator))
                    {
                        throw new Exception("You are not the owner of this channel");
                    }
                    var inputChannel = new InputChannel(channel.id, channel.access_hash);
                    await client.Channels_DeleteChannel(inputChannel);
                    _logger.LogInformation("Successfully deleted channel: {Id}", id);
                }
                else
                {
                    throw new Exception("The specified chat is not a channel");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error deleting channel: {Id}", id);
                throw;
            }
        }

        public (string? name, bool exists) GetChannelInfo(long id)
        {
            try
            {
                if (chats == null || !chats.chats.ContainsKey(id))
                {
                    return (null, false);
                }

                var peer = chats.chats[id];
                if (peer is TL.Channel channel)
                {
                    return (channel.title, true);
                }
                else if (peer is TL.Chat chat)
                {
                    return (chat.title, true);
                }

                return (peer.ToString(), true);
            }
            catch
            {
                return (null, false);
            }
        }

        public async Task<List<ChatViewBase>> GetFouriteChannels(bool mustRefresh = true)
        {

            
            if (mustRefresh)
            {
                favouriteChannels = new List<ChatViewBase>();
                foreach (ChatViewBase cvb in await getAllSavedChats())
                {
                    if (GeneralConfigStatic.config.FavouriteChannels.Contains(cvb.chat.ID))
                    {
                        favouriteChannels.Add(cvb);
                    }
                }
            }
                
            return favouriteChannels;
        }


        public async Task<List<ChatViewBase>> getAllChats()
        {
            if (!checkUserLogin()) return new List<ChatViewBase>();
            List<ChatViewBase> allChats = new List<ChatViewBase>();
            chats = await client.Messages_GetAllChats();
            await GetFouriteChannels();
            foreach (var (id, chat) in chats.chats)
                if (chat.IsActive)
                {
                    ChatViewBase cb = new ChatViewBase();
                    cb.chat = chat;
                    cb.img64 = ""; // Images loaded via /api/channel/image/{id} endpoint
                    allChats.Add(cb);
                }
            return allChats;
        }

        public async Task<List<ChatViewBase>> getAllSavedChats()
        {
            List<ChatViewBase> allChats = new List<ChatViewBase>();
            if (chats == null)
            {
                return await getAllChats();
            }
            foreach (var (id, chat) in chats.chats)
                if (chat.IsActive)
                {
                    ChatViewBase cb = new ChatViewBase();
                    cb.chat = chat;
                    cb.img64 = ""; // Images loaded via /api/channel/image/{id} endpoint
                    allChats.Add(cb);
                }
            return allChats;
        }

        /// <summary>
        /// Gets all chats organized by Telegram folders (dialog filters)
        /// </summary>
        public async Task<ChatsWithFolders> getChatsWithFolders()
        {
            var result = new ChatsWithFolders();

            if (!checkUserLogin()) return result;

            try
            {
                // Get all chats first
                var allChats = await getAllSavedChats();
                var chatDict = allChats.ToDictionary(c => c.chat.ID);
                var chatsInFolders = new HashSet<long>();

                // Get dialog filters (folders)
                var dialogFilters = await client.Messages_GetDialogFilters();

                if (dialogFilters?.filters != null)
                {
                    foreach (var filter in dialogFilters.filters)
                    {
                        ChatFolderView folder = null;
                        InputPeer[] includePeers = null;

                        // Handle regular folders (DialogFilter)
                        if (filter is DialogFilter df)
                        {
                            folder = new ChatFolderView
                            {
                                Id = df.id,
                                Title = df.title?.text ?? df.title?.ToString() ?? "Folder",
                                IconEmoji = df.emoticon ?? "📁"
                            };
                            includePeers = df.include_peers;
                        }
                        // Handle shared folders (DialogFilterChatlist)
                        else if (filter is DialogFilterChatlist dfc)
                        {
                            folder = new ChatFolderView
                            {
                                Id = dfc.id,
                                Title = dfc.title?.text ?? dfc.title?.ToString() ?? "Shared Folder",
                                IconEmoji = dfc.emoticon ?? "🔗"
                            };
                            includePeers = dfc.include_peers;
                        }

                        if (folder != null && includePeers != null)
                        {
                            foreach (var peer in includePeers)
                            {
                                long peerId = peer switch
                                {
                                    InputPeerChannel ipc => ipc.channel_id,
                                    InputPeerChat ipchat => ipchat.chat_id,
                                    InputPeerUser ipu => ipu.user_id,
                                    _ => 0
                                };

                                if (peerId != 0 && chatDict.TryGetValue(peerId, out var chatView))
                                {
                                    folder.Chats.Add(chatView);
                                    chatsInFolders.Add(peerId);
                                }
                            }

                            // Only add folders that have chats
                            if (folder.Chats.Count > 0)
                            {
                                result.Folders.Add(folder);
                            }
                        }
                    }
                }

                // Add ungrouped chats (not in any folder)
                result.UngroupedChats = allChats
                    .Where(c => !chatsInFolders.Contains(c.chat.ID))
                    .ToList();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting chat folders");
                // Fallback: return all chats as ungrouped
                result.UngroupedChats = await getAllSavedChats();
            }

            return result;
        }

        /// <summary>
        /// Preloads channels and configuration at startup if user is logged in.
        /// This ensures channels are available for API calls without requiring UI access first.
        /// </summary>
        public async Task PreloadChannelsAsync()
        {
            if (!checkUserLogin())
            {
                _logger.LogInformation("PreloadChannelsAsync: User not logged in, skipping preload");
                return;
            }

            try
            {
                _logger.LogInformation("PreloadChannelsAsync: Starting channel preload...");

                // Load all channels into cache
                var channels = await getAllChats();
                _logger.LogInformation("PreloadChannelsAsync: Loaded {Count} channels", channels.Count);

                // Also preload folders
                var folders = await getChatsWithFolders();
                _logger.LogInformation("PreloadChannelsAsync: Loaded {FolderCount} folders with {UngroupedCount} ungrouped chats",
                    folders.Folders.Count, folders.UngroupedChats.Count);

                // Preload favourites
                var favourites = await GetFouriteChannels(true);
                _logger.LogInformation("PreloadChannelsAsync: Loaded {Count} favourite channels", favourites.Count);

                _logger.LogInformation("PreloadChannelsAsync: Channel preload completed successfully");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PreloadChannelsAsync: Error preloading channels");
            }
        }

        public async Task<Message> uploadFile(string chatId, Stream file, string fileName, string mimeType = null, UploadModel um = null, string caption = null)
        {
            _logger.LogInformation("Starting file upload - FileName: {FileName}, Size: {SizeMB:F2}MB, ChatId: {ChatId}",
                fileName, file.Length / (1024.0 * 1024.0), chatId);
            um = um ?? new UploadModel();
            um.tis = _tis;

            InputPeer peer = chats.chats[Convert.ToInt64(chatId)];
            um.name = fileName;
            um._size = file.Length;
            um.startDate = DateTime.Now;
            um._transmitted = 0;
            um.CanPause = true;
            um.Rate.Reset();
            um.Connections = null;
            _tis.addToUploadList(um);

            // Not persisted here: this is one Telegram message (a file or one
            // part of a split file). The batch task that calls it persists the
            // resumable state - resuming a single message on its own used to send
            // an unindexed copy to the channel.
            try
            {
                var (inputFile, multi) = await UploadPartsAsync(file, fileName, um);
                Message result;
                try
                {
                    result = await client.SendMediaAsync(peer, caption ?? fileName, inputFile, mimeType);
                }
                catch (RpcException ex) when (multi && ex.Message.StartsWith("FILE_PART", StringComparison.Ordinal))
                {
                    // Telegram did not take the parts sent through several
                    // connections: one connection from now on (the caller retries).
                    multiUploadRejected = true;
                    _logger.LogError(ex, "Telegram refused a file uploaded through several connections ({Error}) - multi-connection uploads are off until the next restart", ex.Message);
                    throw;
                }
                _logger.LogInformation("File upload completed - FileName: {FileName}, MessageId: {MessageId}", fileName, result.id);
                return result;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "File upload failed - FileName: {FileName}, ChatId: {ChatId}", fileName, chatId);
                throw;
            }
        }

        public async Task deleteFile(string chatId, int idMessage)
        {
            _logger.LogInformation("Deleting file from Telegram - ChatId: {ChatId}, MessageId: {MessageId}", chatId, idMessage);
            InputPeer peer = chats.chats[Convert.ToInt64(chatId)];
            await client.DeleteMessages(peer, idMessage);
            _logger.LogInformation("File deleted successfully - MessageId: {MessageId}", idMessage);
        }

        public async Task deleteFiles(string chatId, IReadOnlyList<int> idMessages)
        {
            if (idMessages.Count == 0) return;
            _logger.LogInformation("Deleting {Count} messages from Telegram - ChatId: {ChatId}", idMessages.Count, chatId);
            InputPeer peer = chats.chats[Convert.ToInt64(chatId)];
            // channels.deleteMessages / messages.deleteMessages accept up to 100 ids per call.
            await client.DeleteMessages(peer, idMessages.ToArray());
        }

        public async Task<Message> getMessageFile(string chatId, int idMessage)
        {
            var peer = chats.chats[Convert.ToInt64(chatId)];
            List<InputMessageID> ids = new List<InputMessageID>();
            ids.Add(new InputMessageID { id = idMessage });
            //var mm = await client.Messages_GetMessages(ids.ToArray());
            var mm = await client.GetMessages(peer, ids.ToArray());
            // var mm = await client.Messages_GetHistory(peer, limit: 1);
            // A deleted message comes back as MessageEmpty: report it as null.
            return mm.Messages.FirstOrDefault() as Message;
            //var i = await client.Messages_GetHistory(peer, min_id: idMessage, max_id: idMessage, limit: 1);
            //var ms = await client.GetMessages(peer, ids.ToArray());
            //Message m = (Message)ms.Messages.FirstOrDefault();
            //return m;
        }

        public async Task<List<ChatMessages>> getAllMessages(long id, Boolean onlyFiles = false)
        {
            List<ChatMessages> cm = new List<ChatMessages>();
            InputPeer peer = chats.chats[id];
            for (int offset_id = 0; ;)
            {
                var messages = await client.Messages_GetHistory(peer, offset_id);
                if (messages.Messages.Length == 0) break;
                foreach (MessageBase msgBase in messages.Messages)
                {
                    if (msgBase is Message msg)
                    {
                        ChatMessages cm2 = new ChatMessages();
                        cm2.message = msg;
                        cm2.isDocument = false;
                        if (msg.media is MessageMediaDocument { document: TL.Document document })
                        {
                            cm2.isDocument = true;
                        }
                        if (onlyFiles)
                        {
                            if (cm2.isDocument)
                                cm.Add(cm2);
                        } else
                        {
                            cm2.htmlMessage = client.EntitiesToHtml(msg.message, msg.entities);
                            cm2.user = messages.UserOrChat(msg.From ?? msg.Peer);
                            cm.Add(cm2);
                        }
                            
                        
                    }
                }
                offset_id = messages.Messages[^1].ID;
            }
            return cm;
        }

        public async Task<List<ChatMessages>> getAllMediaMessages(long id, Boolean onlyFiles = false)
        {
            List<ChatMessages> cm = new List<ChatMessages>();
            InputPeer peer = chats.chats[id];
            int size = 100;
            int page = 1;

            var messages = await client.Messages_GetHistory(peer, add_offset: page -1, limit: size);
            if (messages.Messages.Length == 0) return await Task.FromResult(cm);
            foreach (MessageBase msgBase in messages.Messages)
            {
                if (msgBase is Message msg)
                {
                    ChatMessages cm2 = new ChatMessages();
                    cm2.message = msg;
                    cm2.isDocument = false;
                    if (msg.media is MessageMediaDocument { document: TL.Document document })
                    {
                        cm2.isDocument = true;
                    }
                    if (onlyFiles)
                    {
                        if (cm2.isDocument)
                            cm.Add(cm2);
                    }
                    else
                    {
                        cm2.htmlMessage = client.EntitiesToHtml(msg.message, msg.entities);
                        cm2.user = messages.UserOrChat(msg.From ?? msg.Peer);
                        cm.Add(cm2);
                    }
                }
            }

            int totalMessages = messages.Count;
            int gettedMessages = messages.Messages.Length;
            int maxParalellTasks = 50;
            int totalTasks = 0;
            page++;
            List<Task<List<ChatMessages>>> tasks = new List<Task<List<ChatMessages>>>();

            while (gettedMessages < totalMessages)
            {
                int sizeGetted = gettedMessages + size >= totalMessages ? totalMessages - gettedMessages : size;

                tasks.Add(getPaginatedMessagesAsync(peer, page, sizeGetted, onlyFiles));
                page++;
                totalTasks++;
                gettedMessages += sizeGetted;

                if (totalTasks == maxParalellTasks || gettedMessages == totalMessages)
                {
                    var results = await Task.WhenAll(tasks);
                    totalTasks = 0;

                    foreach (var result in results)
                    {
                        cm.AddRange(result);
                    }
                }
            }

            return await Task.FromResult(cm);
        }

        private async Task<List<ChatMessages>> getPaginatedMessagesAsync(InputPeer peer, int page, int size, Boolean onlyFiles = false)
        {
            List<ChatMessages> cm = new List<ChatMessages>();
            var messages = await client.Messages_GetHistory(peer, add_offset: (page - 1) * 100, limit: size);
            if (messages.Messages.Length == 0) return cm;
            foreach (MessageBase msgBase in messages.Messages)
            {
                if (msgBase is Message msg)
                {
                    ChatMessages cm2 = new ChatMessages();
                    cm2.message = msg;
                    cm2.isDocument = false;
                    if (msg.media is MessageMediaDocument { document: TL.Document document })
                    {
                        cm2.isDocument = true;
                    }
                    if (onlyFiles)
                    {
                        if (cm2.isDocument)
                            cm.Add(cm2);
                    }
                    else
                    {
                        cm2.htmlMessage = client.EntitiesToHtml(msg.message, msg.entities);
                        cm2.user = messages.UserOrChat(msg.From ?? msg.Peer);
                        cm.Add(cm2);
                    }


                }
            }
            return cm;
        }

        public async Task<PagedResult<ChatMessages>> getPaginatedMessages(long id, int page, int size, Boolean onlyFiles = false)
        {
            List<ChatMessages> cm = new List<ChatMessages>();
            InputPeer peer = chats.chats[id];

            var messages = await client.Messages_GetHistory(peer, add_offset: (page - 1) * 100, limit: size);
            if (messages.Messages.Length == 0) return await Task.FromResult(new PagedResult<ChatMessages> { Items = cm, TotalCount = messages.Count });
            foreach (MessageBase msgBase in messages.Messages)
            {
                if (msgBase is Message msg)
                {
                    ChatMessages cm2 = new ChatMessages();
                    cm2.message = msg;
                    cm2.isDocument = false;
                    if (msg.media is MessageMediaDocument { document: TL.Document document })
                    {
                        cm2.isDocument = true;
                    }
                    if (onlyFiles)
                    {
                        if (cm2.isDocument)
                            cm.Add(cm2);
                    }
                    else
                    {
                        cm2.htmlMessage = client.EntitiesToHtml(msg.message, msg.entities);
                        cm2.user = messages.UserOrChat(msg.From ?? msg.Peer);
                        cm.Add(cm2);
                    }


                }
            }
            return await Task.FromResult(new PagedResult<ChatMessages> { Items = cm, TotalCount = messages.Count });
        }

        public async Task<List<ChatMessages>> getAllFileMessages(long id, int lastId = 0)
        {
            _logger.LogInformation("Fetching all file messages - ChannelId: {ChannelId}, LastId: {LastId}", id, lastId);
            List<ChatMessages> cm = new List<ChatMessages>();
            InputPeer peer = chats.chats[id];
            for (int offset_id = 0; ;)
            {
                var messages = await client.Messages_GetHistory(peer, offset_id);
                Thread.Sleep(500);
                if (messages.Messages.Length == 0) break;
                foreach (MessageBase msgBase in messages.Messages)
                {
                    if (msgBase is Message msg)
                    {
                        ChatMessages cm2 = new ChatMessages();
                        cm2.htmlMessage = client.EntitiesToHtml(msg.message, msg.entities);
                        cm2.message = msg;

                        cm2.user = messages.UserOrChat(msg.From ?? msg.Peer);
                        cm2.isDocument = false;
                        if (msg.media is MessageMediaDocument { document: TL.Document document })
                        {
                            cm2.isDocument = true;
                        }
                        if (lastId != 0 && lastId == cm2.message.id)
                        {
                            _logger.LogInformation("Reached lastId, returning {Count} messages", cm.Count);
                            return cm;
                        }
                        cm.Add(cm2);
                    }
                }
                offset_id = messages.Messages[^1].ID;
                _logger.LogDebug("Fetching telegram files - OffsetId: {OffsetId}, MessagesCount: {Count}", offset_id, cm.Count);
            }
            _logger.LogInformation("Finished fetching all file messages - Total: {Count}", cm.Count);
            return cm;
        }

        public async Task<List<ChatMessages>> getChatHistory(long id, int limit = 30, int addOffset = 0)
        {
            List<ChatMessages> cm = new List<ChatMessages>();
            var peer = chats.chats[id];

            var mess = await client.Messages_GetHistory(peer, limit: limit, add_offset: addOffset);
            //foreach(var m in mess.Messages)
            //{
            //    if(m is Message msg)
            //    {
            //        msg = TL.HtmlText.EntitiesToHtml(client, msg.message, msg.
            //    }
            //}
            foreach (MessageBase mb in mess.Messages)
            {
                if (mb is Message msg)
                {
                    ChatMessages cm2 = new ChatMessages();
                    cm2.htmlMessage = client.EntitiesToHtml(msg.message, msg.entities);
                    cm2.message = msg;

                    cm2.user = mess.UserOrChat(mb.From ?? mb.Peer);
                    cm2.isDocument = false;
                    if (msg.media is MessageMediaDocument { document: TL.Document document })
                    {
                        cm2.isDocument = true;
                    }

                    cm.Add(cm2);
                }

            }

            return cm;
        }

        public async Task<ChatMessagesPage> getChatWindow(long id, ChatWindow window, int? topicId = null)
        {
            InputPeer peer = chats.chats[id];
            (int offsetId, int addOffset) = window.ToTelegram();
            // The history of a topic is the "thread" of its first message.
            var answer = topicId is int topic
                ? await client.Messages_GetReplies(peer, topic, offset_id: offsetId, add_offset: addOffset, limit: window.Limit)
                : await client.Messages_GetHistory(peer, offset_id: offsetId, add_offset: addOffset, limit: window.Limit);
            return ToPage(answer, window.Contains);
        }

        public async Task<ChatMessagesPage> searchChatMessages(long id, string query, ChatMessageKind? kind, int offsetId, int limit, int? topicId = null)
        {
            InputPeer peer = chats.chats[id];
            return ToPage(await client.Messages_Search(peer, query ?? string.Empty, kind is ChatMessageKind k ? FilterOf(k) : null, offset_id: offsetId, limit: limit, top_msg_id: topicId), _ => true);
        }

        public bool isForum(long id) =>
            chats?.chats != null && chats.chats.TryGetValue(id, out ChatBase chat) && Models.Api.ApiChannelDto.IsForumChat(chat);

        public async Task<IReadOnlyList<ChatTopic>> getChatTopics(long id)
        {
            ChatBase chat = chats.chats[id];
            if (!Models.Api.ApiChannelDto.IsForumChat(chat)) return Array.Empty<ChatTopic>();
            List<ChatTopic> topics = new List<ChatTopic>();
            DateTime offsetDate = default;
            int offsetId = 0, offsetTopic = 0;
            // Telegram gives at most 100 a page; a group rarely has more than a few.
            for (int page = 0; page < 20; page++)
            {
                Messages_ForumTopics answer = await client.Messages_GetForumTopics(chat, offset_date: offsetDate, offset_id: offsetId, offset_topic: offsetTopic, limit: 100);
                ForumTopic[] got = answer.topics.OfType<ForumTopic>().ToArray();
                foreach (ForumTopic t in got)
                {
                    MessageBase last = answer.messages.FirstOrDefault(m => m.ID == t.top_message);
                    topics.Add(new ChatTopic(t.id, t.title, t.icon_color, last?.Date ?? t.date,
                        t.flags.HasFlag(ForumTopic.Flags.pinned), t.flags.HasFlag(ForumTopic.Flags.closed), t.flags.HasFlag(ForumTopic.Flags.hidden)));
                }
                if (answer.topics.Length == 0 || topics.Count >= answer.count) break;
                ForumTopic tail = got.LastOrDefault();
                if (tail == null) break;
                offsetTopic = tail.id;
                offsetId = tail.top_message;
                offsetDate = answer.messages.FirstOrDefault(m => m.ID == tail.top_message)?.Date ?? tail.date;
            }
            return topics
                .GroupBy(t => t.Id).Select(g => g.First())
                .OrderByDescending(t => t.Pinned).ThenByDescending(t => t.LastMessageDate)
                .ToList();
        }

        public async Task<IReadOnlyDictionary<ChatMessageKind, int>> countChatMessages(long id, int? topicId = null)
        {
            InputPeer peer = chats.chats[id];
            ChatMessageKind[] kinds = Enum.GetValues<ChatMessageKind>();
            Messages_SearchCounter[] counters = await client.Messages_GetSearchCounters(peer, kinds.Select(FilterOf).ToArray(), top_msg_id: topicId);
            Dictionary<ChatMessageKind, int> counts = new Dictionary<ChatMessageKind, int>();
            foreach (ChatMessageKind kind in kinds)
            {
                Messages_SearchCounter counter = counters.FirstOrDefault(c => c.filter?.GetType() == FilterOf(kind).GetType());
                if (counter != null) counts[kind] = counter.count;
            }
            return counts;
        }

        public async Task<IReadOnlyList<Message>> getMessagesById(long id, IReadOnlyList<int> ids)
        {
            InputPeer peer = chats.chats[id];
            List<Message> found = new List<Message>();
            foreach (int[] batch in ids.Distinct().Chunk(Services.Api.MessageDownloads.BatchSize))
            {
                var answer = await client.GetMessages(peer, batch.Select(i => (InputMessage)new InputMessageID { id = i }).ToArray());
                found.AddRange(answer.Messages.OfType<Message>());
            }
            return found;
        }

        private static MessagesFilter FilterOf(ChatMessageKind kind) => kind switch
        {
            ChatMessageKind.Photos => new InputMessagesFilterPhotos(),
            ChatMessageKind.Videos => new InputMessagesFilterVideo(),
            ChatMessageKind.Documents => new InputMessagesFilterDocument(),
            ChatMessageKind.Audio => new InputMessagesFilterMusic(),
            ChatMessageKind.Voice => new InputMessagesFilterRoundVoice(),
            ChatMessageKind.Gifs => new InputMessagesFilterGif(),
            ChatMessageKind.Links => new InputMessagesFilterUrl(),
            _ => new InputMessagesFilterPhotoVideo()
        };

        private static ChatMessagesPage ToPage(Messages_MessagesBase answer, Func<int, bool> contains) => new ChatMessagesPage
        {
            Total = answer.Count,
            Ids = answer.Messages.Select(m => m.ID).Where(contains).ToList(),
            Messages = answer.Messages.OfType<Message>().Where(m => contains(m.id)).Select(m => new ChatMessages
            {
                message = m,
                user = answer.UserOrChat(m.From ?? m.Peer),
                isDocument = m.media is MessageMediaDocument { document: TL.Document }
            }).ToList()
        };

        public async Task<string> getPhotoThumb(ChatBase chat)
        {
            MemoryStream ms = new MemoryStream();
            if (await client.DownloadProfilePhotoAsync(chat, ms, false, true) != 0)
            {
                return Convert.ToBase64String(ms.ToArray());
            };
            return "";

        }

        public async Task<byte[]?> DownloadChannelPhoto(long channelId)
        {
            if (!checkUserLogin() || chats == null) return null;

            if (chats.chats.TryGetValue(channelId, out var chat) && chat.Photo != null)
            {
                using var ms = new MemoryStream();
                // big=true for full resolution, miniThumb=false to avoid tiny thumbnail
                if (await client.DownloadProfilePhotoAsync(chat, ms, big: true, miniThumb: false) != 0)
                {
                    return ms.ToArray();
                }
            }
            return null;
        }

        public async Task<string> downloadPhotoThumb(Photo thumb)
        {
            MemoryStream ms = new MemoryStream();
            if (await client.DownloadFileAsync(thumb, ms) != 0)
            {
                return $"data:image/jpeg;base64,{Convert.ToBase64String(ms.ToArray())}";
            };
            return "";

        }

        public async Task<byte[]?> downloadMessageThumb(Message message)
        {
            // Same download as downloadPhotoThumb, but of a small size (photos)
            // or of the embedded preview (videos and other documents) and as
            // raw JPEG bytes so the API can cache it on disk.
            using MemoryStream ms = new MemoryStream();
            switch (message?.media)
            {
                case MessageMediaPhoto { photo: Photo photo }:
                    {
                        PhotoSizeBase? size = Services.Api.ThumbnailSizePicker.Pick(photo.sizes, s => s.Type);
                        if (size == null) return null;
                        await client.DownloadFileAsync(photo, ms, size);
                        break;
                    }
                case MessageMediaDocument { document: TL.Document document } when document.thumbs != null:
                    {
                        PhotoSizeBase? size = Services.Api.ThumbnailSizePicker.Pick(document.thumbs, s => s.Type);
                        if (size == null) return null;
                        await client.DownloadFileAsync(document, ms, size);
                        break;
                    }
                default:
                    return null;
            }
            return ms.Length > 0 ? ms.ToArray() : null;
        }

        public async Task AddFavouriteChannel(long id)
        {
            if (!GeneralConfigStatic.config.FavouriteChannels.Contains(id))
            {
                GeneralConfigStatic.AddFavouriteChannel(id);
                await GeneralConfigStatic.SaveChanges(_db, GeneralConfigStatic.config);
                await GetFouriteChannels();
            }
        }

        public async Task RemoveFavouriteChannel(long id)
        {
            if (GeneralConfigStatic.config.FavouriteChannels.Contains(id))
            {
                GeneralConfigStatic.DeleteFavouriteChannel(id);
                await GeneralConfigStatic.SaveChanges(_db, GeneralConfigStatic.config);
                await GetFouriteChannels();
            }
        }

        public async Task AddHiddenChannel(long id)
        {
            if (!GeneralConfigStatic.config.HiddenChannels.Contains(id))
            {
                GeneralConfigStatic.AddHiddenChannel(id);
                await GeneralConfigStatic.SaveChanges(_db, GeneralConfigStatic.config);
            }
        }

        public async Task RemoveHiddenChannel(long id)
        {
            if (GeneralConfigStatic.config.HiddenChannels.Contains(id))
            {
                GeneralConfigStatic.DeleteHiddenChannel(id);
                await GeneralConfigStatic.SaveChanges(_db, GeneralConfigStatic.config);
            }
        }

        public async Task<List<ChatViewBase>> GetHiddenChannels()
        {
            var hidden = GeneralConfigStatic.config.HiddenChannels ?? new List<long>();
            return (await getAllSavedChats()).Where(x => hidden.Contains(x.chat.ID)).ToList();
        }
        public async Task<Byte[]> DownloadFileStream(Message message, long offset, int limit)
        {
            _logger.LogDebug("DownloadFileStream - Offset: {Offset}, Limit: {Limit}", offset, limit);
            int totalLimit = limit;
            long currentOffset = offset;

            if (message is Message msg && msg.media is MessageMediaDocument doc)
            {
                try
                {
                    using (var memoryStream = new MemoryStream())
                    {
                        // Big file and multi-connection mode on: the parts of the
                        // range in parallel over the pool, same bytes as below.
                        if (totalLimit > FILESPLITSIZE && doc.document is TL.Document document)
                        {
                            var connections = await StreamingConnectionsAsync(document);
                            if (connections.Count > 0)
                            {
                                long whole = ((long)totalLimit + FILESPLITSIZE - 1) / FILESPLITSIZE * FILESPLITSIZE;
                                await foreach (byte[] chunk in StreamChunksParallelAsync(document, connections, currentOffset, whole, CancellationToken.None))
                                    memoryStream.Write(chunk, 0, chunk.Length);
                                return memoryStream.ToArray();
                            }
                        }
                        while (totalLimit > 0)
                        {
                            int totalDownloadBytes = FILESPLITSIZE;
                            if (totalLimit >= FILESPLITSIZE)
                            {
                                totalDownloadBytes = FILESPLITSIZE;

                            }
                            else
                            {
                                totalDownloadBytes = FILESPLITSIZE;
                            }

                            InputDocument inputFile = doc.document;
                            var location = new InputDocumentFileLocation
                            {
                                id = inputFile.id,
                                access_hash = inputFile.access_hash,
                                file_reference = inputFile.file_reference,
                                thumb_size = ""
                            };

                            Upload_FileBase file = null;
                            try
                            {
                                file = await client.Upload_GetFile(location, currentOffset, limit: totalDownloadBytes);
                            }
                            catch (RpcException ex) when (ex.Code == 303 && ex.Message == "FILE_MIGRATE_X")
                            {
                                var dcClient = await client.GetClientForDC(-ex.X, true);
                                file = await dcClient.Upload_GetFile(location, currentOffset, limit: totalDownloadBytes);
                            }
                            catch (RpcException ex) when (ex.Code == 400 && ex.Message == "OFFSET_INVALID")
                            {
                                _logger.LogError(ex, "OFFSET_INVALID - CurrentOffset: {Offset}, TotalLimit: {Limit}", currentOffset, totalLimit);
                                throw;
                            }
                            catch (Exception ex)
                            {
                                _logger.LogError(ex, "Download Error - CurrentOffset: {Offset}, TotalLimit: {Limit}", currentOffset, totalLimit);
                                throw;
                            }

                            if (file is Upload_File uploadFile)
                            {
                                var fileBytes = uploadFile.bytes;
                                memoryStream.Write(fileBytes, 0, fileBytes.Length);
                                currentOffset += (totalDownloadBytes);
                                totalLimit -= (totalDownloadBytes);
                                continue;
                            }
                            throw new InvalidOperationException("Unexpected file type returned.");
                        }

                        return memoryStream.ToArray();
                    }
                }
                catch
                {
                    throw new InvalidOperationException("Unexpected file type returned.");
                }
            }

            throw new ArgumentException("Invalid message or media type.");
        }

        /// <summary>
        /// Streams a byte range from Telegram in 512KB chunks, yielding each chunk as it
        /// arrives instead of buffering the whole range in memory. Offset must be 4KB-aligned
        /// (callers align to 512KB). Stops early if Telegram signals end of file.
        /// </summary>
        public async IAsyncEnumerable<byte[]> DownloadFileStreamChunks(Message message, long offset, long limit, [EnumeratorCancellation] CancellationToken ct = default)
        {
            _logger.LogDebug("DownloadFileStreamChunks - Offset: {Offset}, Limit: {Limit}", offset, limit);

            if (message is not Message msg || msg.media is not MessageMediaDocument doc)
                throw new ArgumentException("Invalid message or media type.");

            if (doc.document is TL.Document document)
            {
                var connections = await StreamingConnectionsAsync(document);
                if (connections.Count > 0)
                {
                    await foreach (byte[] chunk in StreamChunksParallelAsync(document, connections, offset, limit, ct))
                        yield return chunk;
                    yield break;
                }
            }

            InputDocument inputFile = doc.document;
            long currentOffset = offset;
            long remaining = limit;

            while (remaining > 0)
            {
                ct.ThrowIfCancellationRequested();

                var location = new InputDocumentFileLocation
                {
                    id = inputFile.id,
                    access_hash = inputFile.access_hash,
                    file_reference = inputFile.file_reference,
                    thumb_size = ""
                };

                Upload_FileBase file;
                try
                {
                    file = await client.Upload_GetFile(location, currentOffset, limit: FILESPLITSIZE);
                }
                catch (RpcException ex) when (ex.Code == 303 && ex.Message == "FILE_MIGRATE_X")
                {
                    var dcClient = await client.GetClientForDC(-ex.X, true);
                    file = await dcClient.Upload_GetFile(location, currentOffset, limit: FILESPLITSIZE);
                }

                if (file is not Upload_File uploadFile)
                    throw new InvalidOperationException("Unexpected file type returned.");

                if (uploadFile.bytes.Length == 0)
                    yield break;

                yield return uploadFile.bytes;

                currentOffset += uploadFile.bytes.Length;
                remaining -= uploadFile.bytes.Length;

                // Telegram returns fewer bytes than requested only at end of file
                if (uploadFile.bytes.Length < FILESPLITSIZE)
                    yield break;
            }
        }

        public async Task<Stream> DownloadFileAndReturn(ChatMessages message, Stream ms = null, string fileName = null, string folder = null, DownloadModel model = null)
        {
            if (model == null)
            {
                model = new DownloadModel();
                model.tis = _tis;
            }

            model.m = message;
            model.channel = message.user;

            if (message.message.media is MessageMediaDocument { document: TL.Document document })
            {

                model._transmitted = 0;
                model._size = document.size;
                var filename = fileName ?? document.Filename;
                filename ??= $"{document.id}.{document.mime_type[(document.mime_type.IndexOf('/') + 1)..]}";
                if (model.name == null)
                    model.name = filename;
                _logger.LogInformation("Starting document download - FileName: {FileName}, Size: {SizeMB:F2}MB", filename, document.size / (1024.0 * 1024.0));
                MemoryStream dest = new MemoryStream();
                // File-manager download tasks land here with a FileStream target,
                // which supports positional writes for multi-connection mode.
                await DownloadDocumentAsync(document, ms ?? dest, model);
                _logger.LogInformation("Document download completed - FileName: {FileName}", filename);
                return ms ?? dest;
            }
            else if (message.message.media is MessageMediaPhoto { photo: Photo photo })
            {
                var filename = $"{photo.id}.jpg";
                if (File.Exists(Path.Combine(Environment.CurrentDirectory!, "wwwroot", "img", "telegram", filename)))
                {
                    _logger.LogDebug("Photo already exists locally - FileName: {FileName}", filename);
                    return null;
                }
                _logger.LogInformation("Starting photo download - FileName: {FileName}", filename);
                MemoryStream dest = new MemoryStream();
                var type = await client.DownloadFileAsync(photo, ms ?? dest, (PhotoSizeBase)null, model.ProgressCallback);
                dest.Close();
                _logger.LogInformation("Photo download completed - FileName: {FileName}", filename);
                return ms ?? dest;
            }
            return null;
        }

        public async Task<Stream> DownloadFileAndReturnWithOffset(ChatMessages message, Stream ms = null, string fileName = null, string folder = null, DownloadModel model = null, long offset = 0)
        {
            if (model == null)
            {
                model = new DownloadModel();
                model.tis = _tis;
            }

            model.m = message;
            model.channel = message.user;

            if (message.message.media is MessageMediaDocument { document: TL.Document document })
            {
                model._size = document.size;
                model._transmitted = offset;
                var filename = fileName ?? document.Filename;
                filename ??= $"{document.id}.{document.mime_type[(document.mime_type.IndexOf('/') + 1)..]}";
                if (model.name == null)
                    model.name = filename;

                _logger.LogInformation("Starting document download with offset - FileName: {FileName}, Size: {SizeMB:F2}MB, Offset: {Offset}",
                    filename, document.size / (1024.0 * 1024.0), offset);

                // A resume goes on from the bytes on disk, also with several
                // connections when the settings allow it.
                Stream targetStream = ms ?? new MemoryStream();
                await DownloadDocumentAsync(document, targetStream, model, offset);
                _logger.LogInformation("Document download with offset completed - FileName: {FileName}, From: {Offset}", filename, offset);
                return targetStream;
            }
            else if (message.message.media is MessageMediaPhoto { photo: Photo photo })
            {
                _logger.LogInformation("Photo download (no resume support) - PhotoId: {PhotoId}", photo.id);
                var filename = $"{photo.id}.jpg";
                MemoryStream dest = new MemoryStream();
                var type = await client.DownloadFileAsync(photo, ms ?? dest, (PhotoSizeBase)null, model.ProgressCallback);
                dest.Close();
                return ms ?? dest;
            }

            return null;
        }

        public async Task<string> DownloadFile(ChatMessages message, string fileName = null, string folder = null, DownloadModel model = null, bool shouldAddToList = false)
        {
            if (model == null)
            {
                model = new DownloadModel();
                model.tis = _tis;
                model.startDate = DateTime.Now;
            }

            model.m = message;
            model.channel = message.user;

            if (message.message.media is MessageMediaDocument { document: TL.Document document })
            {
                model._transmitted = 0;
                model._size = document.size;
                var filename = fileName ?? document.Filename;
                filename ??= $"{document.id}.{document.mime_type[(document.mime_type.IndexOf('/') + 1)..]}";
                model.name = filename;
                if (shouldAddToList)
                    _tis.addToDownloadList(model);
                _logger.LogInformation("Starting file download to disk - FileName: {FileName}, Size: {SizeMB:F2}MB", filename, document.size / (1024.0 * 1024.0));
                using var dest = new FileStream($"{Path.Combine(folder != null ? folder : Path.Combine(Environment.CurrentDirectory, "local", "temp"), filename)}", FileMode.Create, FileAccess.Write);
                await DownloadDocumentAsync(document, dest, model);
                _logger.LogInformation("File download to disk completed - FileName: {FileName}", filename);
            }
            else if (folder != null && message.message.media is MessageMediaPhoto { photo: Photo wanted })
            {
                // Saved where it was asked for; without a folder it goes to the image cache below.
                var filename = fileName ?? $"{wanted.id}.jpg";
                model.name = filename;
                model._transmitted = 0;
                model._size = wanted.LargestPhotoSize?.FileSize ?? 0;
                if (shouldAddToList)
                    _tis.addToDownloadList(model);
                using var dest = new FileStream(Path.Combine(folder, filename), FileMode.Create, FileAccess.Write);
                await client.DownloadFileAsync(wanted, dest, progress: model.ProgressCallback);
                return filename;
            }
            else if (message.message.media is MessageMediaPhoto { photo: Photo photo })
            {
                var filename = $"{photo.id}.jpg";
                if (File.Exists(Path.Combine(Environment.CurrentDirectory!, "wwwroot", "img", "telegram", filename)))
                {
                    _logger.LogDebug("Photo already exists - FileName: {FileName}", filename);
                    return filename;
                }
                _logger.LogInformation("Starting photo download to disk - FileName: {FileName}", filename);
                using var dest = new FileStream($"{Path.Combine(Environment.CurrentDirectory!, "wwwroot", "img", "telegram", filename)}", FileMode.Create, FileAccess.Write);
                var type = await client.DownloadFileAsync(photo, dest, progress: model.ProgressCallback);
                dest.Close();
                _logger.LogInformation("Photo download to disk completed - FileName: {FileName}", filename);
                if (type is not Storage_FileType.unknown and not Storage_FileType.partial)
                {
                    File.Move(Path.Combine(Environment.CurrentDirectory!, "wwwroot", "img", "telegram", filename), Path.Combine(Environment.CurrentDirectory!, "wwwroot", "img", "telegram", $"{photo.id}.{type}"), true);
                    filename = $"{photo.id}.{type}";
                }
                return filename;
            }
            return null;
        }

        /// <summary>
        /// Optimized method to get all media files from a channel using Messages_Search with filters.
        /// This is much faster than iterating through all messages because Telegram's servers do the filtering.
        /// </summary>
        /// <param name="id">Channel ID</param>
        /// <param name="lastId">Only get messages with ID greater than this (for incremental updates)</param>
        /// <param name="options">Options specifying which media types to fetch</param>
        /// <returns>List of documents found in the channel</returns>
        public async Task<List<TelegramChatDocuments>> searchAllChannelFiles(long id, int lastId = 0, Models.RefreshChannelOptions? options = null)
        {
            options ??= new Models.RefreshChannelOptions();
            List<RefreshFilter> filters = options.SelectedFilters();

            // The selected filters run concurrently; results are merged in filter
            // order with the earlier filter winning a duplicate id.
            var phaseResults = await Task.WhenAll(filters.Select(f =>
                searchChannelFilter(id, f, lastId, new RefreshFilterProgress(f), CancellationToken.None)));
            return Services.ChannelRefreshPlanner.MergePhaseResults(phaseResults);
        }

        /// <summary>
        /// Every message of one media filter newer than <paramref name="floor"/>
        /// (all of them when 0), newest first, through Telegram's server-side
        /// Messages_Search. Reports each page to <paramref name="progress"/> and
        /// checks <paramref name="cancellationToken"/> between pages.
        /// </summary>
        public Task<IReadOnlyList<TelegramChatDocuments>> searchChannelFilter(long id, RefreshFilter filter, int floor, RefreshFilterProgress progress, CancellationToken cancellationToken)
        {
            ChatBase chat = chats.chats[id];
            InputPeer peer = chat;
            // A group with topics: every file keeps the topic it was sent to.
            bool forum = Models.Api.ApiChannelDto.IsForumChat(chat);
            Func<Message, TelegramChatDocuments> Topic(Func<Message, TelegramChatDocuments> map) => msg =>
            {
                TelegramChatDocuments doc = map(msg);
                if (doc != null) doc.topicId = Services.ChannelRefreshPlanner.TopicOf(msg, forum);
                return doc;
            };
            return filter switch
            {
                RefreshFilter.Documents => SearchFilter<InputMessagesFilterDocument>(peer, filter, floor, progress, cancellationToken, Topic(MapDocument)),
                RefreshFilter.Audio => SearchFilter<InputMessagesFilterMusic>(peer, filter, floor, progress, cancellationToken, Topic(MapAudio)),
                RefreshFilter.Video => SearchFilter<InputMessagesFilterVideo>(peer, filter, floor, progress, cancellationToken, Topic(MapVideo)),
                RefreshFilter.Photos => SearchFilter<InputMessagesFilterPhotos>(peer, filter, floor, progress, cancellationToken, Topic(MapPhoto)),
                _ => throw new ArgumentOutOfRangeException(nameof(filter))
            };
        }

        private static readonly TimeSpan SearchPageDelay = TimeSpan.FromMilliseconds(100);
        private static readonly TimeSpan SlowSearchPage = TimeSpan.FromSeconds(5);

        private async Task<IReadOnlyList<TelegramChatDocuments>> SearchFilter<TFilter>(
            InputPeer peer, RefreshFilter filter, int floor, RefreshFilterProgress progress,
            CancellationToken cancellationToken, Func<Message, TelegramChatDocuments> map)
            where TFilter : MessagesFilter, new()
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            List<TelegramChatDocuments> results = new List<TelegramChatDocuments>();
            HashSet<int> seen = new HashSet<int>();
            int totalCount = 0;
            int fetchedCount = 0;
            int batchNumber = 0;
            string label = filter.ToKey();
            TimeSpan pageDelay = SearchPageDelay;
            _logger.LogInformation("Refresh search {Filter}: from message {Floor} ({Mode})", label, floor, floor > 0 ? "incremental" : "full scan");

            for (int offset_id = 0; ;)
            {
                cancellationToken.ThrowIfCancellationRequested();
                batchNumber++;
                var pageWatch = System.Diagnostics.Stopwatch.StartNew();
                int pageOffset = offset_id;
                var searchResult = await Services.TelegramRetry.RunAsync(
                    () => client.Messages_Search<TFilter>(peer: peer, q: "", offset_id: pageOffset, limit: 100),
                    progress.SetWaiting, cancellationToken, _logger);
                // Telegram held the page back (a short FLOOD_WAIT is waited for inside
                // the client, unseen): ask more slowly from here on.
                if (pageWatch.Elapsed > SlowSearchPage)
                    pageDelay = TimeSpan.FromMilliseconds(Math.Clamp(pageDelay.TotalMilliseconds * 2, 500, 2000));

                if (searchResult.Messages.Length == 0) break;

                if (totalCount == 0)
                    totalCount = searchResult.Count;

                bool reachedFloor = false;
                int pageFetched = 0;
                foreach (var msg in searchResult.Messages.OfType<Message>())
                {
                    // Incremental: everything at or below the mark is indexed already.
                    if (floor > 0 && msg.id <= floor)
                    {
                        reachedFloor = true;
                        break;
                    }
                    pageFetched++;
                    if (!seen.Add(msg.id)) continue;

                    TelegramChatDocuments doc = map(msg);
                    if (doc != null)
                        results.Add(doc);
                }
                fetchedCount += pageFetched;
                progress.ReportPage(pageFetched, totalCount);
                _logger.LogDebug("Refresh search {Filter}: page {Batch}, fetched {Fetched}/{Total}, kept {Kept}",
                    label, batchNumber, fetchedCount, totalCount, results.Count);

                if (reachedFloor) break;

                offset_id = searchResult.Messages[^1].ID;

                // Small delay to avoid rate limiting; also a cancellation point.
                await Task.Delay(pageDelay, cancellationToken);
            }

            _logger.LogInformation("Refresh search {Filter}: {Count} files from {Fetched} messages in {Ms} ms",
                label, results.Count, fetchedCount, sw.ElapsedMilliseconds);
            return results;
        }

        private static DateTime ModifiedDate(Message msg) => msg.edit_date < msg.date ? msg.date : msg.edit_date;

        private static TelegramChatDocuments MapDocument(Message msg)
        {
            if (msg.media is MessageMediaDocument mediaDoc && mediaDoc.document is TL.Document doc
                && !string.IsNullOrEmpty(doc.Filename))
            {
                return new TelegramChatDocuments
                {
                    id = msg.id,
                    documentType = DocumentType.Document,
                    name = doc.Filename,
                    fileSize = doc.size,
                    extension = Path.GetExtension(doc.Filename),
                    creationDate = msg.date,
                    modifiedDate = ModifiedDate(msg)
                };
            }
            return null;
        }

        private static TelegramChatDocuments MapAudio(Message msg)
        {
            if (msg.media is MessageMediaDocument mediaDoc && mediaDoc.document is TL.Document doc)
            {
                string filename = doc.Filename;
                // If no filename, create one from audio attributes
                if (string.IsNullOrEmpty(filename))
                {
                    var audioAttr = doc.attributes.OfType<TL.DocumentAttributeAudio>().FirstOrDefault();
                    if (audioAttr != null)
                    {
                        filename = !string.IsNullOrEmpty(audioAttr.title)
                            ? $"{audioAttr.performer} - {audioAttr.title}.mp3"
                            : $"audio_{doc.id}.mp3";
                    }
                    else
                    {
                        filename = $"audio_{doc.id}.mp3";
                    }
                }

                return new TelegramChatDocuments
                {
                    id = msg.id,
                    documentType = DocumentType.Audio,
                    name = filename,
                    fileSize = doc.size,
                    extension = Path.GetExtension(filename),
                    creationDate = msg.date,
                    modifiedDate = ModifiedDate(msg)
                };
            }
            return null;
        }

        private static TelegramChatDocuments MapVideo(Message msg)
        {
            if (msg.media is MessageMediaDocument mediaDoc && mediaDoc.document is TL.Document doc)
            {
                string filename = doc.Filename;
                if (string.IsNullOrEmpty(filename))
                    filename = $"video_{doc.id}.mp4";

                return new TelegramChatDocuments
                {
                    id = msg.id,
                    documentType = DocumentType.Video,
                    name = filename,
                    fileSize = doc.size,
                    extension = Path.GetExtension(filename),
                    creationDate = msg.date,
                    modifiedDate = ModifiedDate(msg)
                };
            }
            return null;
        }

        private static TelegramChatDocuments MapPhoto(Message msg)
        {
            if (msg.media is MessageMediaPhoto mediaPhoto && mediaPhoto.photo is Photo photo)
            {
                return new TelegramChatDocuments
                {
                    id = msg.id,
                    documentType = DocumentType.Photo,
                    name = $"{photo.id}.jpg",
                    fileSize = photo.LargestPhotoSize?.FileSize ?? 0,
                    extension = ".jpg",
                    creationDate = msg.date,
                    modifiedDate = ModifiedDate(msg)
                };
            }
            return null;
        }

        public async Task<TL.Channel?> CreateChannel(string title, string about)
        {
            try
            {
                _logger.LogInformation("Creating channel with title: {Title}", title);

                // Create a new channel (broadcast = true for channel, false for megagroup/supergroup)
                var updates = await client.Channels_CreateChannel(
                    title: title,
                    about: about,
                    broadcast: true,  // true = channel, false = megagroup
                    megagroup: false,
                    for_import: false
                );

                // Extract the created channel from the updates
                if (updates is Updates updatesObj)
                {
                    var channel = updatesObj.chats.Values.OfType<TL.Channel>().FirstOrDefault();
                    if (channel != null)
                    {
                        _logger.LogInformation("Channel created successfully: {ChannelId} - {Title}", channel.ID, channel.Title);

                        // Refresh the chat list to include the new channel
                        chats = null;
                        await getAllChats();

                        return channel;
                    }
                }

                _logger.LogWarning("Channel creation returned unexpected result type");
                return null;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating channel: {Title}", title);
                throw;
            }
        }
    }
}
