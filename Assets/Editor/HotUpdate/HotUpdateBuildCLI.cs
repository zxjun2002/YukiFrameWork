using System;
using System.IO;
using System.Linq;
using HybridCLR.Editor.Installer;
using HybridCLR.Editor.Settings;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Yuki.Editor.HotUpdate
{
    /// <summary>
    /// 无头（BatchMode）CI/CD 构建入口，供 GitHub Actions 或命令行流水线调用。
    ///
    /// 主包构建需拆分为两次 Unity 进程调用，以确保 HybridCLR 生成的 AOTGenericReferences.cs / link.xml 完成编译：
    ///   1. -executeMethod Yuki.Editor.HotUpdate.HotUpdateBuildCLI.PrepareBaseBuild
    ///   2. -executeMethod Yuki.Editor.HotUpdate.HotUpdateBuildCLI.FinishBaseBuild
    ///
    /// 热更补丁构建可单次进程完成：
    ///   -executeMethod Yuki.Editor.HotUpdate.HotUpdateBuildCLI.BuildPatch
    /// </summary>
    public static class HotUpdateBuildCLI
    {
        private const string GitHubHybridClrRepo = "https://github.com/focus-creative-games/hybridclr.git";
        private const string GitHubIl2CppPlusRepo = "https://github.com/focus-creative-games/il2cpp_plus.git";
        private const string DefaultOutputRoot = "Builds/CI";
        private const string DefaultSummaryPath = "Builds/ci_build_summary.json";

        [Serializable]
        private sealed class CiBuildSummary
        {
            public string environment;
            public string buildTarget;
            public string version;
            public string buildKind;
            public string remoteBuildDir;
            public string relativeCdnDir;
            public string cdnUrl;
            public string baselineArchiveDir;
            public string playerOutputPath;
            public string playerOutputDir;
        }

        private sealed class CliOptions
        {
            public string EnvironmentName;
            public string Version;
            public int? BuildCode;
            public string OutputRoot;
            public string SummaryPath;
            public bool Development;
            public bool BuildAppBundle;
            public string AndroidArch;
            public string HybridClrSource;
            public string BaselineDir;
            public bool CompileDlls;
        }

        /// <summary>
        /// 主包构建第 1 步：自动安装 HybridCLR（如未安装）并生成主包 DLL、AOT 裁剪基线与 AOTGenericReferences。
        /// 完成后退出 Unity 进程，由第 2 步重新启动 Unity 以编译新生成的 AOT 脚本。
        /// </summary>
        public static void PrepareBaseBuild()
        {
            RunBatch(nameof(PrepareBaseBuild), () =>
            {
                var options = ParseOptions();
                var target = EditorUserBuildSettings.activeBuildTarget;
                var env = ResolveAndApplyEnvironment(options);

                EnsurePlatformSettings(target, options);
                EnsureHybridClrInstalled(options.HybridClrSource);

                Debug.Log($"[HotUpdateCI] Step 1/2: GenerateBaseContent (Env={env.name}, Target={target}, Version={PlayerSettings.bundleVersion})");
                HotUpdateBuild.GenerateBaseContent();
                AssetDatabase.SaveAssets();
            });
        }

        /// <summary>
        /// 主包构建第 2 步：构建 Addressables、归档主包基线并构建 IL2CPP Player。
        /// </summary>
        public static void FinishBaseBuild()
        {
            RunBatch(nameof(FinishBaseBuild), () =>
            {
                var options = ParseOptions();
                var target = EditorUserBuildSettings.activeBuildTarget;
                var env = ResolveAndApplyEnvironment(options);
                string version = PlayerSettings.bundleVersion;

                EnsurePlatformSettings(target, options);
                ConfigureAndroidKeystoreFromEnv(target);

                Debug.Log($"[HotUpdateCI] Step 2/2: BuildAddressables (Env={env.name}, Target={target}, Version={version})");
                HotUpdateBuild.BuildAddressables();

                var archived = HotUpdateBaselineArchive.ArchiveCurrentBaseline(env.name, target, version);

                string playerOutputPath = ResolvePlayerOutputPath(options.OutputRoot, env.name, target, options.BuildAppBundle);
                string playerOutputDir = Path.GetDirectoryName(playerOutputPath) ?? options.OutputRoot;
                Directory.CreateDirectory(playerOutputDir);

                Debug.Log($"[HotUpdateCI] Building IL2CPP Player -> {playerOutputPath}");
                BuildPlayerOrThrow(target, playerOutputPath, options.Development);

                string remoteBuildDir = ResolveRemoteOutputDirectory(env, version, target);
                string relativeCdnDir = HotUpdateEnvironmentConfig.ResolveRelativeDirectory(env, version, target);
                string cdnUrl = HotUpdateEnvironmentConfig.ResolveRemoteLoadUrl(env, version, target);

                WriteSummary(options.SummaryPath, new CiBuildSummary
                {
                    environment = env.name,
                    buildTarget = target.ToString(),
                    version = version,
                    buildKind = "base",
                    remoteBuildDir = NormalizePath(remoteBuildDir),
                    relativeCdnDir = relativeCdnDir,
                    cdnUrl = cdnUrl,
                    baselineArchiveDir = NormalizePath(archived.archiveDirectory),
                    playerOutputPath = NormalizePath(playerOutputPath),
                    playerOutputDir = NormalizePath(playerOutputDir)
                });
            });
        }

        /// <summary>
        /// 热更补丁构建：恢复指定版本主包基线，编译并校验补丁 DLL，再基于原内容状态生成增量补丁。
        /// </summary>
        public static void BuildPatch()
        {
            RunBatch(nameof(BuildPatch), () =>
            {
                var options = ParseOptions();
                var target = EditorUserBuildSettings.activeBuildTarget;
                var env = ResolveAndApplyEnvironment(options);
                string version = PlayerSettings.bundleVersion;

                EnsurePlatformSettings(target, options);
                // 在干净 CI 检出环境下，先确保基础分组、目录与业务预制体注册就绪。
                HotUpdateSetup.Configure();
                HotUpdateEnvironmentConfig.ApplyToAddressables(env);

                string baselineDir = ResolveBaselineDirectory(options, env.name, target, version);
                string stateFilePath = Path.Combine(baselineDir, "addressables_content_state.bin");
                if (!File.Exists(stateFilePath))
                    throw new BuildFailedException($"基线目录中缺少 addressables_content_state.bin：{baselineDir}");

                var record = new HotUpdateBaselineRecord
                {
                    environmentName = env.name,
                    buildTarget = target.ToString(),
                    version = version,
                    archiveDirectory = baselineDir,
                    stateFilePath = stateFilePath,
                    isCurrentWorkspaceFallback = false
                };

                Debug.Log($"[HotUpdateCI] Restoring baseline from: {baselineDir}");
                HotUpdateBaselineArchive.RestoreBaselineIfArchived(record, target);

                if (options.CompileDlls)
                {
                    Debug.Log("[HotUpdateCI] Compiling and validating hotfix DLLs against baseline...");
                    HotUpdateBuild.CompileAndExportHotUpdate();
                }

                Debug.Log($"[HotUpdateCI] Building Addressables content update (Env={env.name}, Target={target}, Version={version})");
                HotUpdateBuild.BuildContentUpdate(stateFilePath);

                string remoteBuildDir = ResolveRemoteOutputDirectory(env, version, target);
                string relativeCdnDir = HotUpdateEnvironmentConfig.ResolveRelativeDirectory(env, version, target);
                string cdnUrl = HotUpdateEnvironmentConfig.ResolveRemoteLoadUrl(env, version, target);

                WriteSummary(options.SummaryPath, new CiBuildSummary
                {
                    environment = env.name,
                    buildTarget = target.ToString(),
                    version = version,
                    buildKind = "patch",
                    remoteBuildDir = NormalizePath(remoteBuildDir),
                    relativeCdnDir = relativeCdnDir,
                    cdnUrl = cdnUrl,
                    baselineArchiveDir = NormalizePath(baselineDir),
                    playerOutputPath = "",
                    playerOutputDir = ""
                });
            });
        }

        private static HotUpdateEnvironment ResolveAndApplyEnvironment(CliOptions options)
        {
            if (!string.IsNullOrWhiteSpace(options.Version))
                PlayerSettings.bundleVersion = options.Version.Trim();

            if (options.BuildCode.HasValue && options.BuildCode.Value > 0)
                PlayerSettings.Android.bundleVersionCode = options.BuildCode.Value;

            string version = PlayerSettings.bundleVersion;
            HotUpdateEnvironmentConfig.ValidateVersion(version);

            var config = HotUpdateEnvironmentConfig.LoadOrCreate();
            var env = config.FindEnvironment(options.EnvironmentName);
            if (env == null)
                throw new BuildFailedException($"未找到热更环境配置：{options.EnvironmentName}");

            HotUpdateEnvironmentConfig.ValidateEnvironment(env);
            HotUpdateEnvironmentConfig.ApplyToAddressables(env);
            return env.Clone();
        }

        private static void EnsurePlatformSettings(BuildTarget target, CliOptions options)
        {
            var group = BuildPipeline.GetBuildTargetGroup(target);
            if (PlayerSettings.GetScriptingBackend(group) != ScriptingImplementation.IL2CPP)
            {
                Debug.Log($"[HotUpdateCI] Switching {group} ScriptingBackend -> IL2CPP");
                PlayerSettings.SetScriptingBackend(group, ScriptingImplementation.IL2CPP);
            }

            if (target == BuildTarget.Android)
            {
                EditorUserBuildSettings.exportAsGoogleAndroidProject = false;
                EditorUserBuildSettings.buildAppBundle = options.BuildAppBundle;

                AndroidArchitecture desiredArch = string.Equals(options.AndroidArch, "all", StringComparison.OrdinalIgnoreCase)
                    ? AndroidArchitecture.ARMv7 | AndroidArchitecture.ARM64
                    : AndroidArchitecture.ARM64;

                if (PlayerSettings.Android.targetArchitectures != desiredArch)
                {
                    Debug.Log($"[HotUpdateCI] Setting Android targetArchitectures -> {desiredArch}");
                    PlayerSettings.Android.targetArchitectures = desiredArch;
                }
            }
        }

        private static void ConfigureAndroidKeystoreFromEnv(BuildTarget target)
        {
            if (target != BuildTarget.Android) return;

            string keystorePath = Environment.GetEnvironmentVariable("ANDROID_KEYSTORE_PATH");
            if (!string.IsNullOrWhiteSpace(keystorePath) && File.Exists(keystorePath))
            {
                Debug.Log("[HotUpdateCI] Applying custom Android keystore from environment variables.");
                PlayerSettings.Android.useCustomKeystore = true;
                PlayerSettings.Android.keystoreName = Path.GetFullPath(keystorePath);
                PlayerSettings.Android.keystorePass = Environment.GetEnvironmentVariable("ANDROID_KEYSTORE_PASS") ?? "";
                PlayerSettings.Android.keyaliasName = Environment.GetEnvironmentVariable("ANDROID_KEYALIAS_NAME") ?? "";
                PlayerSettings.Android.keyaliasPass = Environment.GetEnvironmentVariable("ANDROID_KEYALIAS_PASS") ?? "";
            }
            else
            {
                Debug.Log("[HotUpdateCI] No custom Android keystore configured; using Unity debug keystore.");
                PlayerSettings.Android.useCustomKeystore = false;
            }
        }

        private static void EnsureHybridClrInstalled(string source)
        {
            var controller = new InstallerController();
            if (controller.HasInstalledHybridCLR())
            {
                Debug.Log($"[HotUpdateCI] HybridCLR already installed (version={controller.InstalledLibil2cppVersion}).");
                return;
            }

            var settings = HybridCLRSettings.Instance;
            string originalHybridClrUrl = settings.hybridclrRepoURL;
            string originalIl2CppPlusUrl = settings.il2cppPlusRepoURL;

            try
            {
                if (string.Equals(source, "github", StringComparison.OrdinalIgnoreCase))
                {
                    Debug.Log("[HotUpdateCI] Installing HybridCLR from GitHub mirrors...");
                    settings.hybridclrRepoURL = GitHubHybridClrRepo;
                    settings.il2cppPlusRepoURL = GitHubIl2CppPlusRepo;
                }
                else
                {
                    Debug.Log($"[HotUpdateCI] Installing HybridCLR using project settings ({originalHybridClrUrl})...");
                }

                controller.InstallDefaultHybridCLR();
                if (!controller.HasInstalledHybridCLR())
                    throw new BuildFailedException("HybridCLR 自动安装完成后未检测到 libil2cpp/hybridclr 目录。");
            }
            finally
            {
                // 还原内存中的配置，避免后续 Save() 污染仓库受控的 HybridCLRSettings.asset。
                settings.hybridclrRepoURL = originalHybridClrUrl;
                settings.il2cppPlusRepoURL = originalIl2CppPlusUrl;
            }
        }

        private static void BuildPlayerOrThrow(BuildTarget target, string outputPath, bool development)
        {
            bool previousScriptsOnly = EditorUserBuildSettings.buildScriptsOnly;
            bool previousDevelopment = EditorUserBuildSettings.development;
            try
            {
                EditorUserBuildSettings.buildScriptsOnly = false;
                EditorUserBuildSettings.development = development;

                var options = BuildOptions.None;
                if (development)
                    options |= BuildOptions.Development;

                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray(),
                    target = target,
                    targetGroup = BuildPipeline.GetBuildTargetGroup(target),
                    locationPathName = outputPath,
                    options = options
                });

                if (report.summary.result != BuildResult.Succeeded)
                {
                    string detail = report.steps
                        .SelectMany(step => step.messages)
                        .Where(message => message.type == LogType.Error || message.type == LogType.Exception)
                        .Select(message => message.content)
                        .FirstOrDefault(message => !string.IsNullOrWhiteSpace(message));
                    throw new BuildFailedException($"Player 构建失败（{report.summary.result}）：{detail ?? "请检查完整构建日志。"}");
                }
            }
            finally
            {
                EditorUserBuildSettings.buildScriptsOnly = previousScriptsOnly;
                EditorUserBuildSettings.development = previousDevelopment;
            }
        }

        private static string ResolvePlayerOutputPath(string outputRoot, string envName, BuildTarget target, bool buildAppBundle)
        {
            string safeEnv = HotUpdateBaselineArchive.SafeSegment(envName, "Default");
            string product = HotUpdateBaselineArchive.SafeSegment(PlayerSettings.productName, "Player");
            string fileName = target switch
            {
                BuildTarget.StandaloneWindows => product + ".exe",
                BuildTarget.StandaloneWindows64 => product + ".exe",
                BuildTarget.StandaloneOSX => product + ".app",
                BuildTarget.StandaloneLinux64 => product + ".x86_64",
                BuildTarget.Android => product + (buildAppBundle ? ".aab" : ".apk"),
                _ => "Player"
            };
            return Path.GetFullPath(Path.Combine(outputRoot, safeEnv, target.ToString(), fileName));
        }

        private static string ResolveBaselineDirectory(CliOptions options, string envName, BuildTarget target, string version)
        {
            if (!string.IsNullOrWhiteSpace(options.BaselineDir))
            {
                string explicitDir = Path.GetFullPath(options.BaselineDir);
                if (!Directory.Exists(explicitDir))
                    throw new BuildFailedException($"指定的基线目录不存在：{explicitDir}");
                return explicitDir;
            }

            string defaultArchive = HotUpdateBaselineArchive.GetArchiveDirectory(envName, target, version);
            if (!Directory.Exists(defaultArchive))
                throw new BuildFailedException($"未找到已归档的主包基线目录：{defaultArchive}（可通过 -hotBaselineDir 显式指定）。");
            return defaultArchive;
        }

        private static string ResolveRemoteOutputDirectory(HotUpdateEnvironment env, string version, BuildTarget target)
        {
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            string fromSettings = settings != null ? settings.RemoteCatalogBuildPath.GetValue(settings) : "";
            if (!string.IsNullOrWhiteSpace(fromSettings))
                return Path.GetFullPath(fromSettings);
            return Path.GetFullPath(HotUpdateEnvironmentConfig.ResolveRemoteBuildDirectory(env, version, target));
        }

        private static void WriteSummary(string summaryPath, CiBuildSummary summary)
        {
            string fullPath = Path.GetFullPath(summaryPath);
            string dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(fullPath, JsonUtility.ToJson(summary, true));
            Debug.Log($"[HotUpdateCI] Build summary written to: {fullPath}");
        }

        private static CliOptions ParseOptions()
        {
            string[] args = Environment.GetCommandLineArgs();
            return new CliOptions
            {
                EnvironmentName = GetArg(args, "-hotEnv", "Dev"),
                Version = GetArg(args, "-hotVersion", ""),
                BuildCode = TryParseInt(GetArg(args, "-hotBuildCode", "")),
                OutputRoot = GetArg(args, "-hotOutput", DefaultOutputRoot),
                SummaryPath = GetArg(args, "-hotSummaryPath", DefaultSummaryPath),
                Development = ParseBool(GetArg(args, "-hotDevelopment", "false"), false),
                BuildAppBundle = ParseBool(GetArg(args, "-hotBuildAppBundle", "false"), false),
                AndroidArch = GetArg(args, "-hotAndroidArch", "arm64"),
                HybridClrSource = GetArg(args, "-hotHybridClrSource", "github"),
                BaselineDir = GetArg(args, "-hotBaselineDir", ""),
                CompileDlls = ParseBool(GetArg(args, "-hotCompileDlls", "true"), true)
            };
        }

        private static string GetArg(string[] args, string key, string defaultValue)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], key, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }
            return defaultValue;
        }

        private static int? TryParseInt(string raw)
        {
            return int.TryParse(raw, out int value) ? value : (int?)null;
        }

        private static bool ParseBool(string raw, bool defaultValue)
        {
            if (string.IsNullOrWhiteSpace(raw)) return defaultValue;
            return bool.TryParse(raw, out bool value) ? value : defaultValue;
        }

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            string projectRoot = Path.GetFullPath(Directory.GetCurrentDirectory());
            string full = Path.GetFullPath(path);
            if (full.StartsWith(projectRoot, StringComparison.OrdinalIgnoreCase))
            {
                string relative = full.Substring(projectRoot.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return relative.Replace('\\', '/');
            }
            return full.Replace('\\', '/');
        }

        private static void RunBatch(string actionName, Action action)
        {
            try
            {
                action();
                Debug.Log($"[HotUpdateCI] {actionName} succeeded.");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[HotUpdateCI] {actionName} failed:\n{ex}");
                if (Application.isBatchMode)
                    EditorApplication.Exit(1);
                else
                    throw;
            }
        }
    }
}
