using System.IO;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;

namespace Yuki.Editor.HotUpdate
{
    internal sealed class HotUpdateBuildWindow : EditorWindow
    {
        private static readonly string[] BuildModes = { "新主包", "打热更包" };

        [SerializeField] private int _mode;
        [SerializeField] private string _outputRoot = "Builds";
        [SerializeField] private string _stateFile = "";
        [SerializeField] private bool _compileDlls = true;
        [SerializeField] private bool _showSingleSteps;
        private Vector2 _scroll;

        [MenuItem("Tool/打包")]
        private static void Open()
        {
            var window = GetWindow<HotUpdateBuildWindow>("热更打包");
            window.minSize = new Vector2(460f, 360f);
        }

        private void OnInspectorUpdate() => Repaint();

        private void OnGUI()
        {
            bool busy = HotUpdateBuildWorkflow.IsRunning || HotUpdateBuildWorkflow.EditorIsBusy;
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            var target = EditorUserBuildSettings.activeBuildTarget;
            var backend = PlayerSettings.GetScriptingBackend(BuildPipeline.GetBuildTargetGroup(target));
            bool il2cpp = backend == ScriptingImplementation.IL2CPP;
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            EditorGUILayout.Space(8f);
            using (new EditorGUI.DisabledScope(busy))
            {
                _mode = GUILayout.Toolbar(_mode, BuildModes, GUILayout.Height(27f));
                EditorGUILayout.Space(10f);
                DrawConfiguration(settings, target, backend);
                EditorGUILayout.Space(10f);
                if (_mode == 0) DrawPlayerBuild(il2cpp);
                else DrawPatchBuild(settings);
                DrawSingleSteps(il2cpp);
            }
            DrawResult();
            EditorGUILayout.EndScrollView();
        }

        private static void DrawConfiguration(AddressableAssetSettings settings, BuildTarget target, ScriptingImplementation backend)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("当前平台", $"{target} · {backend}");
                if (GUILayout.Button("Build Settings…", GUILayout.Width(110f))) BuildPlayerWindow.ShowBuildPlayerWindow();
            }
            if (settings == null) return;
            EditorGUILayout.LabelField("Addressables Profile", settings.profileSettings.GetProfileName(settings.activeProfileId));
            DrawPath("远程构建目录", settings.RemoteCatalogBuildPath.GetValue(settings));
            DrawPath("远程 catalog 地址", settings.RemoteCatalogLoadPath.GetValue(settings));
        }

        private void DrawPlayerBuild(bool il2cpp)
        {
            EditorGUILayout.LabelField("主包版本", PlayerSettings.bundleVersion);
            using (new EditorGUILayout.HorizontalScope())
            {
                _outputRoot = EditorGUILayout.TextField("Player 输出根目录", _outputRoot);
                if (GUILayout.Button("选择…", GUILayout.Width(65f)))
                {
                    string folder = EditorUtility.OpenFolderPanel("选择 Player 输出根目录", _outputRoot, "");
                    if (!string.IsNullOrEmpty(folder)) _outputRoot = folder;
                }
            }
            bool development = EditorUserBuildSettings.development;
            bool selectedDevelopment = EditorGUILayout.Toggle("Development Build", development);
            if (selectedDevelopment != development) EditorUserBuildSettings.development = selectedDevelopment;
            if (!il2cpp) EditorGUILayout.HelpBox("请在 Player Settings 中为当前平台选择 IL2CPP。", MessageType.Warning);
            EditorGUILayout.LabelField("生成 DLL 和 AOT → 构建 Addressables → 打包 Player", EditorStyles.miniLabel);
            using (new EditorGUI.DisabledScope(!il2cpp || string.IsNullOrWhiteSpace(_outputRoot)))
                if (GUILayout.Button("构建新主包", GUILayout.Height(30f)))
                    HotUpdateBuildWorkflow.StartPlayerBuild(_outputRoot.Trim());
        }

        private void DrawPatchBuild(AddressableAssetSettings settings)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                _stateFile = EditorGUILayout.TextField("主包内容状态", _stateFile);
                if (GUILayout.Button("选择…", GUILayout.Width(65f)))
                {
                    string directory = File.Exists(_stateFile) ? Path.GetDirectoryName(_stateFile) : "";
                    string file = EditorUtility.OpenFilePanel("选择已发布主包的 addressables_content_state.bin", directory, "bin");
                    if (!string.IsNullOrEmpty(file)) _stateFile = file;
                }
            }
            _compileDlls = EditorGUILayout.ToggleLeft("编译并检查补丁 DLL（有代码改动时勾选）", _compileDlls);
            if (!File.Exists(HotUpdateSetup.ManifestPath) || !Directory.Exists(HotUpdateSetup.AotDirectory) ||
                (_compileDlls && !Directory.Exists(HotUpdateBuild.GetAotBaselineDirectory(EditorUserBuildSettings.activeBuildTarget))))
                EditorGUILayout.HelpBox("请先恢复对应主包的热更清单、AOT 导出和裁剪基线。", MessageType.Warning);

            var content = settings?.FindGroup(HotUpdateSetup.ContentGroup)?.GetSchema<BundledAssetGroupSchema>();
            if (content != null && content.LoadPath.GetName(settings) == AddressableAssetSettings.kLocalLoadPath)
                EditorGUILayout.HelpBox("HotUpdateContent 当前使用本地路径，场景、UI 和配置表随主包发布。", MessageType.Warning);

            using (new EditorGUI.DisabledScope(!File.Exists(_stateFile)))
                if (GUILayout.Button("打热更包", GUILayout.Height(30f)))
                    HotUpdateBuildWorkflow.StartPatchBuild(Path.GetFullPath(_stateFile), _compileDlls);
        }

        private void DrawSingleSteps(bool il2cpp)
        {
            EditorGUILayout.Space(6f);
            _showSingleSteps = EditorGUILayout.Foldout(_showSingleSteps, "单步构建", toggleOnLabelClick: true);
            if (!_showSingleSteps) return;

            if (_mode == 0)
            {
                const string generate = "生成主包 DLL 与 AOT 元数据";
                using (new EditorGUI.DisabledScope(!il2cpp))
                    if (GUILayout.Button(generate))
                        HotUpdateBuildWorkflow.StartSingleStep(generate, HotUpdateBuild.GenerateBaseContent);

                const string addressables = "构建 Addressables 资源";
                if (GUILayout.Button(addressables))
                    HotUpdateBuildWorkflow.StartSingleStep(addressables, HotUpdateBuild.BuildAddressables, recordContentOutput: true);
                return;
            }

            const string compile = "编译并检查补丁 DLL";
            if (GUILayout.Button(compile))
                HotUpdateBuildWorkflow.StartSingleStep(compile, HotUpdateBuild.CompileAndExportHotUpdate);
        }

        private static void DrawResult()
        {
            string status = HotUpdateBuildWorkflow.Status;
            if (string.IsNullOrEmpty(status)) return;
            EditorGUILayout.Space(10f);
            EditorGUILayout.HelpBox(status, HotUpdateBuildWorkflow.HasError ? MessageType.Error : MessageType.Info);
            string output = HotUpdateBuildWorkflow.OutputDirectory;
            if (!Directory.Exists(output)) return;
            DrawPath("构建产物", output);
            if (GUILayout.Button("打开产物目录")) EditorUtility.RevealInFinder(output);

            string state = HotUpdateBuildWorkflow.BuiltContentState;
            if (File.Exists(state)) DrawPath("主包内容状态", state);
        }

        private static void DrawPath(string label, string path)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel(label);
                EditorGUILayout.SelectableLabel(path ?? "", EditorStyles.textField, GUILayout.Height(EditorGUIUtility.singleLineHeight));
            }
        }
    }
}
