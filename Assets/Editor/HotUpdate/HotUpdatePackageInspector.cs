using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using HybridCLR.Editor;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEditor.Compilation;
using UnityEngine;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;
using Yuki.HotUpdate;

namespace Yuki.Editor.HotUpdate
{
    public enum AuditSeverity
    {
        Info = 0,
        Warning = 1,
        Error = 2
    }

    public sealed class HotUpdateAuditIssue
    {
        public AuditSeverity Severity;
        public string Title;
        public string Detail;
        public string FixActionId;
    }

    public sealed class ProjectAssetEntryInfo
    {
        public string Address;
        public string AssetPath;
        public string GroupName;
        public string[] Labels;
        public bool IsRemote;
        public bool IsStaticContent;
        public long FileSizeBytes;
        public string AssetTypeName;
    }

    public sealed class ProjectAssemblyScopeInfo
    {
        public string AssemblyName;
        public bool IsHotUpdate;
        public string DeliveryNote;
        public string[] SourceFiles;
    }

    public sealed class ProjectScopeReport
    {
        public List<ProjectAssemblyScopeInfo> Assemblies = new List<ProjectAssemblyScopeInfo>();
        public List<ProjectAssetEntryInfo> RemoteAssets = new List<ProjectAssetEntryInfo>();
        public List<ProjectAssetEntryInfo> LocalAssets = new List<ProjectAssetEntryInfo>();
        public List<string> UnregisteredPrefabs = new List<string>();
        public List<HotUpdateAuditIssue> Issues = new List<HotUpdateAuditIssue>();
        public bool ContentGroupIsLocal;
        public DateTime GeneratedAt;
    }

    public sealed class DiscoveredPackageSource
    {
        public string DisplayName;
        public string SourceCategory;
        public string CatalogPath;
        public string PackageDirectory;
        public string HashPath;
        public DateTime LastModifiedUtc;
    }

    public sealed class CatalogAssetItem
    {
        public string PrimaryKey;
        public string InternalId;
        public string ResourceTypeName;
        public List<string> Labels = new List<string>();
        public List<string> AllKeys = new List<string>();
    }

    public sealed class CatalogBundleInfo
    {
        public string BundleKey;
        public string InternalId;
        public string FileName;
        public bool IsRemote;
        public long BundleSizeBytes;
        public string Hash;
        public bool ExistsOnDisk;
        public List<CatalogAssetItem> Assets = new List<CatalogAssetItem>();
    }

    public sealed class CatalogComparisonItem
    {
        public AuditSeverity Severity;
        public string Address;
        public string AssetPath;
        public string Reason;
    }

    public sealed class CatalogInspectionReport
    {
        public string SourceLabel;
        public string CatalogLocation;
        public string BuildResultHash;
        public string CatalogHashText;
        public DateTime InspectedAt;
        public List<CatalogBundleInfo> Bundles = new List<CatalogBundleInfo>();
        public List<CatalogComparisonItem> ComparisonFindings = new List<CatalogComparisonItem>();
        public int TotalAssetCount;
        public int RemoteBundleCount;
        public int LocalBundleCount;
        public long RemoteTotalBytes;
        public long LocalTotalBytes;
    }

    public static class HotUpdatePackageInspector
    {
        private static readonly HttpClient SharedHttpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(25)
        };

        public static ProjectScopeReport InspectProjectScope()
        {
            var report = new ProjectScopeReport { GeneratedAt = DateTime.Now };
            var hotAssemblies = new HashSet<string>(
                (IEnumerable<string>)SettingsUtil.HotUpdateAssemblyNamesExcludePreserved ?? Array.Empty<string>(),
                StringComparer.Ordinal);
            var compiledAssemblies = CompilationPipeline.GetAssemblies(AssembliesType.Player)
                .ToDictionary(a => a.name, a => a.sourceFiles.Select(p => p.Replace('\\', '/')).OrderBy(p => p, StringComparer.Ordinal).ToArray(), StringComparer.Ordinal);

            report.Assemblies.Add(new ProjectAssemblyScopeInfo
            {
                AssemblyName = "Config",
                IsHotUpdate = hotAssemblies.Contains("Config"),
                DeliveryNote = hotAssemblies.Contains("Config") ? "热更 DLL（HotUpdateDll 远端组）" : "未列入 HybridCLR 热更程序集",
                SourceFiles = compiledAssemblies.TryGetValue("Config", out var configFiles) ? configFiles : FindScripts("Assets/ConfigData")
            });
            report.Assemblies.Add(new ProjectAssemblyScopeInfo
            {
                AssemblyName = "Runtime",
                IsHotUpdate = hotAssemblies.Contains("Runtime"),
                DeliveryNote = hotAssemblies.Contains("Runtime") ? "热更 DLL（HotUpdateDll 远端组）" : "未列入 HybridCLR 热更程序集",
                SourceFiles = compiledAssemblies.TryGetValue("Runtime", out var runtimeFiles) ? runtimeFiles : FindScripts("Assets/Runtime")
            });
            report.Assemblies.Add(new ProjectAssemblyScopeInfo
            {
                AssemblyName = "Main",
                IsHotUpdate = false,
                DeliveryNote = "AOT 主包固定（含 Assets/Main 与全部 Main.asmref 目录，改动需发新主包）",
                SourceFiles = compiledAssemblies.TryGetValue("Main", out var mainFiles) ? mainFiles : FindScripts("Assets/Main")
            });

            var settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null)
            {
                report.Issues.Add(new HotUpdateAuditIssue
                {
                    Severity = AuditSeverity.Error,
                    Title = "未初始化 Addressables",
                    Detail = "找不到 AddressableAssetSettings，无法扫描热更资源组。"
                });
                return report;
            }

            var registeredPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var group in settings.groups)
            {
                if (group == null || group.ReadOnly) continue;
                var bundleSchema = group.GetSchema<BundledAssetGroupSchema>();
                if (bundleSchema == null || !bundleSchema.IncludeInBuild) continue;

                var contentUpdateSchema = group.GetSchema<ContentUpdateGroupSchema>();
                bool isRemote = IsRemoteSchema(settings, bundleSchema);
                bool isStatic = contentUpdateSchema != null && contentUpdateSchema.StaticContent;

                if (group.Name == HotUpdateSetup.ContentGroup && !isRemote)
                {
                    report.ContentGroupIsLocal = true;
                    report.Issues.Add(new HotUpdateAuditIssue
                    {
                        Severity = AuditSeverity.Warning,
                        Title = "HotUpdateContent 当前是本地路径（无法远程热更）",
                        Detail = "场景（SampleScene）、UI 预制体与配置表将打进主包，线上发补丁无法更新它们。",
                        FixActionId = "fix-content-remote"
                    });
                }

                if ((group.Name == HotUpdateSetup.ContentGroup || group.Name == HotUpdateSetup.HotGroup) && isStatic)
                {
                    report.Issues.Add(new HotUpdateAuditIssue
                    {
                        Severity = AuditSeverity.Warning,
                        Title = $"{group.Name} 被标记为 StaticContent",
                        Detail = "静态内容组在构建增量补丁时会阻止修改，热更组应关闭 StaticContent。",
                        FixActionId = "fix-content-remote"
                    });
                }

                foreach (var entry in group.entries)
                {
                    if (entry == null) continue;
                    string path = entry.AssetPath ?? string.Empty;
                    registeredPaths.Add(path);
                    long size = File.Exists(path) ? new FileInfo(path).Length : 0;
                    var mainType = AssetDatabase.GetMainAssetTypeAtPath(path);
                    var info = new ProjectAssetEntryInfo
                    {
                        Address = entry.address,
                        AssetPath = path,
                        GroupName = group.Name,
                        Labels = entry.labels.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
                        IsRemote = isRemote,
                        IsStaticContent = isStatic,
                        FileSizeBytes = size,
                        AssetTypeName = mainType != null ? mainType.Name : Path.GetExtension(path)
                    };

                    if (isRemote) report.RemoteAssets.Add(info);
                    else report.LocalAssets.Add(info);
                }
            }

            report.RemoteAssets = report.RemoteAssets
                .OrderBy(item => item.GroupName, StringComparer.Ordinal)
                .ThenBy(item => item.Address, StringComparer.Ordinal)
                .ToList();
            report.LocalAssets = report.LocalAssets
                .OrderBy(item => item.GroupName, StringComparer.Ordinal)
                .ThenBy(item => item.Address, StringComparer.Ordinal)
                .ToList();

            if (Directory.Exists(HotUpdateSetup.PrefabRoot))
            {
                foreach (string file in Directory.GetFiles(HotUpdateSetup.PrefabRoot, "*.prefab", SearchOption.AllDirectories))
                {
                    string normalized = file.Replace('\\', '/');
                    if (!registeredPaths.Contains(normalized))
                        report.UnregisteredPrefabs.Add(normalized);
                }
            }

            if (report.UnregisteredPrefabs.Count > 0)
            {
                report.Issues.Add(new HotUpdateAuditIssue
                {
                    Severity = AuditSeverity.Error,
                    Title = $"发现 {report.UnregisteredPrefabs.Count} 个未加入 Addressables 的热更预制体",
                    Detail = string.Join("\n", report.UnregisteredPrefabs),
                    FixActionId = "fix-register-content"
                });
            }

            CheckRequiredContentAsset(report, settings, HotUpdateSetup.MainScenePath, "业务主场景 SampleScene.unity");
            CheckRequiredContentAsset(report, settings, "Assets/ConfigData/Configs/ConfData.bytes", "配置表 ConfData.bytes");
            foreach (string path in HotUpdateSetup.FindGuideDefinitions())
                CheckRequiredContentAsset(report, settings, path, $"引导 {Path.GetFileNameWithoutExtension(path)}");
            foreach (string path in HotUpdateSetup.FindDialogueContainers())
                CheckRequiredContentAsset(report, settings, path, $"对话 {Path.GetFileNameWithoutExtension(path)}");

            return report;
        }

        public static List<DiscoveredPackageSource> DiscoverPackages(HotUpdateEnvironmentConfig config)
        {
            var results = new List<DiscoveredPackageSource>();
            var seenCatalogs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. 扫描工程本地 ServerData 产物目录
            var buildRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ServerData" };
            if (config?.environments != null)
            {
                foreach (var env in config.environments)
                {
                    string root = HotUpdateEnvironmentConfig.NormalizeRelativePath(env?.remoteBuildRoot);
                    if (!string.IsNullOrEmpty(root)) buildRoots.Add(root);
                }
            }

            foreach (string root in buildRoots)
            {
                string fullRoot = Path.GetFullPath(root);
                ScanCatalogsInRoot(fullRoot, "本地构建", results, seenCatalogs);
            }

            // 2. 扫描 Git 缓存中所有已同步的线上历史/当前版本包
            string gitCacheRoot = Path.GetFullPath(Path.Combine("Library", "HotUpdateGitCache"));
            if (Directory.Exists(gitCacheRoot))
            {
                foreach (string repoDir in Directory.GetDirectories(gitCacheRoot))
                {
                    string repoLabel = "线上 Git 缓存 (" + Path.GetFileName(repoDir) + ")";
                    ScanCatalogsInRoot(repoDir, repoLabel, results, seenCatalogs);
                }
            }

            return results
                .OrderByDescending(item => item.LastModifiedUtc)
                .ThenBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static CatalogInspectionReport InspectCatalogFile(
            string catalogPath,
            string sourceLabel,
            ProjectScopeReport expectedScope = null)
        {
            if (string.IsNullOrWhiteSpace(catalogPath) || !File.Exists(catalogPath))
                throw new FileNotFoundException($"找不到 Catalog 文件：{catalogPath}");

            string json = File.ReadAllText(catalogPath);
            string packageDir = Path.GetDirectoryName(catalogPath);
            string hashPath = Path.ChangeExtension(catalogPath, ".hash");
            string hashText = File.Exists(hashPath) ? File.ReadAllText(hashPath).Trim() : "";

            return ParseCatalogJson(json, sourceLabel, catalogPath, hashText, packageDir, expectedScope);
        }

        public static async Task<CatalogInspectionReport> FetchOnlineCatalogAsync(
            HotUpdateEnvironment environment,
            string version,
            BuildTarget target,
            ProjectScopeReport expectedScope = null)
        {
            HotUpdateEnvironmentConfig.ValidateEnvironment(environment);
            if (environment.isolateByVersion) HotUpdateEnvironmentConfig.ValidateVersion(version);

            string baseUrl = HotUpdateEnvironmentConfig.ResolveRemoteLoadUrl(environment, version, target).TrimEnd('/');
            string catalogFileName = $"catalog_{version}.json";
            string hashFileName = $"catalog_{version}.hash";
            string cacheBust = "?t=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            string catalogUrl = $"{baseUrl}/{catalogFileName}";
            string hashUrl = $"{baseUrl}/{hashFileName}";

            string catalogJson;
            using (var request = new HttpRequestMessage(HttpMethod.Get, catalogUrl + cacheBust))
            {
                request.Headers.TryAddWithoutValidation("Cache-Control", "no-cache");
                using (var response = await SharedHttpClient.SendAsync(request))
                {
                    if (!response.IsSuccessStatusCode)
                        throw new InvalidOperationException($"拉取线上 Catalog 失败（HTTP {(int)response.StatusCode}）：{catalogUrl}");
                    catalogJson = await response.Content.ReadAsStringAsync();
                }
            }

            string hashText = "";
            try
            {
                using (var hashReq = new HttpRequestMessage(HttpMethod.Get, hashUrl + cacheBust))
                {
                    hashReq.Headers.TryAddWithoutValidation("Cache-Control", "no-cache");
                    using (var hashResp = await SharedHttpClient.SendAsync(hashReq))
                    {
                        if (hashResp.IsSuccessStatusCode)
                            hashText = (await hashResp.Content.ReadAsStringAsync()).Trim();
                    }
                }
            }
            catch
            {
                // Hash 读取失败不阻断 Catalog 预览。
            }

            return ParseCatalogJson(
                catalogJson,
                $"线上实时 CDN（{environment.name} / v{version} / {target}）",
                catalogUrl,
                hashText,
                packageDirectoryOnDisk: null,
                expectedScope: expectedScope);
        }

        public static CatalogInspectionReport ParseCatalogJson(
            string catalogJson,
            string sourceLabel,
            string catalogLocation,
            string catalogHashText = "",
            string packageDirectoryOnDisk = null,
            ProjectScopeReport expectedScope = null)
        {
            if (string.IsNullOrWhiteSpace(catalogJson))
                throw new InvalidOperationException("Catalog JSON 内容为空。");

            var catalogData = JsonUtility.FromJson<ContentCatalogData>(catalogJson);
            if (catalogData == null)
                throw new InvalidOperationException("无法反序列化 ContentCatalogData，请确认文件是合法的 Addressables Catalog JSON。");

            var locator = catalogData.CreateLocator();
            var locationToKeys = new Dictionary<IResourceLocation, HashSet<string>>();
            foreach (object rawKey in locator.Keys)
            {
                if (rawKey == null) continue;
                string keyText = rawKey.ToString();
                if (!locator.Locate(rawKey, null, out var locations) || locations == null) continue;
                foreach (var loc in locations)
                {
                    if (loc == null) continue;
                    if (!locationToKeys.TryGetValue(loc, out var set))
                    {
                        set = new HashSet<string>(StringComparer.Ordinal);
                        locationToKeys.Add(loc, set);
                    }
                    set.Add(keyText);
                }
            }

            var bundlesByPrimaryKey = new Dictionary<string, CatalogBundleInfo>(StringComparer.Ordinal);
            var assetLocations = new List<IResourceLocation>();

            foreach (var loc in locationToKeys.Keys)
            {
                bool isBundle = loc.ResourceType == typeof(IAssetBundleResource) ||
                                (loc.ProviderId != null && loc.ProviderId.IndexOf("AssetBundleProvider", StringComparison.Ordinal) >= 0);
                if (isBundle)
                {
                    if (bundlesByPrimaryKey.ContainsKey(loc.PrimaryKey)) continue;
                    var options = loc.Data as AssetBundleRequestOptions;
                    bool isRemote = IsRemoteUrl(loc.InternalId);
                    string fileName = ExtractBundleRelativeName(loc.InternalId, loc.PrimaryKey);
                    bool existsOnDisk = CheckBundleExistsOnDisk(packageDirectoryOnDisk, fileName, loc.PrimaryKey);
                    bundlesByPrimaryKey[loc.PrimaryKey] = new CatalogBundleInfo
                    {
                        BundleKey = loc.PrimaryKey,
                        InternalId = loc.InternalId,
                        FileName = fileName,
                        IsRemote = isRemote,
                        BundleSizeBytes = options != null ? options.BundleSize : 0,
                        Hash = options != null ? options.Hash : "",
                        ExistsOnDisk = existsOnDisk
                    };
                }
                else if (loc.Dependencies != null && loc.Dependencies.Count > 0)
                {
                    assetLocations.Add(loc);
                }
            }

            var knownLabels = new HashSet<string>(StringComparer.Ordinal)
            {
                HotUpdateSettings.HotfixLabel,
                HotUpdateSettings.AotLabel,
                HotUpdateSettings.ContentLabel,
                "default"
            };
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings != null)
            {
                foreach (string label in settings.GetLabels())
                    knownLabels.Add(label);
            }

            var catalogAssetLookup = new Dictionary<string, (CatalogBundleInfo bundle, CatalogAssetItem item)>(StringComparer.Ordinal);
            foreach (var assetLoc in assetLocations)
            {
                var allKeys = locationToKeys.TryGetValue(assetLoc, out var keys)
                    ? keys.OrderBy(k => k, StringComparer.Ordinal).ToList()
                    : new List<string>();
                var labels = allKeys.Where(knownLabels.Contains).ToList();

                var item = new CatalogAssetItem
                {
                    PrimaryKey = assetLoc.PrimaryKey,
                    InternalId = assetLoc.InternalId,
                    ResourceTypeName = assetLoc.ResourceType != null ? assetLoc.ResourceType.Name : "Object",
                    Labels = labels,
                    AllKeys = allKeys
                };

                var bundleDep = assetLoc.Dependencies.FirstOrDefault(dep => dep != null && bundlesByPrimaryKey.ContainsKey(dep.PrimaryKey));
                if (bundleDep != null && bundlesByPrimaryKey.TryGetValue(bundleDep.PrimaryKey, out var bundle))
                {
                    bundle.Assets.Add(item);
                    if (!catalogAssetLookup.ContainsKey(item.PrimaryKey))
                        catalogAssetLookup.Add(item.PrimaryKey, (bundle, item));
                }
            }

            var orderedBundles = bundlesByPrimaryKey.Values
                .OrderByDescending(b => b.IsRemote)
                .ThenBy(b => b.FileName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var bundle in orderedBundles)
            {
                bundle.Assets = bundle.Assets
                    .OrderBy(a => a.PrimaryKey, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            var report = new CatalogInspectionReport
            {
                SourceLabel = sourceLabel,
                CatalogLocation = catalogLocation,
                BuildResultHash = catalogData.BuildResultHash ?? "",
                CatalogHashText = catalogHashText ?? "",
                InspectedAt = DateTime.Now,
                Bundles = orderedBundles,
                TotalAssetCount = orderedBundles.Sum(b => b.Assets.Count),
                RemoteBundleCount = orderedBundles.Count(b => b.IsRemote),
                LocalBundleCount = orderedBundles.Count(b => !b.IsRemote),
                RemoteTotalBytes = orderedBundles.Where(b => b.IsRemote).Sum(b => b.BundleSizeBytes),
                LocalTotalBytes = orderedBundles.Where(b => !b.IsRemote).Sum(b => b.BundleSizeBytes)
            };

            if (expectedScope != null)
                CompareWithExpectedScope(report, expectedScope, catalogAssetLookup);

            return report;
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes <= 0) return "0 B";
            if (bytes < 1024) return $"{bytes} B";
            if (bytes < 1024 * 1024) return $"{bytes / 1024f:F1} KB";
            return $"{bytes / (1024f * 1024f):F2} MB";
        }

        private static void CompareWithExpectedScope(
            CatalogInspectionReport report,
            ProjectScopeReport expectedScope,
            Dictionary<string, (CatalogBundleInfo bundle, CatalogAssetItem item)> catalogLookup)
        {
            foreach (var expected in expectedScope.RemoteAssets)
            {
                if (!catalogLookup.TryGetValue(expected.Address, out var found))
                {
                    report.ComparisonFindings.Add(new CatalogComparisonItem
                    {
                        Severity = AuditSeverity.Error,
                        Address = expected.Address,
                        AssetPath = expected.AssetPath,
                        Reason = "缺失：当前工程预期热更该资源，但此包 Catalog 中未包含。"
                    });
                }
                else if (!found.bundle.IsRemote)
                {
                    report.ComparisonFindings.Add(new CatalogComparisonItem
                    {
                        Severity = AuditSeverity.Warning,
                        Address = expected.Address,
                        AssetPath = expected.AssetPath,
                        Reason = $"路径错位：该资源在工程中为 Remote，但此包中打进了本地 Bundle（{found.bundle.FileName}），无法通过 CDN 热更。"
                    });
                }
            }
        }

        private static void CheckRequiredContentAsset(
            ProjectScopeReport report,
            AddressableAssetSettings settings,
            string assetPath,
            string friendlyName)
        {
            string guid = AssetDatabase.AssetPathToGUID(assetPath);
            var entry = string.IsNullOrEmpty(guid) ? null : settings.FindAssetEntry(guid);
            if (entry == null)
            {
                report.Issues.Add(new HotUpdateAuditIssue
                {
                    Severity = AuditSeverity.Error,
                    Title = $"{friendlyName} 未注册到 Addressables",
                    Detail = assetPath,
                    FixActionId = "fix-register-content"
                });
                return;
            }

            if (!entry.labels.Contains(HotUpdateSettings.ContentLabel))
            {
                report.Issues.Add(new HotUpdateAuditIssue
                {
                    Severity = AuditSeverity.Warning,
                    Title = $"{friendlyName} 缺少 content 标签",
                    Detail = $"{assetPath}（启动器按 hotfix / aot / content 标签下载依赖）",
                    FixActionId = "fix-register-content"
                });
            }
        }

        private static bool IsRemoteSchema(AddressableAssetSettings settings, BundledAssetGroupSchema schema)
        {
            string loadName = schema.LoadPath.GetName(settings);
            if (string.Equals(loadName, AddressableAssetSettings.kRemoteLoadPath, StringComparison.Ordinal)) return true;
            string value = schema.LoadPath.GetValue(settings) ?? string.Empty;
            return IsRemoteUrl(value);
        }

        private static bool IsRemoteUrl(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return false;
            return value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                   value.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        }

        private static void ScanCatalogsInRoot(
            string rootDirectory,
            string category,
            List<DiscoveredPackageSource> results,
            HashSet<string> seen)
        {
            if (!Directory.Exists(rootDirectory)) return;
            foreach (string file in Directory.GetFiles(rootDirectory, "catalog_*.json", SearchOption.AllDirectories))
            {
                string full = Path.GetFullPath(file);
                if (!seen.Add(full)) continue;
                string dir = Path.GetDirectoryName(full) ?? rootDirectory;
                string relative = GetRelativeDisplay(rootDirectory, dir);
                string catalogName = Path.GetFileName(full);
                string hashPath = Path.ChangeExtension(full, ".hash");
                results.Add(new DiscoveredPackageSource
                {
                    SourceCategory = category,
                    DisplayName = $"[{category}] {relative} ({catalogName})",
                    CatalogPath = full,
                    PackageDirectory = dir,
                    HashPath = File.Exists(hashPath) ? hashPath : "",
                    LastModifiedUtc = File.GetLastWriteTimeUtc(full)
                });
            }
        }

        private static string GetRelativeDisplay(string root, string target)
        {
            string normalizedRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string normalizedTarget = Path.GetFullPath(target);
            if (normalizedTarget.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            {
                string rel = normalizedTarget.Substring(normalizedRoot.Length)
                    .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    .Replace('\\', '/');
                return string.IsNullOrEmpty(rel) ? "." : rel;
            }
            return normalizedTarget;
        }

        private static string ExtractBundleRelativeName(string internalId, string primaryKey)
        {
            if (!string.IsNullOrWhiteSpace(primaryKey) && primaryKey.EndsWith(".bundle", StringComparison.OrdinalIgnoreCase))
                return primaryKey.Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(internalId)) return primaryKey ?? "";
            string normalized = internalId.Replace('\\', '/');
            int idx = normalized.LastIndexOf('/');
            return idx >= 0 ? normalized.Substring(idx + 1) : normalized;
        }

        private static bool CheckBundleExistsOnDisk(string packageDirectoryOnDisk, string fileName, string primaryKey)
        {
            if (string.IsNullOrWhiteSpace(packageDirectoryOnDisk) || !Directory.Exists(packageDirectoryOnDisk))
                return false;
            string candidate1 = Path.Combine(packageDirectoryOnDisk, (fileName ?? "").Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(candidate1)) return true;
            string candidate2 = Path.Combine(packageDirectoryOnDisk, (primaryKey ?? "").Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(candidate2);
        }

        private static string[] FindScripts(string rootFolder)
        {
            if (!Directory.Exists(rootFolder)) return Array.Empty<string>();
            return Directory.GetFiles(rootFolder, "*.cs", SearchOption.AllDirectories)
                .Select(p => p.Replace('\\', '/'))
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToArray();
        }
    }
}
