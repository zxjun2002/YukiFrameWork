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
        private const string ContentStateKey = "Yuki.HotUpdate.BuiltContentState";
        private static bool _running;

        [Serializable]
        private sealed class PlayerRequest
        {
            public BuildTarget target;
            public string outputPath;
            public BuildOptions options;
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
        public static string BuiltContentState => SessionState.GetString(ContentStateKey, "");

        public static void StartPlayerBuild(string outputRoot)
        {
            QueueBuild(() =>
            {
                HotUpdateBuild.ValidateBackend();
                var request = CreatePlayerRequest(outputRoot);
                ShowStep("1/3 生成主包 DLL 与 AOT 元数据", 0.1f);
                HotUpdateBuild.GenerateBaseContent();
                SessionState.SetString(PendingPlayerKey, JsonUtility.ToJson(request));
                SetStatus("1/3 等待 Unity 编译生成的脚本并重载程序集");
                // 即使生成的脚本内容未变，也触发编译和域重载来继续任务。
                CompilationPipeline.RequestScriptCompilation(RequestScriptCompilationOptions.CleanBuildCache);
            });
        }

        public static void StartPatchBuild(string stateFile, bool compileDlls)
        {
            QueueBuild(() =>
            {
                if (!File.Exists(stateFile)) throw new BuildFailedException("请选择已发布主包的内容状态文件。");
                if (compileDlls)
                {
                    ShowStep("1/2 编译并检查补丁 DLL", 0.2f);
                    HotUpdateBuild.CompileAndExportHotUpdate();
                }

                ShowStep(compileDlls ? "2/2 构建内容补丁" : "构建内容补丁", 0.6f);
                HotUpdateBuild.BuildContentUpdate(stateFile);
                SetStatus("热更包已构建，可以部署远程产物。", output: GetRemoteOutputDirectory());
            });
        }

        public static void StartSingleStep(string step, Action build, bool recordContentOutput = false)
        {
            QueueBuild(() =>
            {
                ShowStep(step, 0.5f);
                build();
                SetStatus($"{step}完成", output: recordContentOutput ? GetRemoteOutputDirectory() : "");
                if (recordContentOutput)
                    SessionState.SetString(ContentStateKey, ContentUpdateScript.GetContentStateDataPath(false) ?? "");
            });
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
                    EditorUserBuildSettings.development != request.options.HasFlag(BuildOptions.Development))
                    throw new BuildFailedException("编辑器状态或 Player 构建设置已变化，请重新开始构建。");
                HotUpdateBuild.ValidateBackend();
                ShowStep("2/3 构建 Addressables 资源", 0.5f);
                HotUpdateBuild.BuildAddressables();

                ShowStep("3/3 构建 IL2CPP Player", 0.8f);
                string outputDirectory = Path.GetDirectoryName(request.outputPath);
                Directory.CreateDirectory(outputDirectory);
                var result = BuildPlayer(request);

                if (result.summary.result == BuildResult.Cancelled)
                {
                    SetStatus("Player 构建已取消");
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
                SetStatus("主包和 Addressables 已构建，可以部署远程产物。", output: outputDirectory);
                SessionState.SetString(ContentStateKey, ContentUpdateScript.GetContentStateDataPath(false) ?? "");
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

        private static PlayerRequest CreatePlayerRequest(string outputRoot)
        {
            var target = EditorUserBuildSettings.activeBuildTarget;
            string version = SafeFileName(PlayerSettings.bundleVersion, "Player");
            string directory = Path.GetFullPath(Path.Combine(outputRoot, target.ToString(),
                $"{version}-{DateTime.Now:yyyyMMdd-HHmmssfff}"));
            string product = SafeFileName(PlayerSettings.productName, "Player");
            var options = EditorUserBuildSettings.development ? BuildOptions.Development : BuildOptions.None;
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
            return new PlayerRequest { target = target, outputPath = Path.Combine(directory, outputName), options = options };
        }

        private static string SafeFileName(string value, string fallback)
        {
            string name = string.Join("_", (value ?? "").Split(Path.GetInvalidFileNameChars())).Trim(' ', '.');
            return string.IsNullOrEmpty(name) ? fallback : name;
        }

        private static string GetRemoteOutputDirectory()
        {
            var settings = AddressableAssetSettingsDefaultObject.Settings;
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

        private static void SetStatus(string status, bool error = false, string output = "")
        {
            SessionState.SetString(StatusKey, status);
            SessionState.SetBool(ErrorKey, error);
            SessionState.SetString(OutputKey, output ?? "");
            SessionState.EraseString(ContentStateKey);
        }
    }
}
