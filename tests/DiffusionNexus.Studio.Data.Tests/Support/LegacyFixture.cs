using Microsoft.Data.Sqlite;

namespace DiffusionNexus.Studio.Data.Tests.Support;

/// <summary>
/// Builds a made-up database in the old app's schema (<c>Diffusion_Nexus-core.db</c>), for the probe, the
/// snapshot and the importer. The <c>CREATE TABLE</c> statements are copied from the old app's
/// <c>DiffusionNexus.DataAccess/Migrations/Core/DiffusionNexusCoreDbContextModelSnapshot.cs</c> (migration
/// <c>20261023133401_AddModelUserNsfwRating</c>): old column names and types, the dead columns Studio dropped
/// and columns Studio never reads, so a test can prove they are ignored. Foreign keys and plain indexes are
/// left out; the unique indexes stay, because they limit which rows the old app can hold.
/// </summary>
/// <remarks>Every value is made up. Nothing here comes from a real library.</remarks>
internal static class LegacyFixture
{
    /// <summary>The old app's file name.</summary>
    public const string DefaultFileName = "Diffusion_Nexus-core.db";

    /// <summary>
    /// Creates the database in <paramref name="folder"/>, lets <paramref name="seed"/> fill it, and closes it.
    /// With <paramref name="wal"/> the file is left in WAL mode, as the old app leaves it (no -wal or -shm
    /// remains, as after the old app closed). Returns the file's path.
    /// </summary>
    public static string Create(string folder, Action<LegacyFixtureBuilder>? seed = null, bool wal = false, string fileName = DefaultFileName)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, fileName);
        if (File.Exists(path))
            throw new InvalidOperationException($"A fixture already exists at {path}.");

        using (var connection = Open(path))
        {
            Execute(connection, Schema);
            Execute(connection, MigrationHistory());
            seed?.Invoke(new LegacyFixtureBuilder(connection));

            if (wal)
                Execute(connection, "PRAGMA journal_mode=WAL;");
        }

        return path;
    }

    /// <summary>A read-write connection to a fixture, without pooling, so the file is closed on dispose.</summary>
    public static SqliteConnection Open(string path)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString());
        connection.Open();
        return connection;
    }

    internal static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>Every migration of the old app's core database, as its history table lists them.</summary>
    private static string MigrationHistory()
    {
        string[] ids =
        [
            "20251222195309_InitialCreate", "20251222224035_AddAppSettings", "20251225134759_AddFileSizeBytes",
            "20260105214412_AddDatasetStoragePath", "20260106090524_AddDatasetCategories", "20260108173737_AddAutoBackupSettings",
            "20260108180119_AddLastBackupAt", "20260108191407_AddDisclaimerAcceptance", "20260108231330_AddMaxBackupsSetting",
            "20260121095343_AddedImagePathSettings", "20260208204744_AddComfyUiServerUrl", "20260214084451_AddInstallerPackageProperties",
            "20260214102146_AddInstallerPackage", "20260214184214_LinkInstallerPackageToImageGallery", "20260226103845_AddIsDefaultToInstallerPackage",
            "20260308092247_AddMediaTypeToModelImage", "20260308162343_AddCivitaiModelPageId", "20260502122944_AddUserEditedFlags",
            "20260502164027_AddModelUserCategory", "20260509105621_AddLoraUpdateCheckFields", "20260510202951_AddLoraUpdateCheckStalenessDays",
            "20260524230659_AddFavoriteLoraSourcePath", "20260627195019_AddEncryptedHuggingfaceApiKey", "20260705144302_AddFeedbackReporterEmail",
            "20260714120143_AddDistillerRuleSetsJson", "20260715194015_AddDatabaseBackupSettings", "20260726032421_AddBaseModelFolders",
            "20260809085640_AddLoraViewerFilterJson", "20260810070453_AddImageTagIndex", "20260810095727_AddNocaseCollationToTagIndex",
            "20260811121330_AddImageRatingOverrides", "20260816161430_AddInstallerPackageIsAppManaged", "20260821112114_AddModelSyncStateAndThumbnailAttempts",
            "20260825133731_AddSyncSettings", "20260827214306_AddLoraSorterExcludedFolders", "20260829104419_AddCivitaiBrowserFilterJson",
            "20261008172424_AddComfyUiServerMode", "20261011112158_AddCatalogUpdateSettings", "20261023081307_AddNsfwRating",
            "20261023133401_AddModelUserNsfwRating",
        ];

        return string.Concat(ids.Select(id =>
            $"INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ('{id}', '10.0.13');\n"));
    }

    /// <summary>The old schema of the tables Studio reads, in EF Core's SQLite form.</summary>
    private const string Schema = """
        CREATE TABLE "__EFMigrationsHistory" (
            "MigrationId" TEXT NOT NULL CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY,
            "ProductVersion" TEXT NOT NULL
        );

        CREATE TABLE "AppSettings" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_AppSettings" PRIMARY KEY AUTOINCREMENT,
            "ApplyCatalogUpdatesAutomatically" INTEGER NOT NULL DEFAULT 0,
            "AutoBackupIntervalDays" INTEGER NOT NULL,
            "AutoBackupIntervalHours" INTEGER NOT NULL,
            "AutoBackupLocation" TEXT NULL,
            "BackupDatabaseEnabled" INTEGER NOT NULL,
            "BackupDatasetImagesEnabled" INTEGER NOT NULL,
            "CatalogChannel" TEXT NULL,
            "CivitaiBrowserFilterJson" TEXT NULL,
            "ComfyUiServerMode" TEXT NOT NULL DEFAULT 'Engine',
            "ComfyUiServerUrl" TEXT NOT NULL DEFAULT 'http://127.0.0.1:8188/',
            "DatasetStoragePath" TEXT NULL,
            "DeleteEmptySourceFolders" INTEGER NOT NULL,
            "DistillerRuleSetsJson" TEXT NULL,
            "EncryptedCivitaiApiKey" TEXT NULL,
            "EncryptedHuggingfaceApiKey" TEXT NULL,
            "FavoriteLoraSourcePath" TEXT NULL,
            "FeedbackReporterEmail" TEXT NULL,
            "GenerateVideoThumbnails" INTEGER NOT NULL,
            "LastBackupAt" TEXT NULL,
            "LastLibrarySyncAt" TEXT NULL,
            "LoraSortSourcePath" TEXT NULL,
            "LoraSortTargetPath" TEXT NULL,
            "LoraSorterExcludedFoldersJson" TEXT NULL,
            "LoraUpdateCheckStalenessDays" INTEGER NOT NULL,
            "LoraViewerFilterJson" TEXT NULL,
            "MaxBackups" INTEGER NOT NULL,
            "MergeLoraSources" INTEGER NOT NULL,
            "ShowNsfw" INTEGER NOT NULL,
            "ShowVideoPreview" INTEGER NOT NULL,
            "SyncErrorRetryDays" INTEGER NOT NULL,
            "SyncNotIdentifiedRetryDays" INTEGER NOT NULL,
            "SyncThumbnailConcurrency" INTEGER NOT NULL,
            "UpdatedAt" TEXT NOT NULL,
            "UseForgeStylePrompts" INTEGER NOT NULL
        );

        CREATE TABLE "BaseModelFolders" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_BaseModelFolders" PRIMARY KEY AUTOINCREMENT,
            "AppSettingsId" INTEGER NOT NULL,
            "CreatedAt" TEXT NOT NULL,
            "FolderPath" TEXT NOT NULL,
            "InstallerPackageId" INTEGER NULL,
            "IsDefault" INTEGER NOT NULL,
            "IsEnabled" INTEGER NOT NULL,
            "Order" INTEGER NOT NULL,
            "UpdatedAt" TEXT NULL
        );

        CREATE TABLE "Creators" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_Creators" PRIMARY KEY AUTOINCREMENT,
            "AvatarUrl" TEXT NULL,
            "CreatedAt" TEXT NOT NULL,
            "UpdatedAt" TEXT NULL,
            "Username" TEXT NOT NULL
        );
        CREATE UNIQUE INDEX "IX_Creators_Username" ON "Creators" ("Username");

        CREATE TABLE "DatasetCategories" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_DatasetCategories" PRIMARY KEY AUTOINCREMENT,
            "AppSettingsId" INTEGER NOT NULL,
            "CreatedAt" TEXT NOT NULL,
            "Description" TEXT NULL,
            "IsDefault" INTEGER NOT NULL,
            "Name" TEXT NOT NULL,
            "Order" INTEGER NOT NULL,
            "UpdatedAt" TEXT NULL
        );

        CREATE TABLE "ImageGalleries" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_ImageGalleries" PRIMARY KEY AUTOINCREMENT,
            "AppSettingsId" INTEGER NOT NULL,
            "CreatedAt" TEXT NOT NULL,
            "FolderPath" TEXT NOT NULL,
            "InstallerPackageId" INTEGER NULL,
            "IsEnabled" INTEGER NOT NULL,
            "Order" INTEGER NOT NULL,
            "UpdatedAt" TEXT NULL
        );

        CREATE TABLE "ImageMediaTagAssignments" (
            "ImageMediaTagIndexId" INTEGER NOT NULL,
            "ImageTagId" INTEGER NOT NULL,
            "Confidence" REAL NOT NULL,
            CONSTRAINT "PK_ImageMediaTagAssignments" PRIMARY KEY ("ImageMediaTagIndexId", "ImageTagId")
        );

        CREATE TABLE "ImageMediaTagIndexes" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_ImageMediaTagIndexes" PRIMARY KEY AUTOINCREMENT,
            "CreatedAt" TEXT NOT NULL,
            "FileLastWriteTimeUtc" TEXT NOT NULL,
            "FilePath" TEXT COLLATE NOCASE NOT NULL,
            "FileSizeBytes" INTEGER NOT NULL,
            "IndexedAtUtc" TEXT NOT NULL,
            "IsNsfw" INTEGER NOT NULL,
            "RatingLabel" TEXT NOT NULL,
            "RatingScore" REAL NOT NULL,
            "UpdatedAt" TEXT NULL
        );
        CREATE UNIQUE INDEX "IX_ImageMediaTagIndexes_FilePath" ON "ImageMediaTagIndexes" ("FilePath");

        CREATE TABLE "ImageRatingOverrides" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_ImageRatingOverrides" PRIMARY KEY AUTOINCREMENT,
            "CreatedAt" TEXT NOT NULL,
            "FilePath" TEXT COLLATE NOCASE NOT NULL,
            "IsNsfw" INTEGER NOT NULL,
            "UpdatedAt" TEXT NULL
        );
        CREATE UNIQUE INDEX "IX_ImageRatingOverrides_FilePath" ON "ImageRatingOverrides" ("FilePath");

        CREATE TABLE "ImageTags" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_ImageTags" PRIMARY KEY AUTOINCREMENT,
            "CreatedAt" TEXT NOT NULL,
            "Name" TEXT COLLATE NOCASE NOT NULL,
            "UpdatedAt" TEXT NULL
        );
        CREATE UNIQUE INDEX "IX_ImageTags_Name" ON "ImageTags" ("Name");

        CREATE TABLE "LoraSources" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_LoraSources" PRIMARY KEY AUTOINCREMENT,
            "AppSettingsId" INTEGER NOT NULL,
            "FolderPath" TEXT NOT NULL,
            "IsEnabled" INTEGER NOT NULL,
            "Order" INTEGER NOT NULL
        );

        CREATE TABLE "Models" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_Models" PRIMARY KEY AUTOINCREMENT,
            "AllowCommercialUse" TEXT NOT NULL,
            "AllowDerivatives" INTEGER NOT NULL,
            "AllowDifferentLicense" INTEGER NOT NULL,
            "AllowNoCredit" INTEGER NOT NULL,
            "CivitaiId" INTEGER NULL,
            "CivitaiModelPageId" INTEGER NULL,
            "CreatedAt" TEXT NOT NULL,
            "CreatorId" INTEGER NULL,
            "Description" TEXT NULL,
            "IsNsfw" INTEGER NOT NULL,
            "IsPoi" INTEGER NOT NULL,
            "IsUserEdited" INTEGER NOT NULL DEFAULT 0,
            "LastCheckedForUpdatesUtc" TEXT NULL,
            "LastSyncedAt" TEXT NULL,
            "Mode" TEXT NOT NULL,
            "Name" TEXT NOT NULL,
            "OriginalNsfwRating" TEXT NULL,
            "Source" TEXT NOT NULL,
            "TotalVersionCount" INTEGER NOT NULL DEFAULT 0,
            "Type" TEXT NOT NULL,
            "UpdatedAt" TEXT NULL,
            "UserCategory" TEXT NULL,
            "UserNsfwRating" INTEGER NULL
        );
        CREATE UNIQUE INDEX "IX_Models_CivitaiId" ON "Models" ("CivitaiId") WHERE [CivitaiId] IS NOT NULL;

        CREATE TABLE "ModelFiles" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_ModelFiles" PRIMARY KEY AUTOINCREMENT,
            "CivitaiId" INTEGER NULL,
            "DownloadUrl" TEXT NULL,
            "FileName" TEXT NOT NULL,
            "FileSizeBytes" INTEGER NULL,
            "FileType" TEXT NOT NULL,
            "Format" TEXT NOT NULL,
            "HashAutoV1" TEXT NULL,
            "HashAutoV2" TEXT NULL,
            "HashBLAKE3" TEXT NULL,
            "HashCRC32" TEXT NULL,
            "HashSHA256" TEXT NULL,
            "IsLocalFileValid" INTEGER NOT NULL,
            "IsPrimary" INTEGER NOT NULL,
            "LocalFileVerifiedAt" TEXT NULL,
            "LocalPath" TEXT NULL,
            "ModelVersionId" INTEGER NOT NULL,
            "PickleScanMessage" TEXT NULL,
            "PickleScanResult" TEXT NOT NULL,
            "Precision" TEXT NOT NULL,
            "ScannedAt" TEXT NULL,
            "SizeKB" REAL NOT NULL,
            "SizeType" TEXT NOT NULL,
            "VirusScanResult" TEXT NOT NULL
        );

        CREATE TABLE "ModelImages" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_ModelImages" PRIMARY KEY AUTOINCREMENT,
            "BlurHash" TEXT NULL,
            "CachedAt" TEXT NULL,
            "CachedFileSize" INTEGER NULL,
            "CfgScale" REAL NULL,
            "CivitaiId" INTEGER NULL,
            "CommentCount" INTEGER NOT NULL,
            "CreatedAt" TEXT NULL,
            "DenoisingStrength" REAL NULL,
            "GenerationModel" TEXT NULL,
            "HeartCount" INTEGER NOT NULL,
            "Height" INTEGER NOT NULL,
            "IsLocalCacheValid" INTEGER NOT NULL,
            "IsNsfw" INTEGER NOT NULL,
            "NsfwLevel" TEXT NOT NULL,
            "LikeCount" INTEGER NOT NULL,
            "LocalCachePath" TEXT NULL,
            "MediaType" TEXT NULL,
            "ModelVersionId" INTEGER NOT NULL,
            "NegativePrompt" TEXT NULL,
            "NsfwRating" INTEGER NOT NULL,
            "PostId" INTEGER NULL,
            "Prompt" TEXT NULL,
            "Sampler" TEXT NULL,
            "Seed" INTEGER NULL,
            "SortOrder" INTEGER NOT NULL,
            "Steps" INTEGER NULL,
            "ThumbnailAttemptedAt" TEXT NULL,
            "ThumbnailData" BLOB NULL,
            "ThumbnailFailure" TEXT NULL,
            "ThumbnailHeight" INTEGER NULL,
            "ThumbnailMimeType" TEXT NULL,
            "ThumbnailWidth" INTEGER NULL,
            "Url" TEXT NOT NULL,
            "Username" TEXT NULL,
            "Width" INTEGER NOT NULL
        );

        CREATE TABLE "ModelSyncStates" (
            "ModelId" INTEGER NOT NULL CONSTRAINT "PK_ModelSyncStates" PRIMARY KEY,
            "HeaderCheckedAt" TEXT NULL,
            "ImagesCheckedAt" TEXT NULL,
            "LastError" TEXT NULL,
            "MetadataAttempts" INTEGER NOT NULL,
            "MetadataCheckedAt" TEXT NULL,
            "MetadataOutcome" TEXT NOT NULL,
            "SidecarSignature" TEXT NULL,
            "TagsCheckedAt" TEXT NULL,
            "UpdatedAt" TEXT NOT NULL
        );

        CREATE TABLE "ModelTags" (
            "ModelId" INTEGER NOT NULL,
            "TagId" INTEGER NOT NULL,
            CONSTRAINT "PK_ModelTags" PRIMARY KEY ("ModelId", "TagId")
        );

        CREATE TABLE "ModelVersions" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_ModelVersions" PRIMARY KEY AUTOINCREMENT,
            "BaseModel" TEXT NOT NULL,
            "BaseModelRaw" TEXT NULL,
            "CivitaiId" INTEGER NULL,
            "CreatedAt" TEXT NOT NULL,
            "Description" TEXT NULL,
            "DownloadCount" INTEGER NOT NULL,
            "DownloadUrl" TEXT NULL,
            "EarlyAccessDays" INTEGER NOT NULL,
            "IsUserEdited" INTEGER NOT NULL DEFAULT 0,
            "ModelId" INTEGER NOT NULL,
            "Name" TEXT NOT NULL,
            "PublishedAt" TEXT NULL,
            "Rating" REAL NOT NULL,
            "RatingCount" INTEGER NOT NULL,
            "ThumbsDownCount" INTEGER NOT NULL,
            "ThumbsUpCount" INTEGER NOT NULL,
            "UpdatedAt" TEXT NULL
        );
        CREATE UNIQUE INDEX "IX_ModelVersions_CivitaiId" ON "ModelVersions" ("CivitaiId") WHERE [CivitaiId] IS NOT NULL;

        CREATE TABLE "Tags" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_Tags" PRIMARY KEY AUTOINCREMENT,
            "Name" TEXT NOT NULL,
            "NormalizedName" TEXT NOT NULL
        );
        CREATE UNIQUE INDEX "IX_Tags_NormalizedName" ON "Tags" ("NormalizedName");

        CREATE TABLE "TriggerWords" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_TriggerWords" PRIMARY KEY AUTOINCREMENT,
            "ModelVersionId" INTEGER NOT NULL,
            "Order" INTEGER NOT NULL,
            "Word" TEXT NOT NULL
        );
        """;
}
