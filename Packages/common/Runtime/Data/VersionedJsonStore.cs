// Purpose: General-purpose versioned JSON file store with ordered schema migrations, atomic .tmp/.bak writes,
// corruption fallback recovery, and strict future-major-version rejection without overwriting source bytes.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Yu5h1Lib.Serialization
{
    /// <summary>
    /// Transforms a serialized JSON payload from <see cref="FromVersion"/> to <see cref="ToVersion"/>.
    /// </summary>
    public interface ISaveMigration
    {
        int FromVersion { get; }
        int ToVersion { get; }
        string Migrate(string sourcePayloadJson);
    }

    /// <summary>
    /// Delegate-backed implementation of <see cref="ISaveMigration"/> for concise inline migration chains.
    /// </summary>
    public sealed class DelegateSaveMigration : ISaveMigration
    {
        private readonly Func<string, string> _migrate;

        public int FromVersion { get; }
        public int ToVersion { get; }

        public DelegateSaveMigration(int fromVersion, int toVersion, Func<string, string> migrate)
        {
            if (toVersion <= fromVersion)
                throw new ArgumentException("ToVersion must be strictly greater than FromVersion.", nameof(toVersion));
            _migrate = migrate ?? throw new ArgumentNullException(nameof(migrate));
            FromVersion = fromVersion;
            ToVersion = toVersion;
        }

        public string Migrate(string sourcePayloadJson) => _migrate(sourcePayloadJson);
    }

    public enum VersionedJsonLoadStatus
    {
        Loaded = 0,
        Migrated = 1,
        RecoveredFromBackup = 2,
        NotFound = 3,
        UnsupportedFutureVersion = 4,
        Corrupt = 5,
        MigrationFailed = 6
    }

    public readonly struct VersionedJsonLoadResult<T>
    {
        public readonly VersionedJsonLoadStatus Status;
        public readonly T Data;
        public readonly int LoadedVersion;
        public readonly int FinalVersion;
        public readonly bool UsedBackup;
        public readonly string Error;

        public bool IsSuccess =>
            Status == VersionedJsonLoadStatus.Loaded ||
            Status == VersionedJsonLoadStatus.Migrated ||
            Status == VersionedJsonLoadStatus.RecoveredFromBackup;

        public VersionedJsonLoadResult(
            VersionedJsonLoadStatus status,
            T data,
            int loadedVersion,
            int finalVersion,
            bool usedBackup,
            string error = null)
        {
            Status = status;
            Data = data;
            LoadedVersion = loadedVersion;
            FinalVersion = finalVersion;
            UsedBackup = usedBackup;
            Error = error ?? string.Empty;
        }
    }

    /// <summary>
    /// Domain-agnostic versioned JSON persistence store with ordered <see cref="ISaveMigration"/> chains,
    /// atomic temporary-file staging (<c>.tmp</c>), backup preservation (<c>.bak</c>), and safe refusal of
    /// unknown future schema versions without modifying bytes on disk.
    /// </summary>
    public sealed class VersionedJsonStore<T>
    {
        [Serializable]
        private struct VersionedEnvelope
        {
            public int schema_version;
            public string payload_json;
        }

        private static readonly UTF8Encoding s_Utf8NoBom = new UTF8Encoding(false);

        private readonly int _currentSchemaVersion;
        private readonly Func<T, string> _serializePayload;
        private readonly Func<string, T> _deserializePayload;
        private readonly Dictionary<int, ISaveMigration> _migrationsByFromVersion = new Dictionary<int, ISaveMigration>();

        public int CurrentSchemaVersion => _currentSchemaVersion;

        public VersionedJsonStore(
            int currentSchemaVersion,
            IEnumerable<ISaveMigration> migrations = null,
            Func<T, string> serializePayload = null,
            Func<string, T> deserializePayload = null)
        {
            if (currentSchemaVersion < 1)
                throw new ArgumentOutOfRangeException(nameof(currentSchemaVersion), "Schema version must be >= 1.");

            _currentSchemaVersion = currentSchemaVersion;
            _serializePayload = serializePayload ?? (data => JsonUtility.ToJson(data, false));
            _deserializePayload = deserializePayload ?? (json => JsonUtility.FromJson<T>(json));

            if (migrations != null)
            {
                foreach (ISaveMigration migration in migrations)
                {
                    if (migration == null) continue;
                    if (migration.ToVersion <= migration.FromVersion)
                        throw new ArgumentException($"Invalid migration {migration.FromVersion} -> {migration.ToVersion}.");
                    _migrationsByFromVersion[migration.FromVersion] = migration;
                }
            }
        }

        public static string GetTempPath(string filePath) => filePath + ".tmp";
        public static string GetBackupPath(string filePath) => filePath + ".bak";

        /// <summary>
        /// Writes <paramref name="data"/> atomically via <c>.tmp</c> verification and <c>.bak</c> rotation.
        /// </summary>
        public void Save(string filePath, T data)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("File path must not be empty.", nameof(filePath));
            if (data == null)
                throw new ArgumentNullException(nameof(data));

            string payloadJson = _serializePayload(data);
            if (string.IsNullOrWhiteSpace(payloadJson))
                throw new InvalidOperationException("Payload serializer returned empty JSON.");

            var envelope = new VersionedEnvelope
            {
                schema_version = _currentSchemaVersion,
                payload_json = payloadJson
            };
            string envelopeJson = JsonUtility.ToJson(envelope, true);

            string directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string tmpPath = GetTempPath(filePath);
            string bakPath = GetBackupPath(filePath);

            using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(fs, s_Utf8NoBom))
            {
                writer.Write(envelopeJson);
                writer.Flush();
                fs.Flush(true);
            }

            // Validate staged .tmp before replacing primary file
            string verifyText = File.ReadAllText(tmpPath, s_Utf8NoBom);
            if (!TryParseEnvelope(verifyText, out VersionedEnvelope verified) || verified.schema_version != _currentSchemaVersion)
            {
                throw new IOException("Staged temporary save file failed integrity verification.");
            }

            if (File.Exists(filePath))
            {
                File.Copy(filePath, bakPath, true);
                File.Delete(filePath);
            }

            File.Move(tmpPath, filePath);
        }

        /// <summary>
        /// Loads, validates, and migrates a versioned JSON file. Falls back to <c>.bak</c> only when the primary file
        /// is missing or corrupt; never overwrites or falls back when the primary file has an unsupported future version.
        /// </summary>
        public VersionedJsonLoadResult<T> Load(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("File path must not be empty.", nameof(filePath));

            string bakPath = GetBackupPath(filePath);
            bool primaryExists = File.Exists(filePath);
            bool backupExists = File.Exists(bakPath);

            if (!primaryExists && !backupExists)
            {
                return new VersionedJsonLoadResult<T>(VersionedJsonLoadStatus.NotFound, default, 0, _currentSchemaVersion, false, "Save file not found.");
            }

            if (primaryExists)
            {
                VersionedJsonLoadResult<T> primaryResult = LoadSingleFile(filePath, false);
                if (primaryResult.IsSuccess || primaryResult.Status == VersionedJsonLoadStatus.UnsupportedFutureVersion)
                {
                    return primaryResult;
                }

                if (backupExists)
                {
                    VersionedJsonLoadResult<T> backupResult = LoadSingleFile(bakPath, true);
                    if (backupResult.IsSuccess)
                    {
                        return new VersionedJsonLoadResult<T>(
                            VersionedJsonLoadStatus.RecoveredFromBackup,
                            backupResult.Data,
                            backupResult.LoadedVersion,
                            backupResult.FinalVersion,
                            true,
                            $"Recovered from backup after primary failure: {primaryResult.Error}");
                    }
                }

                return primaryResult;
            }

            VersionedJsonLoadResult<T> bakOnlyResult = LoadSingleFile(bakPath, true);
            if (bakOnlyResult.IsSuccess)
            {
                return new VersionedJsonLoadResult<T>(
                    VersionedJsonLoadStatus.RecoveredFromBackup,
                    bakOnlyResult.Data,
                    bakOnlyResult.LoadedVersion,
                    bakOnlyResult.FinalVersion,
                    true,
                    "Recovered from backup because primary save file was absent.");
            }

            return bakOnlyResult;
        }

        private VersionedJsonLoadResult<T> LoadSingleFile(string path, bool usedBackup)
        {
            string raw;
            try
            {
                raw = File.ReadAllText(path, s_Utf8NoBom);
            }
            catch (Exception ex)
            {
                return new VersionedJsonLoadResult<T>(VersionedJsonLoadStatus.Corrupt, default, 0, _currentSchemaVersion, usedBackup, ex.Message);
            }

            if (!TryParseEnvelope(raw, out VersionedEnvelope envelope))
            {
                return new VersionedJsonLoadResult<T>(VersionedJsonLoadStatus.Corrupt, default, 0, _currentSchemaVersion, usedBackup, "Invalid versioned JSON envelope.");
            }

            if (envelope.schema_version > _currentSchemaVersion)
            {
                return new VersionedJsonLoadResult<T>(
                    VersionedJsonLoadStatus.UnsupportedFutureVersion,
                    default,
                    envelope.schema_version,
                    _currentSchemaVersion,
                    usedBackup,
                    $"Schema version {envelope.schema_version} exceeds supported version {_currentSchemaVersion}.");
            }

            int version = envelope.schema_version;
            string payloadJson = envelope.payload_json;
            bool migrated = false;
            int guard = 0;

            while (version < _currentSchemaVersion)
            {
                if (++guard > 128 || !_migrationsByFromVersion.TryGetValue(version, out ISaveMigration migration))
                {
                    return new VersionedJsonLoadResult<T>(
                        VersionedJsonLoadStatus.MigrationFailed,
                        default,
                        envelope.schema_version,
                        version,
                        usedBackup,
                        $"Missing migration step from schema version {version} toward {_currentSchemaVersion}.");
                }

                try
                {
                    payloadJson = migration.Migrate(payloadJson);
                    if (string.IsNullOrWhiteSpace(payloadJson))
                    {
                        return new VersionedJsonLoadResult<T>(
                            VersionedJsonLoadStatus.MigrationFailed,
                            default,
                            envelope.schema_version,
                            version,
                            usedBackup,
                            $"Migration {migration.FromVersion}->{migration.ToVersion} returned empty payload.");
                    }
                    version = migration.ToVersion;
                    migrated = true;
                }
                catch (Exception ex)
                {
                    return new VersionedJsonLoadResult<T>(
                        VersionedJsonLoadStatus.MigrationFailed,
                        default,
                        envelope.schema_version,
                        version,
                        usedBackup,
                        $"Migration {migration.FromVersion}->{migration.ToVersion} failed: {ex.Message}");
                }
            }

            try
            {
                T data = _deserializePayload(payloadJson);
                if (data == null)
                {
                    return new VersionedJsonLoadResult<T>(VersionedJsonLoadStatus.Corrupt, default, envelope.schema_version, version, usedBackup, "Deserialized payload was null.");
                }

                VersionedJsonLoadStatus status = migrated ? VersionedJsonLoadStatus.Migrated : VersionedJsonLoadStatus.Loaded;
                return new VersionedJsonLoadResult<T>(status, data, envelope.schema_version, version, usedBackup);
            }
            catch (Exception ex)
            {
                return new VersionedJsonLoadResult<T>(VersionedJsonLoadStatus.Corrupt, default, envelope.schema_version, version, usedBackup, $"Payload deserialization failed: {ex.Message}");
            }
        }

        private static bool TryParseEnvelope(string raw, out VersionedEnvelope envelope)
        {
            envelope = default;
            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }

            string trimmed = raw.TrimStart();
            if (!trimmed.StartsWith("{"))
            {
                return false;
            }

            try
            {
                envelope = JsonUtility.FromJson<VersionedEnvelope>(raw);
                return envelope.schema_version >= 1 && !string.IsNullOrWhiteSpace(envelope.payload_json);
            }
            catch
            {
                return false;
            }
        }
    }
}
