using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using TelegramDownloader.Models.Mobile;

namespace TelegramDownloader.Controllers.Mobile
{
    /// <summary>
    /// Información del servidor para clientes móviles: versión y funcionalidades opcionales
    /// disponibles, para que el cliente active o desactive opciones según el servidor.
    /// </summary>
    [Route("api/mobile")]
    [ApiController]
    [Produces("application/json")]
    [Tags("Info")]
    public class MobileInfoController : ControllerBase
    {
        /// <summary>Versión del contrato de la API móvil.</summary>
        public const int ApiVersion = 1;

        /// <summary>Identificadores de las funcionalidades opcionales soportadas por este servidor.</summary>
        public static readonly IReadOnlyList<string> Features = new[]
        {
            "playlist.bulkAdd",      // POST /api/mobile/playlists/{id}/tracks/bulk
            "search.global",         // GET  /api/mobile/search
            "channels.refresh",      // POST /api/v1/channels/{id}/refresh
            "channels.refreshProgress", // GET  /api/v1/channels/{id}/refresh/progress, DELETE /api/v1/channels/{id}/refresh
            "stream.localTranscode", // GET  /api/mobile/stream/local/transcoded
            "events.hub",            // SignalR /hubs/events
            "search.v1",             // GET  /api/v1/search
            "files.thumbnails",      // GET  /api/v1/channels/{id}/messages/{messageId}/thumbnail
            "files.content",         // GET  /api/v1/channels/{id}/files/{fileId}/content|stream
            "files.preload",         // POST /api/v1/channels/{id}/files/preload
            "local.copyMove",        // POST /api/v1/local/copy, /api/v1/local/move
            "shares.browse",         // collectionId on /api/v1/channels/{id}/files, .tfm upload on /api/v1/shares/import
            "setup.write",           // POST /api/v1/system/setup...
            "transfers.remove",      // DELETE /api/v1/transfers/{id}
            "system.admin",          // restart, image-cache, orphaned-favorites, ffmpeg, version
            "webAuth.passkeys",      // /api/v1/web-auth/passkeys/** (passkey sign-in of the web app)
            "files.deleteOperations", // POST /api/v1/channels/{id}/files/delete-operations, /api/v1/local/delete-operations, /api/v1/delete-operations
            "messages.content",      // GET  /api/v1/channels/{id}/messages/{messageId}/content (play a message attachment without indexing it)
            "transfers.pauseUploads", // POST /api/v1/transfers/{id}/pause and /retry on an upload; canPause / canRetry on every transfer
            "messages.browse",       // GET  /api/v1/channels/{id}/messages/window, /messages/search, /messages/counts
            "channels.refreshSequential", // oneTypeAtATime in POST /api/v1/channels/{id}/refresh, refreshOneTypeAtATime in the config
            "library.scanFolders",   // folders in POST /api/v1/library/scan
            "library.seriesFolders", // GET  /api/v1/library/folders, PUT|DELETE /api/v1/library/folders/series
            "player.sync",           // /api/v1/player/** (favourites, history, resume positions) + PlayerDataChanged on /hubs/events
            "audio.transcode",       // GET  /api/v1/audio/transcode/info, /api/v1/channels/{id}/files/{fileId}/transcoded, /api/v1/local/transcoded
            "library.fileFilters",   // kind and rule in GET /api/v1/library/files, GET /api/v1/library/files/facets
            "files.cue",             // GET  /api/v1/channels/{id}/files/{fileId}/cue, GET /api/v1/local/cue
            "files.audioInfo",       // POST /api/v1/channels/{id}/files/audio-info (Telegram title, performer, duration, cover)
            "local.archives",        // /api/v1/local/archives/info|entries|extract|compress, /api/v1/archive-operations + ArchiveProgress on /hubs/events
            "transfers.autoExtract", // extractArchives, deleteArchivesAfterExtract, archivePassword in POST /api/v1/transfers/downloads and /messages
            "transfers.existingFiles", // existingFiles in POST /api/v1/transfers/downloads, /uploads, /uploads/preview and the channel upload; POST /api/v1/transfers/downloads/preview, POST /api/v1/channels/{id}/files/existing-names
            "audiobooks",            // /api/v1/audiobooks/** (catalogue, scan, identification, progress, bookmarks), audiobook folder rules
            "library.nameCleanup",   // libraryCleanupPresets and libraryCleanupRules in the config, POST /api/v1/library/name-cleanup/test
            "library.offline",       // canDownload in /web-auth/status and the user permissions (attachments answer 403 without it); playedAt in PUT /api/v1/library/watch/{ch}/{file} for progress saved offline
            "library.sagas",         // GET /api/v1/library/collections: the sagas (TMDB collections) of the library
            "library.duplicates",    // duplicates in GET /api/v1/library/items, /random and the smart lists; search of GET /library/files also looks in the folder
            "library.lists",         // GET/POST /api/v1/library/lists, GET/PATCH/DELETE /lists/{id}, PUT/DELETE /lists/{id}/items/{itemId}, PUT /lists/{id}/order, PUT /lists/order; inLists and inWatchlist in the item detail
            "users",                 // users with their own password and library progress: POST /api/v1/web-auth/devices (app sign-in), username in /web-auth/login, user in /web-auth/status, /api/v1/users
            "users.profiles",        // profiles of the administrator with an optional PIN: GET /api/v1/web-auth/profiles, POST /api/v1/web-auth/profile, hasProfiles and profileId in /web-auth/status
            "library.extras",        // cast, crew, trailers, collection, recommendations, certification and missing episodes in GET /api/v1/library/items/{id}; GET /api/v1/library/people/{id}, /collections/{id}, /up-next, /random; minYear, maxYear, minRating, maxRuntime and watch in GET /api/v1/library/items
            "messages.topics",       // groups with topics: isForum in the channel list, GET /api/v1/channels/{id}/topics, topicId in /messages/window, /messages/search and /messages/counts
            "library.documentaries", // kind=documentary in GET /api/v1/library/items, /random, /recent, /genres and smart lists (movie and series leave documentaries out); isDocumentary in the items; documentaries in /library/stats; the documentary kind of the folder rules
        };

        private static readonly string ServerVersion = ResolveServerVersion();

        /// <summary>
        /// Obtener capacidades del servidor
        /// </summary>
        /// <remarks>
        /// Devuelve la versión del contrato de la API móvil (`apiVersion`), la versión del servidor
        /// (`serverVersion`) y la lista de funcionalidades opcionales soportadas (`features`).
        ///
        /// **Funcionalidades actuales:**
        /// - `playlist.bulkAdd`: POST /api/mobile/playlists/{id}/tracks/bulk
        /// - `search.global`: GET /api/mobile/search
        /// - `channels.refresh`: POST /api/v1/channels/{id}/refresh
        /// - `channels.refreshProgress`: GET /api/v1/channels/{id}/refresh/progress y DELETE /api/v1/channels/{id}/refresh (cancelar)
        /// - `stream.localTranscode`: GET /api/mobile/stream/local/transcoded
        /// - `events.hub`: hub SignalR /hubs/events (notificaciones, refrescos, importaciones, sesión, métricas)
        /// - `search.v1`: GET /api/v1/search
        /// - `files.thumbnails`: GET /api/v1/channels/{id}/messages/{messageId}/thumbnail
        /// - `files.content`: GET /api/v1/channels/{id}/files/{fileId}/content y .../stream
        /// - `files.preload`: POST /api/v1/channels/{id}/files/preload
        /// - `local.copyMove`: POST /api/v1/local/copy y /api/v1/local/move
        /// - `shares.browse`: `collectionId` en /api/v1/channels/{id}/files e importación de `.tfm` en POST /api/v1/shares/import
        /// - `setup.write`: POST /api/v1/system/setup, /test-mongo, /test-telegram, /complete
        /// - `transfers.remove`: DELETE /api/v1/transfers/{id}
        /// - `system.admin`: /api/v1/system/restart, image-cache, orphaned-favorites, ffmpeg y version
        /// - `webAuth.passkeys`: /api/v1/web-auth/passkeys/** (inicio de sesión con passkeys de la web)
        /// - `files.deleteOperations`: borrados en segundo plano con progreso y cancelación: POST /api/v1/channels/{id}/files/delete-operations,
        ///   POST /api/v1/local/delete-operations, GET /api/v1/delete-operations[/{id}], POST /api/v1/delete-operations/{id}/cancel y `DeleteProgress` en /hubs/events
        /// - `player.sync`: favoritos, historial y posiciones de reanudación compartidos en /api/v1/player/** y `PlayerDataChanged` en /hubs/events
        /// - `audio.transcode`: transcodificación de audio en v1: GET /api/v1/audio/transcode/info, /api/v1/channels/{id}/files/{fileId}/transcoded y /api/v1/local/transcoded
        /// - `files.cue`: hojas CUE (un álbum en un único fichero, partido en pistas): GET /api/v1/channels/{id}/files/{fileId}/cue y GET /api/v1/local/cue
        /// - `files.audioInfo`: POST /api/v1/channels/{id}/files/audio-info (título, intérprete, duración y carátula que guarda Telegram, sin descargar el fichero)
        /// - `local.archives`: comprimidos de los ficheros locales: GET /api/v1/local/archives/info, POST .../entries, .../extract y .../compress; progreso en /api/v1/archive-operations y `ArchiveProgress` en /hubs/events
        /// - `transfers.autoExtract`: `extractArchives`, `deleteArchivesAfterExtract` y `archivePassword` en POST /api/v1/transfers/downloads y /messages (descomprimir al terminar la descarga)
        /// - `transfers.existingFiles`: `existingFiles` (qué hacer con los ficheros que ya están en el destino) en POST /api/v1/transfers/downloads, /uploads, /uploads/preview
        ///   y en la subida a un canal; POST /api/v1/transfers/downloads/preview y POST /api/v1/channels/{id}/files/existing-names dicen antes cuáles hay
        ///
        /// Los servidores antiguos no tienen este endpoint: un **404** debe interpretarse
        /// como "sin funcionalidades opcionales". No accede a base de datos.
        /// </remarks>
        /// <returns>Versión y funcionalidades del servidor</returns>
        [HttpGet("capabilities")]
        [ProducesResponseType(typeof(ApiResponse<CapabilitiesDto>), StatusCodes.Status200OK)]
        public IActionResult GetCapabilities()
        {
            var dto = new CapabilitiesDto
            {
                ApiVersion = ApiVersion,
                ServerVersion = ServerVersion,
                Features = Features.ToList()
            };
            return Ok(ApiResponse<CapabilitiesDto>.Ok(dto));
        }

        private static string ResolveServerVersion()
        {
            var assembly = typeof(Program).Assembly;
            var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(informational))
            {
                // Drop SourceLink build metadata ("+<commit sha>")
                var plus = informational.IndexOf('+');
                return plus > 0 ? informational[..plus] : informational;
            }
            return assembly.GetName().Version?.ToString() ?? "unknown";
        }
    }
}
