using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Compilation;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Yuki.Editor.HotUpdate
{
    [InitializeOnLoad]
    internal static class HotUpdateBuildWorkflow
    {
        private const string PendingPlayerKey = "Yuki.HotUpdate.PendingPlayer";
        private const string StatusKey = "Yuki.HotUpdate.BuildStatus";
        private const string ErrorKey = "Yuki.HotUpdate.BuildError";
        private const string OutputKey = "Yuki.HotUpdate.BuildOutput";
        private const string RemoteOutputKey = "Yuki.HotUpdate.RemoteOutput";
        private const string PublishedUrlKey = "Yuki.HotUpdate.PublishedUrl";
        private const string ContentStateKey = "Yuki.HotUpdate.BuiltContentState";
        private static bool _running;

        [Serializable]
        private sealed class PlayerRequest
        {
            public BuildTarget target;
            public string outputPath;
            public BuildOptions options;
            public string environmentName;
            public string version;
            public bool autoPublish;
            public bool runAfterBuild;
            public bool runPreBuildCheck;
        }

        static HotUpdateBuildWorkflow()
        {
            CompilationPipeline.assemblyCompilationFinished += OnAssemblyCompiled;
            // 生成的 AOT 脚本编译并重载后，从资源构建继续。
            if (HasPendingPlayer) EditorApplication.delayCall += ResumePlayerBuild;
        }

        private static bool HasPendingPlayer => !string.IsNullOrEmpty(SessionState.GetString(PendingPlayerKey, ""));
        public static bool IsRunning => _running || HasPendingPlayer;
        public static bool EditorIsBusy => EditorApplication.isCompiling || EditorApplication.isUpdating ||
                                           EditorApplication.isPlayingOrWillChangePlaymode || BuildPipeline.isBuildingPlayer;
        public static string Status => SessionState.GetString(StatusKey, "");
        public static bool HasError => SessionState.GetBool(ErrorKey, false);
        public static string OutputDirectory => SessionState.GetString(OutputKey, "");
        public static string RemoteOutputDirectory => SessionState.GetString(RemoteOutputKey, "");
        public static string PublishedUrl => SessionState.GetString(PublishedUrlKey, "");
        public static string BuiltContentState => SessionState.GetString(ContentStateKey, "");

        public static void StartPlayerBuild(
            HotUpdateEnvironment environment,
            string outputRoot,
            bool autoPublish,
            bool runAfterBuild,
            bool runPreBuildCheck)
        {
            var snapshot = environment?.Clone();
            QueueBuild(() =>
            {
                string version = PlayerSettings.bundleVersion;
                PrepareEnvironment(snapshot, version, runPreBuildCheck, requireIl2Cpp: true);

                var request = CreatePlayerRequest(outputRoot, snapshot.name, version, autoPublish, runAfterBuild, runPreBuildCheck);
                bool willPublish = autoPublish && snapshot.publishMode == HotUpdatePublishMode.GitPush;
                string total = willPublish ? "4" : "3";
                ShowStep($"1/{total} 生成主包 DLL 与 AOT 元数据", 0.1f);
                HotUpdateBuild.GenerateBaseContent();
                SessionState.SetString(PendingPlayerKey, JsonUtility.ToJson(request));
                SetStatus($"1/{total} 等待 Unity 编译生成的脚本并重载程序集");
                // 即使生成的脚本内容未变，也触发编译和域重载来继续任务。
                CompilationPipeline.RequestScriptCompilation(RequestScriptCompilationOptions.CleanBuildCache);
            });
        }

        public static void StartPatchBuild(
            HotUpdateEnvironment environment,
            string stateFile,
            bool compileDlls,
            bool autoPublish,
            bool runPreBuildCheck,
            HotUpdateBaselineRecord baseline = null)
        {
            var snapshot = environment?.Clone();
            QueueBuild(() =>
            {
                var target = EditorUserBuildSettings.activeBuildTarget;
                if (baseline != null && !string.IsNullOrWhiteSpace(baseline.version) &&
                    !string.Equals(PlayerSettings.bundleVersion, baseline.version, StringComparison.Ordinal))
                {
                    PlayerSettings.bundleVersion = baseline.version;
                }

                string version = PlayerSettings.bundleVersion;
                PrepareEnvironment(snapshot, version, runPreBuildCheck, requireIl2Cpp: false);

                string resolvedStateFile = baseline != null && !string.IsNullOrWhiteSpace(baseline.stateFilePath)
                    ? baseline.stateFilePath
                    : stateFile;
                if (string.IsNullOrWhiteSpace(resolvedStateFile) || !File.Exists(resolvedStateFile))
                    throw new BuildFailedException("未找到可用的主包内容状态（addressables_content_state.bin），请先构建主包或手动指定。");

                if (baseline != null && !baseline.isCurrentWorkspaceFallback)
                {
                    ShowStep($"恢复主包基线 v{baseline.version}", 0.1f);
                    HotUpdateBaselineArchive.RestoreBaselineIfArchived(baseline, target);
                }

                bool willPublish = autoPublish && snapshot.publishMode == HotUpdatePublishMode.GitPush;
                int totalSteps = (compileDlls ? 1 : 0) + 1 + (willPublish ? 1 : 0);
                int currentStep = 0;

                if (compileDlls)
                {
                    currentStep++;
                    ShowStep($"{currentStep}/{totalSteps} 编译并检查补丁 DLL", 0.25f);
                    HotUpdateBuild.CompileAndExportHotUpdate();
                }

                currentStep++;
                ShowStep($"{currentStep}/{totalSteps} 构建内容补丁", 0.55f);
                HotUpdateBuild.BuildContentUpdate(resolvedStateFile);
                string remoteDir = GetRemoteOutputDirectory();

                string publishedUrl = "";
                string summary = $"热更包已构建（环境：{snapshot.name}，目标版本：v{version}），远程产物已就绪。";
                if (willPublish)
                {
                    currentStep++;
                    ShowStep($"{currentStep}/{totalSteps} 推送热更产物至 Git CDN", 0.85f);
                    var publishResult = HotUpdateGitPublisher.Publish(
                        snapshot, remoteDir, version, target, "patch");
                    publishedUrl = publishResult.LiveUrl;
                    summary = publishResult.SkippedNoChanges
                        ? $"热更包已构建（环境：{snapshot.name}，v{version}），Git 远端产物无变更，跳过推送。"
                        : $"热更包已构建并推送至 Git CDN（环境：{snapshot.name}，v{version}，同步 {publishResult.CopiedFileCount} 个文件）。";
                }

                SetStatus(summary, output: "", remoteOutput: remoteDir, publishedUrl: publishedUrl);
            });
        }

        public static void StartSingleStep(
            HotUpdateEnvironment environment,
            string step,
            Action build,
            bool recordContentOutput = false,
            bool requireIl2Cpp = false,
            bool runPreBuildCheck = true)
        {
            var snapshot = environment?.Clone();
            QueueBuild(() =>
            {
                string version = PlayerSettings.bundleVersion;
                PrepareEnvironment(snapshot, version, runPreBuildCheck, requireIl2Cpp);
                ShowStep(step, 0.5f);
                build();
                string remoteDir = recordContentOutput ? GetRemoteOutputDirectory() : "";
                string archivedState = "";
                if (recordContentOutput)
                {
                    try
                    {
                        var archived = HotUpdateBaselineArchive.ArchiveCurrentBaseline(
                            snapshot.name, EditorUserBuildSettings.activeBuildTarget, version);
                        archivedState = archived.stateFilePath;
                    }
                    catch
                    {
                        archivedState = ContentUpdateScript.GetContentStateDataPath(false) ?? "";
                    }
                }
                SetStatus($"{step}完成（环境：{snapshot.name}）", output: "", remoteOutput: remoteDir);
                if (!string.IsNullOrEmpty(archivedState))
                    SessionState.SetString(ContentStateKey, archivedState);
            });
        }

        public static void StartPublishOnly(HotUpdateEnvironment environment)
        {
            var snapshot = environment?.Clone();
            QueueBuild(() =>
            {
                string version = PlayerSettings.bundleVersion;
                HotUpdateEnvironmentConfig.ValidateEnvironment(snapshot);
                if (snapshot.isolateByVersion) HotUpdateEnvironmentConfig.ValidateVersion(version);
                HotUpdateEnvironmentConfig.ApplyToAddressables(snapshot);

                string remoteDir = GetRemoteOutputDirectory();
                ShowStep($"推送环境「{snapshot.name}」远程产物至 Git CDN", 0.6f);
                var result = HotUpdateGitPublisher.Publish(
                    snapshot, remoteDir, version, EditorUserBuildSettings.activeBuildTarget, "manual");
                string summary = result.SkippedNoChanges
                    ? $"环境「{snapshot.name}」Git 远端产物无变化，无需推送。"
                    : $"环境「{snapshot.name}」已推送至 Git CDN（共同步 {result.CopiedFileCount} 个文件）。";
                SetStatus(summary, output: "", remoteOutput: remoteDir, publishedUrl: result.LiveUrl);
            });
        }

        private static void PrepareEnvironment(HotUpdateEnvironment environment, string version, bool runPreBuildCheck, bool requireIl2Cpp)
        {
            HotUpdateEnvironmentConfig.ValidateVersion(version);
            HotUpdateEnvironmentConfig.ValidateEnvironment(environment);
            HotUpdateEnvironmentConfig.ApplyToAddressables(environment);
            if (requireIl2Cpp) HotUpdateBuild.ValidateBackend();
            if (runPreBuildCheck) HotUpdateBuild.ValidateAssemblyBoundary();
        }

        private static void QueueBuild(Action build)
        {
            if (IsRunning || EditorIsBusy) return;
            _running = true;
            SetStatus("准备构建");
            EditorApplication.delayCall += () => Run(() =>
            {
                if (EditorIsBusy) throw new BuildFailedException("Unity 编辑器正忙，请稍后重新开始构建。");
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                {
                    SetStatus("构建已取消");
                    return;
                }
                build();
            });
        }

        private static void ResumePlayerBuild()
        {
            if (!HasPendingPlayer) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += ResumePlayerBuild;
                return;
            }

            var json = SessionState.GetString(PendingPlayerKey, "");
            _running = true;
            SessionState.EraseString(PendingPlayerKey);
            Run(() =>
            {
                var request = JsonUtility.FromJson<PlayerRequest>(json);
                if (EditorIsBusy || EditorUserBuildSettings.activeBuildTarget != request.target ||
                    EditorUserBuildSettings.development != request.options.HasFlag(BuildOptions.Development) ||
                    !string.Equals(PlayerSettings.bundleVersion, request.version, StringComparison.Ordinal))
                    throw new BuildFailedException("编辑器状态、版本号或 Player 构建设置已变化，请重新开始构建。");

                var config = HotUpdateEnvironmentConfig.LoadOrCreate();
                var environment = config.FindEnvironment(request.environmentName);
                if (environment == null)
                    throw new BuildFailedException($"找不到已选择的环境配置：{request.environmentName}");

                PrepareEnvironment(environment, request.version, request.runPreBuildCheck, requireIl2Cpp: true);
                bool willPublish = request.autoPublish && environment.publishMode == HotUpdatePublishMode.GitPush;
                string total = willPublish ? "4" : "3";

                ShowStep($"2/{total} 构建 Addressables 资源", 0.45f);
                HotUpdateBuild.BuildAddressables();
                string archivedStatePath = ContentUpdateScript.GetContentStateDataPath(false) ?? "";
                try
                {
                    var archived = HotUpdateBaselineArchive.ArchiveCurrentBaseline(
                        environment.name, request.target, request.version);
                    archivedStatePath = archived.stateFilePath;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[HotUpdate] 自动归档主包基线失败（不影响本次构建）：{ex.Message}");
                }
                string remoteDir = GetRemoteOutputDirectory();
                string publishedUrl = "";
                bool skippedPublish = false;
                int copiedCount = 0;

                // 若勾选“打包后运行”，先推送远程资源，确保 Player 自动启动时即可拉取最新 Catalog。
                if (willPublish && request.runAfterBuild)
                {
                    ShowStep($"3/{total} 推送远程资源至 Git CDN", 0.65f);
                    var publishResult = HotUpdateGitPublisher.Publish(
                        environment, remoteDir, request.version, request.target, "base");
                    publishedUrl = publishResult.LiveUrl;
                    skippedPublish = publishResult.SkippedNoChanges;
                    copiedCount = publishResult.CopiedFileCount;
                }

                string playerStep = willPublish && request.runAfterBuild ? $"4/{total}" : $"3/{total}";
                ShowStep($"{playerStep} 构建 IL2CPP Player", 0.8f);
                string outputDirectory = Path.GetDirectoryName(request.outputPath);
                if (!string.IsNullOrEmpty(outputDirectory)) Directory.CreateDirectory(outputDirectory);
                var result = BuildPlayer(request);

                if (result.summary.result == BuildResult.Cancelled)
                {
                    SetStatus("Player 构建已取消", remoteOutput: remoteDir, publishedUrl: publishedUrl);
                    return;
                }
                if (result.summary.result != BuildResult.Succeeded)
                {
                    string error = result.steps.SelectMany(step => step.messages)
                        .Where(message => message.type == LogType.Error || message.type == LogType.Exception)
                        .Select(message => message.content)
                        .FirstOrDefault(message => !string.IsNullOrWhiteSpace(message));
                    string detail = error?.Trim().Split('\n')[0].Trim();
                    throw new BuildFailedException(detail ?? $"Player 构建结果为 {result.summary.result}，请查看 Console。");
                }

                if (willPublish && !request.runAfterBuild)
                {
                    ShowStep($"4/{total} 推送远程资源至 Git CDN", 0.92f);
                    var publishResult = HotUpdateGitPublisher.Publish(
                        environment, remoteDir, request.version, request.target, "base");
                    publishedUrl = publishResult.LiveUrl;
                    skippedPublish = publishResult.SkippedNoChanges;
                    copiedCount = publishResult.CopiedFileCount;
                }

                string summary;
                if (!willPublish)
                    summary = $"主包和 Addressables 已构建（环境：{environment.name}，版本：{request.version}）。";
                else if (skippedPublish)
                    summary = $"主包和 Addressables 已构建（环境：{environment.name}），Git 远端产物无变更，跳过推送。";
                else
                    summary = $"主包、Addressables 已构建并推送至 Git CDN（环境：{environment.name}，同步 {copiedCount} 个文件）。";

                SetStatus(summary, output: outputDirectory, remoteOutput: remoteDir, publishedUrl: publishedUrl);
                SessionState.SetString(ContentStateKey, archivedStatePath);
            });
        }

        private static BuildReport BuildPlayer(PlayerRequest request)
        {
            bool scriptsOnly = EditorUserBuildSettings.buildScriptsOnly;
            try
            {
                EditorUserBuildSettings.buildScriptsOnly = false;
                return BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray(),
                    target = request.target,
                    targetGroup = BuildPipeline.GetBuildTargetGroup(request.target),
                    locationPathName = request.outputPath,
                    options = request.options
                });
            }
            finally { EditorUserBuildSettings.buildScriptsOnly = scriptsOnly; }
        }

        private static PlayerRequest CreatePlayerRequest(
            string outputRoot,
            string environmentName,
            string version,
            bool autoPublish,
            bool runAfterBuild,
            bool runPreBuildCheck)
        {
            var target = EditorUserBuildSettings.activeBuildTarget;
            string safeEnv = SafeFileName(environmentName, "Default");
            string safeVersion = SafeFileName(version, "Player");
            string directory = Path.GetFullPath(Path.Combine(outputRoot, safeEnv, target.ToString(),
                $"{safeVersion}-{DateTime.Now:yyyyMMdd-HHmmssfff}"));
            string product = SafeFileName(PlayerSettings.productName, "Player");

            var options = BuildOptions.None;
            if (EditorUserBuildSettings.development)
            {
                options |= BuildOptions.Development;
                if (EditorUserBuildSettings.connectProfiler) options |= BuildOptions.ConnectWithProfiler;
                if (EditorUserBuildSettings.buildWithDeepProfilingSupport) options |= BuildOptions.EnableDeepProfilingSupport;
                if (EditorUserBuildSettings.allowDebugging) options |= BuildOptions.AllowDebugging;
            }
            if (runAfterBuild) options |= BuildOptions.AutoRunPlayer;

            string outputName;
            switch (target)
            {
                case BuildTarget.StandaloneWindows:
                case BuildTarget.StandaloneWindows64:
                    outputName = product + ".exe";
                    break;
                case BuildTarget.StandaloneOSX:
                    outputName = product + ".app";
                    break;
                case BuildTarget.StandaloneLinux64:
                    outputName = product + ".x86_64";
                    break;
                case BuildTarget.Android when !EditorUserBuildSettings.exportAsGoogleAndroidProject:
                    outputName = product + (EditorUserBuildSettings.buildAppBundle ? ".aab" : ".apk");
                    break;
                case BuildTarget.Android:
                    options |= BuildOptions.AcceptExternalModificationsToPlayer;
                    outputName = "Player";
                    break;
                default:
                    outputName = "Player";
                    break;
            }
            if (Directory.Exists(directory) || File.Exists(directory))
                throw new BuildFailedException($"构建输出目录已存在。\n{directory}");

            return new PlayerRequest
            {
                target = target,
                outputPath = Path.Combine(directory, outputName),
                options = options,
                environmentName = environmentName,
                version = version,
                autoPublish = autoPublish,
                runAfterBuild = runAfterBuild,
                runPreBuildCheck = runPreBuildCheck
            };
        }

        private static string SafeFileName(string value, string fallback)
        {
            string name = string.Join("_", (value ?? "").Split(Path.GetInvalidFileNameChars())).Trim(' ', '.');
            return string.IsNullOrEmpty(name) ? fallback : name;
        }

        public static string GetRemoteOutputDirectory()
        {
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null) return "";
            return settings.RemoteCatalogBuildPath.GetValue(settings);
        }

        private static void Run(Action build)
        {
            try { build(); }
            catch (Exception exception)
            {
                SessionState.EraseString(PendingPlayerKey);
                SetStatus($"{Status} 失败\n{exception.Message}", error: true);
                Debug.LogException(exception);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                _running = false;
            }
        }

        private static void OnAssemblyCompiled(string assembly, CompilerMessage[] messages)
        {
            if (!HasPendingPlayer) return;
            string error = messages.FirstOrDefault(message => message.type == CompilerMessageType.Error).message;
            if (string.IsNullOrEmpty(error)) return;
            SessionState.EraseString(PendingPlayerKey);
            SetStatus($"Unity 脚本编译失败\n{Path.GetFileName(assembly)}\n{error}", error: true);
        }

        private static void ShowStep(string status, float progress)
        {
            SetStatus(status);
            EditorUtility.DisplayProgressBar("热更打包", status, progress);
        }

        private static void SetStatus(
            string status,
            bool error = false,
            string output = "",
            string remoteOutput = "",
            string publishedUrl = "")
        {
            SessionState.SetString(StatusKey, status);
            SessionState.SetBool(ErrorKey, error);
            SessionState.SetString(OutputKey, output ?? "");
            SessionState.SetString(RemoteOutputKey, remoteOutput ?? "");
            SessionState.SetString(PublishedUrlKey, publishedUrl ?? "");
            SessionState.EraseString(ContentStateKey);
        }
    }
}
