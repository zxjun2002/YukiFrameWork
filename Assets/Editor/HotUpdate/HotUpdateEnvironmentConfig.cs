using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.Build;
using UnityEngine;

namespace Yuki.Editor.HotUpdate
{
    public enum HotUpdatePublishMode
    {
        None = 0,
        GitPush = 1
    }

    [Serializable]
    public sealed class HotUpdateEnvironment
    {
        public string name = "Dev";
        public string description = "";
        public string cdnBaseUrl = "http://127.0.0.1:8000";
        public string remoteBuildRoot = "ServerData";
        public string pathPrefix = "";
        public bool isolateByVersion = true;
        public HotUpdatePublishMode publishMode = HotUpdatePublishMode.None;
        public string gitRepoUrl = "";
        public string gitBranch = "main";
        public bool autoPublishAfterBuild;
        public bool pruneRemovedFiles;

        public HotUpdateEnvironment Clone() => new HotUpdateEnvironment
        {
            name = name,
            description = description,
            cdnBaseUrl = cdnBaseUrl,
            remoteBuildRoot = remoteBuildRoot,
            pathPrefix = pathPrefix,
            isolateByVersion = isolateByVersion,
            publishMode = publishMode,
            gitRepoUrl = gitRepoUrl,
            gitBranch = gitBranch,
            autoPublishAfterBuild = autoPublishAfterBuild,
            pruneRemovedFiles = pruneRemovedFiles
        };
    }

    public sealed class HotUpdateEnvironmentConfig : ScriptableObject
    {
        public const string AssetPath = "Assets/Editor/HotUpdate/HotUpdateEnvironmentConfig.asset";
        public const string VersionToken = "[UnityEditor.PlayerSettings.bundleVersion]";
        public const string BuildTargetToken = "[BuildTarget]";
        private const string ProfilePrefix = "Env_";

        public string selectedEnvironmentName = "Dev";
        public string outputRoot = "Builds";
        public bool enablePreBuildCheck = true;
        public bool runAfterBuild;
        public List<HotUpdateEnvironment> environments = new List<HotUpdateEnvironment>();

        public static HotUpdateEnvironmentConfig LoadOrCreate()
        {
            var config = AssetDatabase.LoadAssetAtPath<HotUpdateEnvironmentConfig>(AssetPath);
            if (config == null)
            {
                string directory = Path.GetDirectoryName(AssetPath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                config = CreateInstance<HotUpdateEnvironmentConfig>();
                config.ResetDefaults();
                AssetDatabase.CreateAsset(config, AssetPath);
                AssetDatabase.SaveAssets();
            }
            else if (config.environments == null || config.environments.Count == 0)
            {
                config.ResetDefaults();
                config.Save();
            }
            return config;
        }

        public void ResetDefaults()
        {
            environments = new List<HotUpdateEnvironment>
            {
                new HotUpdateEnvironment
                {
                    name = "Local",
                    description = "本机静态文件服务测试（python -m http.server 8000 --directory ServerData）",
                    cdnBaseUrl = "http://127.0.0.1:8000",
                    remoteBuildRoot = "ServerData",
                    pathPrefix = "local",
                    isolateByVersion = true,
                    publishMode = HotUpdatePublishMode.None,
                    gitRepoUrl = "",
                    gitBranch = "main",
                    autoPublishAfterBuild = false,
                    pruneRemovedFiles = false
                },
                new HotUpdateEnvironment
                {
                    name = "Dev",
                    description = "GitHub Pages 开发测试环境",
                    cdnBaseUrl = "https://zxjun2002.github.io/yuki-hotupdate-cdn",
                    remoteBuildRoot = "ServerData",
                    pathPrefix = "dev",
                    isolateByVersion = true,
                    publishMode = HotUpdatePublishMode.GitPush,
                    gitRepoUrl = "https://github.com/zxjun2002/yuki-hotupdate-cdn.git",
                    gitBranch = "main",
                    autoPublishAfterBuild = true,
                    pruneRemovedFiles = false
                },
                new HotUpdateEnvironment
                {
                    name = "Release",
                    description = "GitHub Pages 正式发布环境",
                    cdnBaseUrl = "https://zxjun2002.github.io/yuki-hotupdate-cdn",
                    remoteBuildRoot = "ServerData",
                    pathPrefix = "release",
                    isolateByVersion = true,
                    publishMode = HotUpdatePublishMode.GitPush,
                    gitRepoUrl = "https://github.com/zxjun2002/yuki-hotupdate-cdn.git",
                    gitBranch = "main",
                    autoPublishAfterBuild = false,
                    pruneRemovedFiles = false
                }
            };
            if (string.IsNullOrWhiteSpace(selectedEnvironmentName) || FindEnvironment(selectedEnvironmentName) == null)
                selectedEnvironmentName = "Dev";
            if (string.IsNullOrWhiteSpace(outputRoot))
                outputRoot = "Builds";
        }

        public HotUpdateEnvironment GetSelectedEnvironment()
        {
            if (environments == null || environments.Count == 0) return null;
            return FindEnvironment(selectedEnvironmentName) ?? environments[0];
        }

        public HotUpdateEnvironment FindEnvironment(string environmentName)
        {
            if (environments == null || string.IsNullOrWhiteSpace(environmentName)) return null;
            return environments.FirstOrDefault(item =>
                item != null && string.Equals(item.name, environmentName, StringComparison.OrdinalIgnoreCase));
        }

        public HotUpdateEnvironment AddEnvironment(string baseName = "Custom")
        {
            if (environments == null) environments = new List<HotUpdateEnvironment>();
            string candidate = string.IsNullOrWhiteSpace(baseName) ? "Custom" : baseName.Trim();
            string uniqueName = candidate;
            int suffix = 1;
            while (FindEnvironment(uniqueName) != null)
                uniqueName = $"{candidate}_{suffix++}";

            var created = new HotUpdateEnvironment
            {
                name = uniqueName,
                description = "自定义环境",
                cdnBaseUrl = "https://zxjun2002.github.io/yuki-hotupdate-cdn",
                remoteBuildRoot = "ServerData",
                pathPrefix = uniqueName.ToLowerInvariant(),
                isolateByVersion = true,
                publishMode = HotUpdatePublishMode.GitPush,
                gitRepoUrl = "https://github.com/zxjun2002/yuki-hotupdate-cdn.git",
                gitBranch = "main",
                autoPublishAfterBuild = false,
                pruneRemovedFiles = false
            };
            environments.Add(created);
            Save();
            return created;
        }

        public bool RemoveEnvironment(string environmentName)
        {
            if (environments == null || environments.Count <= 1) return false;
            int index = environments.FindIndex(item =>
                item != null && string.Equals(item.name, environmentName, StringComparison.OrdinalIgnoreCase));
            if (index < 0) return false;
            environments.RemoveAt(index);
            if (FindEnvironment(selectedEnvironmentName) == null && environments.Count > 0)
                selectedEnvironmentName = environments[0].name;
            Save();
            return true;
        }

        public void Save()
        {
            EditorUtility.SetDirty(this);
            AssetDatabase.SaveAssets();
        }

        public static string GetProfileName(HotUpdateEnvironment environment)
        {
            if (environment == null || string.IsNullOrWhiteSpace(environment.name))
                throw new BuildFailedException("环境名称不能为空。");
            return ProfilePrefix + environment.name.Trim();
        }

        public static string NormalizeRelativePath(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            string normalized = value.Trim().Replace('\\', '/').Trim('/');
            return normalized;
        }

        public static string BuildRelativeTemplate(HotUpdateEnvironment environment)
        {
            if (environment == null) throw new BuildFailedException("未选择热更环境。");
            var segments = new List<string>();
            string prefix = NormalizeRelativePath(environment.pathPrefix);
            if (!string.IsNullOrEmpty(prefix)) segments.Add(prefix);
            if (environment.isolateByVersion) segments.Add(VersionToken);
            segments.Add(BuildTargetToken);
            return string.Join("/", segments);
        }

        public static string BuildRemoteBuildPath(HotUpdateEnvironment environment)
        {
            if (environment == null) throw new BuildFailedException("未选择热更环境。");
            string root = NormalizeRelativePath(environment.remoteBuildRoot);
            if (string.IsNullOrEmpty(root)) root = "ServerData";
            return root + "/" + BuildRelativeTemplate(environment);
        }

        public static string BuildRemoteLoadPath(HotUpdateEnvironment environment)
        {
            if (environment == null) throw new BuildFailedException("未选择热更环境。");
            string baseUrl = (environment.cdnBaseUrl ?? string.Empty).Trim().TrimEnd('/');
            return baseUrl + "/" + BuildRelativeTemplate(environment);
        }

        public static string ResolveRelativeDirectory(HotUpdateEnvironment environment, string version, BuildTarget target)
        {
            if (environment == null) throw new BuildFailedException("未选择热更环境。");
            var segments = new List<string>();
            string prefix = NormalizeRelativePath(environment.pathPrefix);
            if (!string.IsNullOrEmpty(prefix)) segments.Add(prefix);
            if (environment.isolateByVersion) segments.Add((version ?? string.Empty).Trim());
            segments.Add(target.ToString());
            return string.Join("/", segments);
        }

        public static string ResolveRemoteBuildDirectory(HotUpdateEnvironment environment, string version, BuildTarget target)
        {
            if (environment == null) throw new BuildFailedException("未选择热更环境。");
            string root = NormalizeRelativePath(environment.remoteBuildRoot);
            if (string.IsNullOrEmpty(root)) root = "ServerData";
            return root + "/" + ResolveRelativeDirectory(environment, version, target);
        }

        public static string ResolveRemoteLoadUrl(HotUpdateEnvironment environment, string version, BuildTarget target)
        {
            if (environment == null) throw new BuildFailedException("未选择热更环境。");
            string baseUrl = (environment.cdnBaseUrl ?? string.Empty).Trim().TrimEnd('/');
            return baseUrl + "/" + ResolveRelativeDirectory(environment, version, target);
        }

        public static void ValidateVersion(string version)
        {
            if (string.IsNullOrWhiteSpace(version))
                throw new BuildFailedException("主版本号不能为空。");
            string trimmed = version.Trim();
            if (trimmed != version || trimmed.Contains("..") || trimmed.Contains("/") || trimmed.Contains("\\") ||
                trimmed.Any(char.IsWhiteSpace) || trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new BuildFailedException($"主版本号格式无效：{version}（不能包含空格、斜杠或非法路径字符）。");
        }

        public static void ValidateEnvironment(HotUpdateEnvironment environment, IEnumerable<HotUpdateEnvironment> allEnvironments = null)
        {
            if (environment == null)
                throw new BuildFailedException("未找到有效的环境配置。");
            if (string.IsNullOrWhiteSpace(environment.name))
                throw new BuildFailedException("环境名称不能为空。");
            string name = environment.name.Trim();
            if (name.Contains("/") || name.Contains("\\") || name.Contains("..") || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new BuildFailedException($"环境名称包含非法字符：{environment.name}");

            if (allEnvironments != null && allEnvironments.Count(item =>
                    item != null && string.Equals(item.name?.Trim(), name, StringComparison.OrdinalIgnoreCase)) > 1)
                throw new BuildFailedException($"存在重复的环境名称：{name}");

            string baseUrl = (environment.cdnBaseUrl ?? string.Empty).Trim();
            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                throw new BuildFailedException($"环境「{name}」的 CDN 根地址必须是有效的 http:// 或 https:// URL。");

            string buildRoot = NormalizeRelativePath(environment.remoteBuildRoot);
            if (string.IsNullOrEmpty(buildRoot) || ContainsParentTraversal(buildRoot))
                throw new BuildFailedException($"环境「{name}」的远程构建根目录无效：{environment.remoteBuildRoot}");

            string prefix = NormalizeRelativePath(environment.pathPrefix);
            if (ContainsParentTraversal(prefix) || HasInvalidRelativeSegments(prefix))
                throw new BuildFailedException($"环境「{name}」的目录前缀无效：{environment.pathPrefix}");

            if (environment.publishMode == HotUpdatePublishMode.GitPush)
            {
                if (string.IsNullOrWhiteSpace(environment.gitRepoUrl))
                    throw new BuildFailedException($"环境「{name}」启用了 Git 自动发布，但未填写 Git 仓库地址。");
                string branch = (environment.gitBranch ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(branch) || branch.Contains("..") || branch.Any(char.IsWhiteSpace))
                    throw new BuildFailedException($"环境「{name}」的 Git 分支名无效：{environment.gitBranch}");
            }
        }

        public static void ApplyToAddressables(HotUpdateEnvironment environment, AddressableAssetSettings settings = null)
        {
            ValidateEnvironment(environment);
            settings ??= AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null)
                throw new BuildFailedException("缺少 Addressables 配置，请先初始化 Addressables。");

            string profileName = GetProfileName(environment);
            string profileId = settings.profileSettings.GetProfileId(profileName);
            if (string.IsNullOrEmpty(profileId))
            {
                string baseProfileId = settings.profileSettings.GetProfileId("Default");
                if (string.IsNullOrEmpty(baseProfileId)) baseProfileId = settings.activeProfileId;
                profileId = settings.profileSettings.AddProfile(profileName, baseProfileId);
            }

            string buildPath = BuildRemoteBuildPath(environment);
            string loadPath = BuildRemoteLoadPath(environment);
            settings.profileSettings.SetValue(profileId, AddressableAssetSettings.kRemoteBuildPath, buildPath);
            settings.profileSettings.SetValue(profileId, AddressableAssetSettings.kRemoteLoadPath, loadPath);
            settings.activeProfileId = profileId;
            settings.BuildRemoteCatalog = true;
            settings.RemoteCatalogBuildPath.SetVariableByName(settings, AddressableAssetSettings.kRemoteBuildPath);
            settings.RemoteCatalogLoadPath.SetVariableByName(settings, AddressableAssetSettings.kRemoteLoadPath);
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
        }

        private static bool ContainsParentTraversal(string relativePath)
        {
            if (string.IsNullOrEmpty(relativePath)) return false;
            return relativePath.Split('/').Any(segment => segment == "..");
        }

        private static bool HasInvalidRelativeSegments(string relativePath)
        {
            if (string.IsNullOrEmpty(relativePath)) return false;
            char[] invalid = Path.GetInvalidFileNameChars();
            return relativePath.Split('/').Any(segment =>
                string.IsNullOrWhiteSpace(segment) || segment == "." || segment.IndexOfAny(invalid) >= 0);
        }
    }
}
