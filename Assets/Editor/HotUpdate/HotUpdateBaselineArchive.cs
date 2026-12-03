using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HybridCLR.Editor;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.Build;
using UnityEngine;
using Yuki.HotUpdate;

namespace Yuki.Editor.HotUpdate
{
    [Serializable]
    public sealed class HotUpdateBaselineRecord
    {
        public string environmentName;
        public string buildTarget;
        public string version;
        public string createdAt;
        public string stateFilePath;
        public string archiveDirectory;
        public bool isCurrentWorkspaceFallback;
        public bool hasAotSnapshot;

        public string DisplayLabel
        {
            get
            {
                string tag = isCurrentWorkspaceFallback ? "当前工程最新" : "已归档";
                string time = string.IsNullOrWhiteSpace(createdAt) ? "" : $" · {createdAt}";
                string envTag = string.IsNullOrWhiteSpace(environmentName) ? "" : $"[{environmentName}] ";
                return $"{envTag}v{version}（{tag}{time}）";
            }
        }
    }

    public static class HotUpdateBaselineArchive
    {
        private const string ReleaseInfoFileName = "release_info.json";
        private const string ContentStateFileName = "addressables_content_state.bin";
        private const string ManifestFileName = "manifest.json";
        private const string AotBytesDirName = "AOTBytes";
        private const string StrippedAotDirName = "StrippedAOT";

        public static string GetArchivesRoot() =>
            Path.GetFullPath(Path.Combine(SettingsUtil.HybridCLRDataDir, "HotUpdateBaselines", "Releases"));

        public static string GetArchiveDirectory(string environmentName, BuildTarget target, string version)
        {
            string safeEnv = SafeSegment(environmentName, "Default");
            string safeVer = SafeSegment(version, "0.0.0");
            return Path.Combine(GetArchivesRoot(), safeEnv, target.ToString(), safeVer);
        }

        public static HotUpdateBaselineRecord ArchiveCurrentBaseline(
            string environmentName,
            BuildTarget target,
            string version,
            string contentStatePath = null)
        {
            string sourceState = string.IsNullOrWhiteSpace(contentStatePath)
                ? ContentUpdateScript.GetContentStateDataPath(false)
                : contentStatePath;
            if (string.IsNullOrWhiteSpace(sourceState) || !File.Exists(sourceState))
                throw new BuildFailedException("找不到 addressables_content_state.bin，无法归档主包基线。");

            string archiveDir = GetArchiveDirectory(environmentName, target, version);
            Directory.CreateDirectory(archiveDir);

            string destState = Path.Combine(archiveDir, ContentStateFileName);
            File.Copy(sourceState, destState, true);

            if (File.Exists(HotUpdateSetup.ManifestPath))
                File.Copy(HotUpdateSetup.ManifestPath, Path.Combine(archiveDir, ManifestFileName), true);

            bool hasAot = false;
            if (Directory.Exists(HotUpdateSetup.AotDirectory))
            {
                string aotDest = Path.Combine(archiveDir, AotBytesDirName);
                CopyFiles(HotUpdateSetup.AotDirectory, aotDest, "*.bytes");
                CopyFiles(HotUpdateSetup.AotDirectory, aotDest, "*.bytes.meta");
                hasAot = true;
            }

            string strippedSource = HotUpdateBuild.GetAotBaselineDirectory(target);
            if (Directory.Exists(strippedSource))
                CopyFiles(strippedSource, Path.Combine(archiveDir, StrippedAotDirName), "*.dll");

            var record = new HotUpdateBaselineRecord
            {
                environmentName = environmentName ?? "",
                buildTarget = target.ToString(),
                version = version ?? "",
                createdAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                stateFilePath = destState,
                archiveDirectory = archiveDir,
                isCurrentWorkspaceFallback = false,
                hasAotSnapshot = hasAot
            };
            File.WriteAllText(Path.Combine(archiveDir, ReleaseInfoFileName), JsonUtility.ToJson(record, true));
            Debug.Log($"[HotUpdate] 已自动归档主包基线：{record.DisplayLabel} → {archiveDir}");
            return record;
        }

        public static void RestoreBaselineIfArchived(HotUpdateBaselineRecord record, BuildTarget target)
        {
            if (record == null || record.isCurrentWorkspaceFallback || string.IsNullOrWhiteSpace(record.archiveDirectory))
                return;

            string manifestSrc = Path.Combine(record.archiveDirectory, ManifestFileName);
            if (File.Exists(manifestSrc))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(HotUpdateSetup.ManifestPath) ?? HotUpdateSetup.CodeRoot);
                File.Copy(manifestSrc, HotUpdateSetup.ManifestPath, true);
                AssetDatabase.ImportAsset(HotUpdateSetup.ManifestPath, ImportAssetOptions.ForceSynchronousImport);
            }

            string aotBytesSrc = Path.Combine(record.archiveDirectory, AotBytesDirName);
            if (Directory.Exists(aotBytesSrc))
            {
                SyncFlatFiles(aotBytesSrc, HotUpdateSetup.AotDirectory, "*.bytes", deleteAssetsInUnity: true);
                if (Directory.GetFiles(aotBytesSrc, "*.bytes.meta").Length > 0)
                    CopyFiles(aotBytesSrc, HotUpdateSetup.AotDirectory, "*.bytes.meta");
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var settings = AddressableAssetSettingsDefaultObject.Settings;
                if (settings != null)
                {
                    foreach (string file in Directory.GetFiles(HotUpdateSetup.AotDirectory, "*.bytes"))
                    {
                        string assetPath = file.Replace('\\', '/');
                        string fileName = Path.GetFileName(assetPath);
                        string dllName = fileName.EndsWith(".bytes", StringComparison.OrdinalIgnoreCase)
                            ? fileName.Substring(0, fileName.Length - ".bytes".Length)
                            : fileName;
                        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
                        HotUpdateSetup.Register(settings, assetPath, HotUpdateSetup.AotGroup, "HotUpdate/AOT/" + dllName, HotUpdateSettings.AotLabel);
                    }
                    AssetDatabase.SaveAssets();
                }
            }

            string strippedSrc = Path.Combine(record.archiveDirectory, StrippedAotDirName);
            if (Directory.Exists(strippedSrc))
                SyncFlatFiles(strippedSrc, HotUpdateBuild.GetAotBaselineDirectory(target), "*.dll", deleteAssetsInUnity: false);
        }

        public static List<HotUpdateBaselineRecord> DiscoverBaselines(string environmentName, BuildTarget target)
        {
            var records = new List<HotUpdateBaselineRecord>();
            string targetName = target.ToString();
            string root = GetArchivesRoot();

            if (Directory.Exists(root))
            {
                foreach (string infoFile in Directory.GetFiles(root, ReleaseInfoFileName, SearchOption.AllDirectories))
                {
                    try
                    {
                        var record = JsonUtility.FromJson<HotUpdateBaselineRecord>(File.ReadAllText(infoFile));
                        if (record == null) continue;
                        string dir = Path.GetDirectoryName(infoFile) ?? "";
                        string statePath = Path.Combine(dir, ContentStateFileName);
                        if (!File.Exists(statePath)) continue;
                        if (!string.Equals(record.buildTarget, targetName, StringComparison.OrdinalIgnoreCase)) continue;
                        if (!string.IsNullOrWhiteSpace(environmentName) &&
                            !string.IsNullOrWhiteSpace(record.environmentName) &&
                            !string.Equals(record.environmentName, environmentName, StringComparison.OrdinalIgnoreCase))
                            continue;

                        record.archiveDirectory = dir;
                        record.stateFilePath = statePath;
                        record.isCurrentWorkspaceFallback = false;
                        records.Add(record);
                    }
                    catch
                    {
                        // 忽略损坏的归档记录。
                    }
                }
            }

            // 自动探测工程默认位置的 addressables_content_state.bin（兼容此前构建但尚未归档的主包，如刚打好的主包）。
            string defaultState = ContentUpdateScript.GetContentStateDataPath(false);
            if (!string.IsNullOrWhiteSpace(defaultState) && File.Exists(defaultState))
            {
                string fullDefaultState = Path.GetFullPath(defaultState);
                string currentVersion = PlayerSettings.bundleVersion;
                bool alreadyArchivedSameVersion = records.Any(r =>
                    string.Equals(r.version, currentVersion, StringComparison.OrdinalIgnoreCase) &&
                    File.Exists(r.stateFilePath) &&
                    Math.Abs((File.GetLastWriteTimeUtc(r.stateFilePath) - File.GetLastWriteTimeUtc(fullDefaultState)).TotalSeconds) < 5);

                if (!alreadyArchivedSameVersion)
                {
                    string manifestTarget = TryReadManifestTarget();
                    if (string.IsNullOrEmpty(manifestTarget) || string.Equals(manifestTarget, targetName, StringComparison.OrdinalIgnoreCase))
                    {
                        records.Add(new HotUpdateBaselineRecord
                        {
                            environmentName = environmentName ?? "",
                            buildTarget = targetName,
                            version = currentVersion,
                            createdAt = File.GetLastWriteTime(fullDefaultState).ToString("yyyy-MM-dd HH:mm"),
                            stateFilePath = fullDefaultState,
                            archiveDirectory = "",
                            isCurrentWorkspaceFallback = true,
                            hasAotSnapshot = Directory.Exists(HotUpdateSetup.AotDirectory) &&
                                             Directory.Exists(HotUpdateBuild.GetAotBaselineDirectory(target))
                        });
                    }
                }
            }

            return records
                .OrderByDescending(r => File.Exists(r.stateFilePath) ? File.GetLastWriteTimeUtc(r.stateFilePath) : DateTime.MinValue)
                .ToList();
        }

        public static string SafeSegment(string value, string fallback)
        {
            string cleaned = string.Join("_", (value ?? "").Trim().Split(Path.GetInvalidFileNameChars())).Trim(' ', '.');
            return string.IsNullOrEmpty(cleaned) ? fallback : cleaned;
        }

        private static string TryReadManifestTarget()
        {
            if (!File.Exists(HotUpdateSetup.ManifestPath)) return null;
            try
            {
                var manifest = JsonUtility.FromJson<HotUpdateManifest>(File.ReadAllText(HotUpdateSetup.ManifestPath));
                return manifest?.buildTarget;
            }
            catch
            {
                return null;
            }
        }

        private static void CopyFiles(string sourceDir, string destDir, string searchPattern)
        {
            Directory.CreateDirectory(destDir);
            string[] files = Directory.GetFiles(sourceDir, searchPattern);
            var expected = new HashSet<string>(files.Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase);
            foreach (string existing in Directory.GetFiles(destDir, searchPattern))
                if (!expected.Contains(Path.GetFileName(existing))) File.Delete(existing);
            foreach (string file in files)
                File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), true);
        }

        private static void SyncFlatFiles(string sourceDir, string destDir, string searchPattern, bool deleteAssetsInUnity)
        {
            Directory.CreateDirectory(destDir);
            string[] files = Directory.GetFiles(sourceDir, searchPattern);
            var expected = new HashSet<string>(files.Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase);
            foreach (string existing in Directory.GetFiles(destDir, searchPattern))
            {
                if (expected.Contains(Path.GetFileName(existing))) continue;
                if (deleteAssetsInUnity) AssetDatabase.DeleteAsset(existing.Replace('\\', '/'));
                else File.Delete(existing);
            }
            foreach (string file in files)
                File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), true);
        }
    }
}
