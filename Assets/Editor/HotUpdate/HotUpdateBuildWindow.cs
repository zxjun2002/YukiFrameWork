using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;

namespace Yuki.Editor.HotUpdate
{
    internal sealed class HotUpdateBuildWindow : EditorWindow
    {
        private const string StateFilePrefKey = "Yuki.HotUpdate.LastStateFile";
        private static readonly string[] BuildTypeLabels = { "新主包", "打热更包", "单步工具" };
        private static readonly ScriptingImplementation[] SupportedBackends =
        {
            ScriptingImplementation.Mono2x,
            ScriptingImplementation.IL2CPP
        };
        private static readonly string[] SupportedBackendLabels = { "Mono", "IL2CPP" };

        private enum NavPage
        {
            Build = 0,
            Setting = 1
        }

        [SerializeField] private int _navPage;
        [SerializeField] private int _buildType;
        [SerializeField] private int _editingEnvIndex;
        [SerializeField] private string _stateFile = "";
        [SerializeField] private bool _compileDlls = true;
        private Vector2 _contentScroll;
        private Vector2 _settingScroll;
        private HotUpdateEnvironmentConfig _config;
        private GUIStyle _sidebarItemStyle;
        private GUIStyle _sidebarItemSelectedStyle;
        private GUIStyle _sectionHeaderStyle;
        private GUIStyle _subHeaderStyle;
        private GUIStyle _badgeStyle;

        [MenuItem("Tool/打包")]
        private static void Open()
        {
            var window = GetWindow<HotUpdateBuildWindow>("AutoBuild");
            window.minSize = new Vector2(760f, 540f);
        }

        private void OnEnable()
        {
            _config = HotUpdateEnvironmentConfig.LoadOrCreate();
            if (string.IsNullOrEmpty(_stateFile))
                _stateFile = EditorPrefs.GetString(StateFilePrefKey, "");
            SyncSelectedEnvIndex();
        }

        private void OnInspectorUpdate() => Repaint();

        private void OnGUI()
        {
            if (_config == null) _config = HotUpdateEnvironmentConfig.LoadOrCreate();
            EnsureStyles();

            bool busy = HotUpdateBuildWorkflow.IsRunning || HotUpdateBuildWorkflow.EditorIsBusy;
            using (new EditorGUILayout.HorizontalScope(GUILayout.ExpandHeight(true)))
            {
                DrawSidebar(busy);
                DrawVerticalDivider();
                using (new EditorGUILayout.VerticalScope(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true)))
                {
                    if ((NavPage)_navPage == NavPage.Build)
                        DrawBuildPage(busy);
                    else
                        DrawSettingPage(busy);
                }
            }
        }

        private void DrawSidebar(bool busy)
        {
            Rect sidebarRect = EditorGUILayout.BeginVertical(GUILayout.Width(160f), GUILayout.ExpandHeight(true));
            Color bg = EditorGUIUtility.isProSkin ? new Color(0.18f, 0.18f, 0.18f) : new Color(0.84f, 0.84f, 0.84f);
            EditorGUI.DrawRect(sidebarRect, bg);

            EditorGUILayout.Space(6f);
            DrawNavButton(NavPage.Build, " Build", "d_Prefab Icon", "Prefab Icon");
            DrawNavButton(NavPage.Setting, " Setting", "d_Settings", "Settings");

            GUILayout.FlexibleSpace();

            var env = _config.GetSelectedEnvironment();
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("当前环境", EditorStyles.miniBoldLabel);
                EditorGUILayout.LabelField(env != null ? env.name : "未配置", _badgeStyle);
                EditorGUILayout.LabelField($"平台：{EditorUserBuildSettings.activeBuildTarget}", EditorStyles.miniLabel);
                EditorGUILayout.LabelField($"版本：{PlayerSettings.bundleVersion}", EditorStyles.miniLabel);
                if (busy) EditorGUILayout.LabelField("状态：构建中…", EditorStyles.miniBoldLabel);
            }
            EditorGUILayout.Space(6f);
            EditorGUILayout.EndVertical();
        }

        private void DrawNavButton(NavPage page, string title, params string[] iconNames)
        {
            bool selected = (NavPage)_navPage == page;
            Texture icon = null;
            foreach (string iconName in iconNames)
            {
                icon = EditorGUIUtility.FindTexture(iconName);
                if (icon != null) break;
            }
            var content = icon != null ? new GUIContent(title, icon) : new GUIContent(title);
            var style = selected ? _sidebarItemSelectedStyle : _sidebarItemStyle;
            Rect rect = GUILayoutUtility.GetRect(content, style, GUILayout.Height(30f), GUILayout.ExpandWidth(true));
            if (selected)
            {
                Color accent = EditorGUIUtility.isProSkin ? new Color(0.24f, 0.42f, 0.65f, 0.9f) : new Color(0.24f, 0.49f, 0.91f, 0.85f);
                EditorGUI.DrawRect(rect, accent);
            }
            if (GUI.Button(rect, content, style))
            {
                _navPage = (int)page;
                if (page == NavPage.Setting) SyncSelectedEnvIndex();
            }
        }

        private void DrawBuildPage(bool busy)
        {
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            var target = EditorUserBuildSettings.activeBuildTarget;
            var targetGroup = BuildPipeline.GetBuildTargetGroup(target);
            var backend = PlayerSettings.GetScriptingBackend(targetGroup);
            bool il2cpp = backend == ScriptingImplementation.IL2CPP;
            var environment = _config.GetSelectedEnvironment();

            _contentScroll = EditorGUILayout.BeginScrollView(_contentScroll);
            EditorGUILayout.Space(8f);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(12f);
                using (new EditorGUILayout.VerticalScope())
                {
                    using (new EditorGUI.DisabledScope(busy))
                    {
                        DrawPlatformCommonSection(target, targetGroup);
                        EditorGUILayout.Space(10f);
                        DrawEnvironmentSection(environment, settings, target);
                        EditorGUILayout.Space(10f);
                        DrawOtherBuildOptionsSection(targetGroup, backend, il2cpp, environment, settings);
                        EditorGUILayout.Space(10f);
                        DrawPreBuildCheckSection();
                        EditorGUILayout.Space(12f);
                        DrawActionButtons(environment, il2cpp, target);
                    }

                    DrawResultSection();
                    EditorGUILayout.Space(14f);
                }
                GUILayout.Space(12f);
            }
            EditorGUILayout.EndScrollView();
        }

        private void DrawPlatformCommonSection(BuildTarget target, BuildTargetGroup targetGroup)
        {
            DrawSectionHeader("平台通用配置");

            EditorGUI.BeginChangeCheck();
            string newVersion = EditorGUILayout.TextField("主版本号", PlayerSettings.bundleVersion);
            if (EditorGUI.EndChangeCheck())
                PlayerSettings.bundleVersion = newVersion;

            string versionError = TryValidate(() => HotUpdateEnvironmentConfig.ValidateVersion(PlayerSettings.bundleVersion));
            if (!string.IsNullOrEmpty(versionError))
                EditorGUILayout.HelpBox(versionError, MessageType.Error);

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                string newRoot = EditorGUILayout.TextField("打包文件路径", _config.outputRoot);
                if (EditorGUI.EndChangeCheck())
                {
                    _config.outputRoot = newRoot;
                    _config.Save();
                }
                if (GUILayout.Button("选择…", GUILayout.Width(64f)))
                {
                    string folder = EditorUtility.OpenFolderPanel("选择 Player 输出根目录", _config.outputRoot, "");
                    if (!string.IsNullOrEmpty(folder))
                    {
                        _config.outputRoot = folder;
                        _config.Save();
                    }
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("当前目标平台", $"{target}（{targetGroup}）");
                if (GUILayout.Button("Build Settings…", GUILayout.Width(118f)))
                    BuildPlayerWindow.ShowBuildPlayerWindow();
            }

            DrawPlatformVersionSubSection(target);
        }

        private void DrawPlatformVersionSubSection(BuildTarget target)
        {
            if (target == BuildTarget.Android)
            {
                DrawSubHeader("安卓通用设置");
                EditorGUI.BeginChangeCheck();
                int code = EditorGUILayout.IntField("构建版本号", PlayerSettings.Android.bundleVersionCode);
                if (EditorGUI.EndChangeCheck())
                    PlayerSettings.Android.bundleVersionCode = Mathf.Max(1, code);
            }
            else if (target == BuildTarget.iOS)
            {
                DrawSubHeader("iOS 通用设置");
                EditorGUI.BeginChangeCheck();
                string buildNumber = EditorGUILayout.TextField("构建版本号", PlayerSettings.iOS.buildNumber);
                if (EditorGUI.EndChangeCheck())
                    PlayerSettings.iOS.buildNumber = buildNumber;
            }
            else if (target == BuildTarget.StandaloneOSX)
            {
                DrawSubHeader("macOS 通用设置");
                EditorGUI.BeginChangeCheck();
                string buildNumber = EditorGUILayout.TextField("构建版本号", PlayerSettings.macOS.buildNumber);
                if (EditorGUI.EndChangeCheck())
                    PlayerSettings.macOS.buildNumber = buildNumber;
            }
        }

        private void DrawEnvironmentSection(HotUpdateEnvironment environment, AddressableAssetSettings settings, BuildTarget target)
        {
            DrawSectionHeader("环境与 CDN 选择");

            if (_config.environments == null || _config.environments.Count == 0)
            {
                EditorGUILayout.HelpBox("尚未配置任何环境，请前往 Setting 页面新增环境。", MessageType.Warning);
                return;
            }

            string[] envNames = _config.environments.Select(item => item?.name ?? "<空>").ToArray();
            int currentIndex = Mathf.Max(0, _config.environments.IndexOf(environment));

            using (new EditorGUILayout.HorizontalScope())
            {
                int selectedIndex = EditorGUILayout.Popup("目标环境", currentIndex, envNames);
                if (selectedIndex != currentIndex)
                {
                    var next = _config.environments[selectedIndex];
                    _config.selectedEnvironmentName = next.name;
                    _config.Save();
                    TrySyncAddressables(next, settings);
                    environment = next;
                }

                if (GUILayout.Button("管理环境…", GUILayout.Width(84f)))
                {
                    _editingEnvIndex = Mathf.Max(0, _config.environments.IndexOf(environment));
                    _navPage = (int)NavPage.Setting;
                }
            }

            if (environment == null) return;

            if (!string.IsNullOrWhiteSpace(environment.description))
                EditorGUILayout.LabelField("环境说明", environment.description, EditorStyles.miniLabel);

            string envError = TryValidate(() => HotUpdateEnvironmentConfig.ValidateEnvironment(environment, _config.environments));
            if (!string.IsNullOrEmpty(envError))
            {
                EditorGUILayout.HelpBox(envError, MessageType.Error);
                return;
            }

            string version = PlayerSettings.bundleVersion;
            string expectedProfile = HotUpdateEnvironmentConfig.GetProfileName(environment);
            string activeProfile = settings != null ? settings.profileSettings.GetProfileName(settings.activeProfileId) : "<未初始化>";
            bool profileSynced = settings != null &&
                                 string.Equals(activeProfile, expectedProfile, StringComparison.Ordinal) &&
                                 string.Equals(settings.profileSettings.GetValueByName(settings.activeProfileId, AddressableAssetSettings.kRemoteLoadPath),
                                     HotUpdateEnvironmentConfig.BuildRemoteLoadPath(environment), StringComparison.Ordinal) &&
                                 string.Equals(settings.profileSettings.GetValueByName(settings.activeProfileId, AddressableAssetSettings.kRemoteBuildPath),
                                     HotUpdateEnvironmentConfig.BuildRemoteBuildPath(environment), StringComparison.Ordinal);

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Addressables Profile", profileSynced ? $"{activeProfile}（已同步）" : $"{activeProfile} → 待同步为 {expectedProfile}");
                if (!profileSynced && settings != null && GUILayout.Button("立即同步", GUILayout.Width(84f)))
                    TrySyncAddressables(environment, settings);
            }

            DrawSelectablePath("远程构建目录", HotUpdateEnvironmentConfig.ResolveRemoteBuildDirectory(environment, version, target));
            DrawSelectablePath("远程 CDN 地址", HotUpdateEnvironmentConfig.ResolveRemoteLoadUrl(environment, version, target));
            string publishLabel = environment.publishMode == HotUpdatePublishMode.GitPush
                ? $"Git 自动推送（{environment.gitBranch}）"
                : "仅本地输出（不自动上传）";
            EditorGUILayout.LabelField("产物发布方式", publishLabel);
        }

        private void DrawOtherBuildOptionsSection(
            BuildTargetGroup targetGroup,
            ScriptingImplementation backend,
            bool il2cpp,
            HotUpdateEnvironment environment,
            AddressableAssetSettings settings)
        {
            DrawSectionHeader("其他打包配置");

            int backendIndex = Array.IndexOf(SupportedBackends, backend);
            if (backendIndex >= 0)
            {
                int newBackendIndex = EditorGUILayout.Popup("脚本后端", backendIndex, SupportedBackendLabels);
                if (newBackendIndex != backendIndex)
                    PlayerSettings.SetScriptingBackend(targetGroup, SupportedBackends[newBackendIndex]);
            }
            else
            {
                EditorGUILayout.LabelField("脚本后端", backend.ToString());
            }

            if (!il2cpp)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.HelpBox("热更主包必须使用 IL2CPP 脚本后端。", MessageType.Warning);
                    if (GUILayout.Button("切换 IL2CPP", GUILayout.Width(92f), GUILayout.Height(36f)))
                        PlayerSettings.SetScriptingBackend(targetGroup, ScriptingImplementation.IL2CPP);
                }
            }

            using (new EditorGUI.DisabledScope(!il2cpp))
            {
                var compilerConfig = PlayerSettings.GetIl2CppCompilerConfiguration(targetGroup);
                var nextCompilerConfig = (Il2CppCompilerConfiguration)EditorGUILayout.EnumPopup("IL2CPP 编译器配置", compilerConfig);
                if (nextCompilerConfig != compilerConfig)
                    PlayerSettings.SetIl2CppCompilerConfiguration(targetGroup, nextCompilerConfig);
            }

            EditorGUILayout.Space(4f);
            bool development = EditorUserBuildSettings.development;
            bool nextDevelopment = EditorGUILayout.ToggleLeft("启用调试选项（Development Build）", development);
            if (nextDevelopment != development) EditorUserBuildSettings.development = nextDevelopment;

            using (new EditorGUI.IndentLevelScope())
            using (new EditorGUI.DisabledScope(!nextDevelopment))
            {
                bool connectProfiler = EditorUserBuildSettings.connectProfiler;
                bool nextConnect = EditorGUILayout.Toggle("自动连接 Profiler", connectProfiler);
                if (nextConnect != connectProfiler) EditorUserBuildSettings.connectProfiler = nextConnect;

                bool deepProfiling = EditorUserBuildSettings.buildWithDeepProfilingSupport;
                bool nextDeep = EditorGUILayout.Toggle("启用深度性能分析", deepProfiling);
                if (nextDeep != deepProfiling) EditorUserBuildSettings.buildWithDeepProfilingSupport = nextDeep;

                bool allowDebug = EditorUserBuildSettings.allowDebugging;
                bool nextDebug = EditorGUILayout.Toggle("启用脚本调试", allowDebug);
                if (nextDebug != allowDebug) EditorUserBuildSettings.allowDebugging = nextDebug;
            }

            EditorGUILayout.Space(6f);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel("构建类型");
                _buildType = GUILayout.Toolbar(_buildType, BuildTypeLabels, GUILayout.Height(24f));
            }

            EditorGUILayout.Space(4f);
            if (_buildType == 0)
            {
                EditorGUI.BeginChangeCheck();
                bool runAfter = EditorGUILayout.Toggle("打包后运行", _config.runAfterBuild);
                if (EditorGUI.EndChangeCheck())
                {
                    _config.runAfterBuild = runAfter;
                    _config.Save();
                }
                DrawAutoPublishToggle(environment);
                EditorGUILayout.LabelField("流程：同步环境 Profile → 生成 DLL/AOT → 构建 Addressables → 打包 Player" +
                    (environment != null && environment.publishMode == HotUpdatePublishMode.GitPush && environment.autoPublishAfterBuild
                        ? " → 推送 Git CDN"
                        : ""), EditorStyles.miniLabel);
            }
            else if (_buildType == 1)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.BeginChangeCheck();
                    string nextStateFile = EditorGUILayout.TextField("主包内容状态", _stateFile);
                    if (EditorGUI.EndChangeCheck())
                    {
                        _stateFile = nextStateFile;
                        EditorPrefs.SetString(StateFilePrefKey, _stateFile);
                    }
                    if (GUILayout.Button("选择…", GUILayout.Width(64f)))
                    {
                        string directory = File.Exists(_stateFile) ? Path.GetDirectoryName(_stateFile) : "";
                        string file = EditorUtility.OpenFilePanel("选择已发布主包的 addressables_content_state.bin", directory, "bin");
                        if (!string.IsNullOrEmpty(file))
                        {
                            _stateFile = file;
                            EditorPrefs.SetString(StateFilePrefKey, _stateFile);
                        }
                    }
                }

                _compileDlls = EditorGUILayout.Toggle("编译并检查补丁 DLL", _compileDlls);
                DrawAutoPublishToggle(environment);

                if (!File.Exists(HotUpdateSetup.ManifestPath) || !Directory.Exists(HotUpdateSetup.AotDirectory) ||
                    (_compileDlls && !Directory.Exists(HotUpdateBuild.GetAotBaselineDirectory(EditorUserBuildSettings.activeBuildTarget))))
                    EditorGUILayout.HelpBox("请先恢复对应主包的热更清单、AOT 导出和裁剪基线。", MessageType.Warning);

                var content = settings?.FindGroup(HotUpdateSetup.ContentGroup)?.GetSchema<BundledAssetGroupSchema>();
                if (content != null && content.LoadPath.GetName(settings) == AddressableAssetSettings.kLocalLoadPath)
                    EditorGUILayout.HelpBox("HotUpdateContent 当前使用本地路径，场景、UI 和配置表随主包发布；若需远程热更资源，请先将该组切换为 Remote 路径。", MessageType.Warning);
            }
            else
            {
                DrawSingleStepButtons(environment, il2cpp);
            }
        }

        private void DrawAutoPublishToggle(HotUpdateEnvironment environment)
        {
            if (environment == null || environment.publishMode != HotUpdatePublishMode.GitPush) return;
            EditorGUI.BeginChangeCheck();
            bool autoPublish = EditorGUILayout.Toggle("构建后自动推送 Git CDN", environment.autoPublishAfterBuild);
            if (EditorGUI.EndChangeCheck())
            {
                environment.autoPublishAfterBuild = autoPublish;
                _config.Save();
            }
        }

        private void DrawSingleStepButtons(HotUpdateEnvironment environment, bool il2cpp)
        {
            bool validEnv = environment != null &&
                            string.IsNullOrEmpty(TryValidate(() => HotUpdateEnvironmentConfig.ValidateEnvironment(environment, _config.environments)));
            bool validVersion = string.IsNullOrEmpty(TryValidate(() => HotUpdateEnvironmentConfig.ValidateVersion(PlayerSettings.bundleVersion)));
            bool canRun = validEnv && validVersion;

            using (new EditorGUI.DisabledScope(!canRun || !il2cpp))
            {
                const string generate = "1. 生成主包 DLL 与 AOT 元数据";
                if (GUILayout.Button(generate, GUILayout.Height(26f)))
                    HotUpdateBuildWorkflow.StartSingleStep(environment, generate, HotUpdateBuild.GenerateBaseContent,
                        requireIl2Cpp: true, runPreBuildCheck: _config.enablePreBuildCheck);
            }

            using (new EditorGUI.DisabledScope(!canRun))
            {
                const string addressables = "2. 仅构建 Addressables 资源";
                if (GUILayout.Button(addressables, GUILayout.Height(26f)))
                    HotUpdateBuildWorkflow.StartSingleStep(environment, addressables, HotUpdateBuild.BuildAddressables,
                        recordContentOutput: true, runPreBuildCheck: _config.enablePreBuildCheck);

                const string compile = "3. 仅编译并检查热更补丁 DLL";
                if (GUILayout.Button(compile, GUILayout.Height(26f)))
                    HotUpdateBuildWorkflow.StartSingleStep(environment, compile, HotUpdateBuild.CompileAndExportHotUpdate,
                        runPreBuildCheck: _config.enablePreBuildCheck);
            }

            bool canPublish = validEnv && validVersion && environment.publishMode == HotUpdatePublishMode.GitPush;
            using (new EditorGUI.DisabledScope(!canPublish))
            {
                if (GUILayout.Button("4. 立即推送当前环境远程产物至 Git CDN", GUILayout.Height(26f)))
                    HotUpdateBuildWorkflow.StartPublishOnly(environment);
            }
        }

        private void DrawPreBuildCheckSection()
        {
            DrawSectionHeader("打包前检查");
            EditorGUI.BeginChangeCheck();
            bool check = EditorGUILayout.Toggle("启用", _config.enablePreBuildCheck);
            if (EditorGUI.EndChangeCheck())
            {
                _config.enablePreBuildCheck = check;
                _config.Save();
            }
            EditorGUILayout.LabelField("构建前自动校验程序集边界（Main 不可反向引用热更程序集）、环境配置与版本号格式。", EditorStyles.miniLabel);
        }

        private void DrawActionButtons(HotUpdateEnvironment environment, bool il2cpp, BuildTarget target)
        {
            if (_buildType == 2) return;

            bool validEnv = environment != null &&
                            string.IsNullOrEmpty(TryValidate(() => HotUpdateEnvironmentConfig.ValidateEnvironment(environment, _config.environments)));
            bool validVersion = string.IsNullOrEmpty(TryValidate(() => HotUpdateEnvironmentConfig.ValidateVersion(PlayerSettings.bundleVersion)));
            bool autoPublish = environment != null && environment.publishMode == HotUpdatePublishMode.GitPush && environment.autoPublishAfterBuild;

            using (new EditorGUILayout.HorizontalScope())
            {
                if (_buildType == 0)
                {
                    bool canBuild = validEnv && validVersion && il2cpp && !string.IsNullOrWhiteSpace(_config.outputRoot);
                    using (new EditorGUI.DisabledScope(!canBuild))
                    {
                        if (GUILayout.Button("构建新主包", GUILayout.Height(34f)))
                            HotUpdateBuildWorkflow.StartPlayerBuild(
                                environment, _config.outputRoot.Trim(), autoPublish, _config.runAfterBuild, _config.enablePreBuildCheck);
                    }
                }
                else
                {
                    bool canPatch = validEnv && validVersion && File.Exists(_stateFile);
                    using (new EditorGUI.DisabledScope(!canPatch))
                    {
                        if (GUILayout.Button("打热更包", GUILayout.Height(34f)))
                            HotUpdateBuildWorkflow.StartPatchBuild(
                                environment, Path.GetFullPath(_stateFile), _compileDlls, autoPublish, _config.enablePreBuildCheck);
                    }
                }

                if (environment != null && environment.publishMode == HotUpdatePublishMode.GitPush)
                {
                    string remoteDir = HotUpdateEnvironmentConfig.ResolveRemoteBuildDirectory(environment, PlayerSettings.bundleVersion, target);
                    bool hasOutput = validEnv && validVersion && Directory.Exists(remoteDir);
                    using (new EditorGUI.DisabledScope(!hasOutput))
                    {
                        if (GUILayout.Button("手动推送至 Git CDN", GUILayout.Width(155f), GUILayout.Height(34f)))
                            HotUpdateBuildWorkflow.StartPublishOnly(environment);
                    }
                }
            }
        }

        private static void DrawResultSection()
        {
            string status = HotUpdateBuildWorkflow.Status;
            if (string.IsNullOrEmpty(status)) return;

            EditorGUILayout.Space(12f);
            EditorGUILayout.HelpBox(status, HotUpdateBuildWorkflow.HasError ? MessageType.Error : MessageType.Info);

            string output = HotUpdateBuildWorkflow.OutputDirectory;
            if (!string.IsNullOrEmpty(output) && Directory.Exists(output))
            {
                DrawSelectablePath("Player 产物", output);
                if (GUILayout.Button("打开 Player 产物目录", GUILayout.Width(160f)))
                    EditorUtility.RevealInFinder(output);
            }

            string remoteOutput = HotUpdateBuildWorkflow.RemoteOutputDirectory;
            if (!string.IsNullOrEmpty(remoteOutput) && Directory.Exists(remoteOutput))
            {
                DrawSelectablePath("远程构建产物", remoteOutput);
                if (GUILayout.Button("打开远程产物目录", GUILayout.Width(160f)))
                    EditorUtility.RevealInFinder(remoteOutput);
            }

            string state = HotUpdateBuildWorkflow.BuiltContentState;
            if (!string.IsNullOrEmpty(state) && File.Exists(state))
                DrawSelectablePath("主包内容状态", state);

            string liveUrl = HotUpdateBuildWorkflow.PublishedUrl;
            if (!string.IsNullOrEmpty(liveUrl))
            {
                DrawSelectablePath("远端 CDN 地址", liveUrl);
                if (GUILayout.Button("浏览器打开 CDN 根目录", GUILayout.Width(160f)))
                    Application.OpenURL(liveUrl);
            }
        }

        private void DrawSettingPage(bool busy)
        {
            _settingScroll = EditorGUILayout.BeginScrollView(_settingScroll);
            EditorGUILayout.Space(8f);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(12f);
                using (new EditorGUILayout.VerticalScope())
                using (new EditorGUI.DisabledScope(busy))
                {
                    DrawSectionHeader("环境与 CDN 配置管理");

                    using (new EditorGUILayout.HorizontalScope())
                    {
                        if (GUILayout.Button("+ 新增环境", GUILayout.Width(100f), GUILayout.Height(24f)))
                        {
                            var created = _config.AddEnvironment("Custom");
                            _editingEnvIndex = _config.environments.IndexOf(created);
                        }
                        if (GUILayout.Button("恢复默认环境", GUILayout.Width(105f), GUILayout.Height(24f)))
                        {
                            if (EditorUtility.DisplayDialog("恢复默认环境", "将重置环境列表为 Local / Dev / Release，是否继续？", "重置", "取消"))
                            {
                                _config.ResetDefaults();
                                _config.Save();
                                SyncSelectedEnvIndex();
                            }
                        }
                        GUILayout.FlexibleSpace();
                        if (GUILayout.Button("定位配置文件", GUILayout.Width(96f), GUILayout.Height(24f)))
                            EditorGUIUtility.PingObject(_config);
                    }

                    EditorGUILayout.Space(8f);
                    if (_config.environments == null || _config.environments.Count == 0)
                    {
                        EditorGUILayout.HelpBox("当前没有环境，请点击上方「+ 新增环境」。", MessageType.Info);
                    }
                    else
                    {
                        string[] tabs = _config.environments.Select(item =>
                        {
                            string label = string.IsNullOrWhiteSpace(item?.name) ? "<未命名>" : item.name;
                            return string.Equals(label, _config.selectedEnvironmentName, StringComparison.OrdinalIgnoreCase)
                                ? $"★ {label}"
                                : label;
                        }).ToArray();

                        _editingEnvIndex = Mathf.Clamp(_editingEnvIndex, 0, _config.environments.Count - 1);
                        _editingEnvIndex = GUILayout.Toolbar(_editingEnvIndex, tabs, GUILayout.Height(26f));
                        EditorGUILayout.Space(8f);

                        var env = _config.environments[_editingEnvIndex];
                        DrawEnvironmentEditor(env);
                    }

                    EditorGUILayout.Space(14f);
                }
                GUILayout.Space(12f);
            }
            EditorGUILayout.EndScrollView();
        }

        private void DrawEnvironmentEditor(HotUpdateEnvironment env)
        {
            if (env == null) return;
            bool isSelected = string.Equals(env.name, _config.selectedEnvironmentName, StringComparison.OrdinalIgnoreCase);

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUI.BeginChangeCheck();
                string oldName = env.name;
                env.name = EditorGUILayout.TextField("环境名称", env.name);
                env.description = EditorGUILayout.TextField("环境说明", env.description);

                EditorGUILayout.Space(6f);
                DrawSubHeader("CDN 与构建路径");
                env.cdnBaseUrl = EditorGUILayout.TextField("CDN 根地址", env.cdnBaseUrl);
                env.pathPrefix = EditorGUILayout.TextField("目录前缀（可选）", env.pathPrefix);
                env.remoteBuildRoot = EditorGUILayout.TextField("远程构建根目录", env.remoteBuildRoot);
                env.isolateByVersion = EditorGUILayout.Toggle("按主版本号隔离目录", env.isolateByVersion);

                EditorGUILayout.Space(6f);
                DrawSubHeader("远端发布设置");
                env.publishMode = (HotUpdatePublishMode)EditorGUILayout.EnumPopup("发布方式", env.publishMode);
                if (env.publishMode == HotUpdatePublishMode.GitPush)
                {
                    env.gitRepoUrl = EditorGUILayout.TextField("Git 仓库地址", env.gitRepoUrl);
                    env.gitBranch = EditorGUILayout.TextField("目标分支", env.gitBranch);
                    env.autoPublishAfterBuild = EditorGUILayout.Toggle("构建后默认自动推送", env.autoPublishAfterBuild);
                    env.pruneRemovedFiles = EditorGUILayout.Toggle("清理目录中已删除的旧文件", env.pruneRemovedFiles);
                    if (env.pruneRemovedFiles)
                        EditorGUILayout.HelpBox("开启清理后，推送会删除该版本目录中本次未生成的旧文件。发增量补丁时建议保持关闭，防止旧 catalog 引用的 bundle 404。", MessageType.Warning);
                    else
                        EditorGUILayout.LabelField("提示：增量热更建议保持关闭，自动保留历史旧 bundle，并自动维护 .nojekyll。", EditorStyles.miniLabel);

                    string cacheDir = HotUpdateGitPublisher.GetCacheDirectory(env.gitRepoUrl, env.gitBranch);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        DrawSelectablePath("本地 Git 缓存", cacheDir);
                        using (new EditorGUI.DisabledScope(!Directory.Exists(cacheDir)))
                            if (GUILayout.Button("打开", GUILayout.Width(50f)))
                                EditorUtility.RevealInFinder(cacheDir);
                    }
                }

                if (EditorGUI.EndChangeCheck())
                {
                    if (isSelected && !string.IsNullOrWhiteSpace(env.name) && !string.Equals(oldName, env.name, StringComparison.Ordinal))
                        _config.selectedEnvironmentName = env.name;
                    _config.Save();
                }

                EditorGUILayout.Space(8f);
                DrawSubHeader("路径实时预览");
                string error = TryValidate(() => HotUpdateEnvironmentConfig.ValidateEnvironment(env, _config.environments));
                if (!string.IsNullOrEmpty(error))
                {
                    EditorGUILayout.HelpBox(error, MessageType.Error);
                }
                else
                {
                    var target = EditorUserBuildSettings.activeBuildTarget;
                    string version = PlayerSettings.bundleVersion;
                    DrawSelectablePath("Profile 名称", HotUpdateEnvironmentConfig.GetProfileName(env));
                    DrawSelectablePath("Remote.BuildPath 模板", HotUpdateEnvironmentConfig.BuildRemoteBuildPath(env));
                    DrawSelectablePath("Remote.LoadPath 模板", HotUpdateEnvironmentConfig.BuildRemoteLoadPath(env));
                    DrawSelectablePath("当前解析目录", HotUpdateEnvironmentConfig.ResolveRemoteBuildDirectory(env, version, target));
                    DrawSelectablePath("当前解析 URL", HotUpdateEnvironmentConfig.ResolveRemoteLoadUrl(env, version, target));
                }

                EditorGUILayout.Space(8f);
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(!string.IsNullOrEmpty(error)))
                    {
                        if (GUILayout.Button(isSelected ? "同步到 Addressables Profile" : "设为当前环境并同步 Profile", GUILayout.Height(28f)))
                        {
                            _config.selectedEnvironmentName = env.name;
                            _config.Save();
                            TrySyncAddressables(env, AddressableAssetSettingsDefaultObject.Settings);
                        }
                    }

                    using (new EditorGUI.DisabledScope(_config.environments.Count <= 1))
                    {
                        if (GUILayout.Button("删除此环境", GUILayout.Width(96f), GUILayout.Height(28f)))
                        {
                            if (EditorUtility.DisplayDialog("删除环境", $"确定删除环境「{env.name}」吗？", "删除", "取消"))
                            {
                                _config.RemoveEnvironment(env.name);
                                _editingEnvIndex = Mathf.Clamp(_editingEnvIndex, 0, Mathf.Max(0, _config.environments.Count - 1));
                            }
                        }
                    }
                }
            }
        }

        private void SyncSelectedEnvIndex()
        {
            if (_config == null || _config.environments == null || _config.environments.Count == 0)
            {
                _editingEnvIndex = 0;
                return;
            }
            var selected = _config.GetSelectedEnvironment();
            _editingEnvIndex = Mathf.Max(0, _config.environments.IndexOf(selected));
        }

        private static void TrySyncAddressables(HotUpdateEnvironment environment, AddressableAssetSettings settings)
        {
            if (environment == null || settings == null) return;
            try
            {
                HotUpdateEnvironmentConfig.ApplyToAddressables(environment, settings);
                Debug.Log($"[HotUpdate] 已切换并同步 Addressables Profile：{HotUpdateEnvironmentConfig.GetProfileName(environment)} → {HotUpdateEnvironmentConfig.BuildRemoteLoadPath(environment)}");
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[HotUpdate] 同步 Addressables Profile 失败：{ex.Message}");
            }
        }

        private static string TryValidate(Action validate)
        {
            try
            {
                validate();
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        private void DrawSectionHeader(string title)
        {
            EditorGUILayout.LabelField(title, _sectionHeaderStyle);
            Rect line = GUILayoutUtility.GetRect(1f, 1f, GUILayout.ExpandWidth(true));
            Color lineColor = EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, 0.14f) : new Color(0f, 0f, 0f, 0.18f);
            EditorGUI.DrawRect(line, lineColor);
            EditorGUILayout.Space(5f);
        }

        private void DrawSubHeader(string title)
        {
            Rect rect = GUILayoutUtility.GetRect(1f, 20f, GUILayout.ExpandWidth(true));
            Color bg = EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, 0.06f) : new Color(0f, 0f, 0f, 0.06f);
            EditorGUI.DrawRect(rect, bg);
            GUI.Label(new Rect(rect.x + 6f, rect.y + 1f, rect.width - 12f, rect.height), title, _subHeaderStyle);
            EditorGUILayout.Space(3f);
        }

        private static void DrawVerticalDivider()
        {
            Rect rect = GUILayoutUtility.GetRect(1f, 1f, GUILayout.Width(1f), GUILayout.ExpandHeight(true));
            Color color = EditorGUIUtility.isProSkin ? new Color(0.1f, 0.1f, 0.1f) : new Color(0.65f, 0.65f, 0.65f);
            EditorGUI.DrawRect(rect, color);
        }

        private static void DrawSelectablePath(string label, string path)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PrefixLabel(label);
                EditorGUILayout.SelectableLabel(path ?? "", EditorStyles.textField, GUILayout.Height(EditorGUIUtility.singleLineHeight));
            }
        }

        private void EnsureStyles()
        {
            if (_sectionHeaderStyle != null) return;

            _sectionHeaderStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 12
            };
            _subHeaderStyle = new GUIStyle(EditorStyles.label)
            {
                fontSize = 11,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft
            };
            _sidebarItemStyle = new GUIStyle(EditorStyles.label)
            {
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(14, 8, 4, 4),
                fontSize = 12
            };
            _sidebarItemSelectedStyle = new GUIStyle(_sidebarItemStyle)
            {
                fontStyle = FontStyle.Bold
            };
            _sidebarItemSelectedStyle.normal.textColor = Color.white;
            _badgeStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 13
            };
        }
    }
}
