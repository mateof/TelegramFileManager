#nullable disable
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Bson;
using TelegramDownloader.Data.db;
using TelegramDownloader.Models.FileSystem;
using TL;
using System.Text.Json.Serialization;
using TelegramDownloader.Data;

namespace TelegramDownloader.Models
{
    public class FileModel
    {
        public string Id { get; set; }
        public string FileName { get; set; }

    }

    /// <summary>
    /// Minimal projection of a file document used to build the in-memory
    /// search index of a channel (id, name and extension only).
    /// </summary>
    public sealed record ChannelFileNameEntry(string Id, string Name, string Type);

    public class FolderModel
    {
        public string Id { get; set; }
        public string FolderName { get; set; }
        public bool Expanded { get; set; }
        public List<FolderModel> Folders { get; set; }
    }

    public class BsonFileManagerModel
    {
        [BsonId]
        [BsonRepresentation(BsonType.ObjectId)]
        public string Id { get; set; }
        public bool CaseSensitive { get; set; } = false;
        [BsonRepresentation(BsonType.Document)]
        public DateTime DateCreated { get; set; } = DateTime.Now;
        [BsonRepresentation(BsonType.Document)]
        public DateTime DateModified { get; set; } = DateTime.Now;
        public string FilterId { get; set; }
        public string FilterPath { get; set; }
        public bool HasChild { get; set; }
        public bool IsFile { get; set; }
        public string Name { get; set; }
        public string FilePath { get; set; }
        public string ParentId { get; set; }
        public bool ShowHiddenItems { get; set; }
        public long Size { get; set; }
        public string Type { get; set; }
        public int? MessageId { get; set; }
        public bool isSplit { get; set; } = false;
        public List<int>? ListMessageId { get; set; }
        public bool isEncrypted { get; set; } = false;
        public string MD5Hash { get; set; }
        public string XXHash { get; set; }
        /// <summary>
        /// In a group with topics, the topic of the message (1: "General"), as
        /// the refresh found it. Null in any other chat, and for files indexed
        /// before topics were known or uploaded by the app.
        /// </summary>
        [MongoDB.Bson.Serialization.Attributes.BsonIgnoreIfNull]
        public int? TopicId { get; set; }

        public BsonFileManagerModel()
        {

        }

        public BsonFileManagerModel(string Path,string FolderName, FsEntry parent)
        {
            this.ParentId = parent.Id;
            this.CaseSensitive = false;
            this.Name = FolderName;
            // Use forward slashes consistently (not System.IO.Path.Combine which uses backslashes on Windows)
            var normalizedPath = Path?.Replace("\\", "/") ?? "";
            if (!string.IsNullOrEmpty(normalizedPath) && !normalizedPath.EndsWith("/"))
                normalizedPath += "/";
            this.FilePath = normalizedPath + FolderName;
            // Use forward slashes for FilterId as well
            var parentFilterId = parent.FilterId?.Replace("\\", "/") ?? "";
            this.FilterId = string.IsNullOrEmpty(parentFilterId)
                ? parent.Id + "/"
                : parentFilterId + parent.Id + "/";
            this.FilterPath = (string.IsNullOrEmpty(parent.FilterId) ? "/" : String.Concat(parent.FilterPath, parent.Name, "/"));
            this.ShowHiddenItems = false;
            this.IsFile = false;
            this.HasChild = true;
            this.Size = 0;
            this.Type = "folder";
        }

        /// <summary>The entry as the service layer exchanges it.</summary>
        public FsEntry ToFsEntry()
        {
            return new FsEntry()
            {
                Id = this.Id,
                CaseSensitive = this.CaseSensitive,
                DateCreated = this.DateCreated,
                DateModified = this.DateModified,
                FilterId = this.FilterId,
                FilterPath = this.FilterPath,
                HasChild = this.HasChild,
                IsFile = this.IsFile,
                Name = this.Name,
                ParentId = this.ParentId,
                ShowHiddenItems = this.ShowHiddenItems,
                Size = this.Size,
                Type = this.Type
            };
        }

        /// <summary>The reduced shape copy/move operations answer with.</summary>
        public FsEntry ToFsEntryInCopy()
        {
            return new FsEntry()
            {
                DateCreated = this.DateCreated,
                DateModified = this.DateModified,
                FilterPath = this.FilterPath,
                Name = this.Name,
                HasChild = this.HasChild,
                Size = this.Size,
                Type = this.Type,
                PreviousName = this.Name
            };
        }
    }

    public class FileManagerModel
    {
        public string Action { get; set; }
        public bool CaseSensitive { get; set; }
        public DateTime DateCreated { get; set; }
        public DateTime DateModified { get; set; }
        public string FilterId { get; set; }
        public string FilterPath { get; set; }
        public bool HasChild { get; set; }
        public string Id { get; set; }
        public bool IsFile { get; set; }
        public string Name { get; set; }
        public string ParentId { get; set; }
        public bool ShowHiddenItems { get; set; }
        public long Size { get; set; }
        public string Type { get; set; }
        public bool showFileExtension { get; set; } = false;
    }

    public class DirectorySizeModel
    {
        public long SizeBytes { get; set; }
        public string SizeWithSuffix { get; set; }
        public long TotalElements { get; set; }
        public List<FileTypeInfo> FilesByType { get; set; } = new List<FileTypeInfo>();
    }

    public class FileTypeInfo
    {
        public string Extension { get; set; }
        public string Category { get; set; }
        public string Icon { get; set; }
        public int Count { get; set; }
        public long SizeBytes { get; set; }
        public string SizeWithSuffix { get; set; }

        public static string GetCategory(string extension)
        {
            extension = extension?.ToLower() ?? "";
            return extension switch
            {
                ".mp4" or ".mkv" or ".avi" or ".mov" or ".wmv" or ".flv" or ".webm" => "Video",
                ".mp3" or ".wav" or ".flac" or ".aac" or ".ogg" or ".wma" or ".m4a" => "Audio",
                ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".webp" or ".svg" or ".ico" => "Images",
                ".pdf" or ".doc" or ".docx" or ".xls" or ".xlsx" or ".ppt" or ".pptx" or ".txt" or ".rtf" => "Documents",
                ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".bz2" => "Archives",
                ".exe" or ".msi" or ".apk" or ".dmg" or ".deb" or ".rpm" => "Applications",
                "" => "No Extension",
                _ => "Other"
            };
        }

        public static string GetIcon(string category)
        {
            return category switch
            {
                "Video" => "bi-play-circle-fill",
                "Audio" => "bi-music-note-beamed",
                "Images" => "bi-image-fill",
                "Documents" => "bi-file-earmark-text-fill",
                "Archives" => "bi-file-earmark-zip-fill",
                "Applications" => "bi-app-indicator",
                "No Extension" => "bi-file-earmark-fill",
                _ => "bi-folder-fill"
            };
        }
    }
}
