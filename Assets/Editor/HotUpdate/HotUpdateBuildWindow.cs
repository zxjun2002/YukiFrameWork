using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;
using Yuki.HotUpdate;

namespace Yuki.Editor.HotUpdate
{
    internal sealed class HotUpdateBuildWindow : EditorWindow
    {
        private const string StateFilePrefKey = "Yuki.HotUpdate.LastStateFile";
        private static readonly string[] BuildTypeLabels = { "新主包", "打热更包", "单步工具" };
        private static readonly string[] PreviewTabLabels = { "热更范围与漏打检查", "已打包 / 线上包检视" };
        private static readonly string[] BundleFilterLabels = { "全部 Bundle", "仅 Remote（可热更）", "仅 Local（主包内）" };
        private static readonly ScriptingImplementation[] SupportedBackends =
        {
            ScriptingImplementation.Mono2x,
            ScriptingImplementation.IL2CPP
        };
        private static readonly string[] SupportedBackendLabels = { "Mono", "IL2CPP" };

        private enum NavPage
        {
            Build = 0,
            Preview = 1,
            Setting = 2
        }

        [SerializeField] private int _navPage;
        [SerializeField] private int _buildType;
        [SerializeField] private int _previewTab;
        [SerializeField] private int _bundleFilter;
        [SerializeField] private int _editingEnvIndex;
        [SerializeField] private int _selectedPackageIndex;
        [SerializeField] private int _selectedBaselineIndex;
        [SerializeField] private bool _useManualStateFile;
        [SerializeField] private string _stateFile = "";
        [SerializeField] private bool _compileDlls = true;
        [SerializeField] private bool _showGuideFoldout = true;
        [SerializeField] private bool _showHotCodeFoldout = true;
        [SerializeField] private bool _showRemoteAssetsFoldout = true;
        [SerializeField] private bool _showLocalAssetsFoldout;
        [SerializeField] private string _scopeSearch = "";
        [SerializeField] private string _catalogSearch = "";

        private Vector2 _contentScroll;
        private Vector2 _previewScroll;
        private Vector2 _settingScroll;
        private HotUpdateEnvironmentConfig _config;
        private List<HotUpdateBaselineRecord> _baselines;
        private string _baselinesCacheKey;
        private ProjectScopeReport _scopeReport;
        private List<DiscoveredPackageSource> _discoveredPackages;
        private CatalogInspectionReport _catalogReport;
        private string _catalogStatusMessage;
        private bool _catalogHasError;
        private bool _fetchingOnline;
        private readonly HashSet<string> _expandedBundles = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _expandedAssemblies = new HashSet<string>(StringComparer.Ordinal);

        private GUIStyle _sidebarItemStyle;
        private GUIStyle _sidebarItemSelectedStyle;
        private GUIStyle _sectionHeaderStyle;
        private GUIStyle _subHeaderStyle;
        private GUIStyle _badgeStyle;
        private GUIStyle _tagRemoteStyle;
        private GUIStyle _tagLocalStyle;

        [MenuItem("Tool/打包")]
        private static void Open()
        {
            var window = GetWindow<HotUpdateBuildWindow>("AutoBuild");
            window.minSize = new Vector2(800f, 560f);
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
                    switch ((NavPage)_navPage)
                    {
                        case NavPage.Build:
                            DrawBuildPage(busy);
                            break;
                        case NavPage.Preview:
                            DrawPreviewPage(busy);
                            break;
                        default:
                            DrawSettingPage(busy);
                            break;
                    }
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
            DrawNavButton(NavPage.Preview, " Preview", "d_ViewToolOrbit", "Search Icon", "d_UnityEditor.InspectorWindow");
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
                else if (_fetchingOnline) EditorGUILayout.LabelField("状态：拉取线上包…", EditorStyles.miniBoldLabel);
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
                else if (page == NavPage.Preview) RefreshPreviewData(refreshCatalogList: _discoveredPackages == null);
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

            var contentSchema = settings?.FindGroup(HotUpdateSetup.ContentGroup)?.GetSchema<BundledAssetGroupSchema>();
            if (contentSchema != null && contentSchema.LoadPath.GetName(settings) == AddressableAssetSettings.kLocalLoadPath)
            {
                EditorGUILayout.Space(4f);
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.HelpBox("HotUpdateContent 当前使用本地路径，场景、UI 和配置表随主包发布，无法远程热更。", MessageType.Warning);
                    if (GUILayout.Button("改为 Remote", GUILayout.Width(92f), GUILayout.Height(36f)))
                        FixContentGroupRemote();
                }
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
                DrawPatchBaselineSelector(environment);
                _compileDlls = EditorGUILayout.Toggle("编译并检查补丁 DLL", _compileDlls);
                DrawAutoPublishToggle(environment);

                var activeBaseline = GetSelectedBaseline();
                bool hasArchivedAot = activeBaseline != null && !activeBaseline.isCurrentWorkspaceFallback && activeBaseline.hasAotSnapshot;
                if (!hasArchivedAot && (!File.Exists(HotUpdateSetup.ManifestPath) || !Directory.Exists(HotUpdateSetup.AotDirectory) ||
                    (_compileDlls && !Directory.Exists(HotUpdateBuild.GetAotBaselineDirectory(EditorUserBuildSettings.activeBuildTarget)))))
                    EditorGUILayout.HelpBox("请先恢复对应主包的热更清单、AOT 导出和裁剪基线。", MessageType.Warning);
            }
            else
            {
                DrawSingleStepButtons(environment, il2cpp);
            }
        }

        private void DrawPatchBaselineSelector(HotUpdateEnvironment environment)
        {
            var target = EditorUserBuildSettings.activeBuildTarget;
            string cacheKey = $"{environment?.name}|{target}|{PlayerSettings.bundleVersion}";
            if (_baselines == null || !string.Equals(_baselinesCacheKey, cacheKey, StringComparison.Ordinal))
                RefreshBaselines(environment, target);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (_baselines.Count > 0)
                {
                    string[] labels = _baselines.Select(b => b.DisplayLabel).ToArray();
                    _selectedBaselineIndex = Mathf.Clamp(_selectedBaselineIndex, 0, _baselines.Count - 1);
                    using (new EditorGUI.DisabledScope(_useManualStateFile))
                    {
                        int nextIdx = EditorGUILayout.Popup("目标主包版本", _selectedBaselineIndex, labels);
                        if (nextIdx != _selectedBaselineIndex)
                        {
                            _selectedBaselineIndex = nextIdx;
                            var chosen = _baselines[_selectedBaselineIndex];
                            if (!string.IsNullOrWhiteSpace(chosen.version) &&
                                !string.Equals(PlayerSettings.bundleVersion, chosen.version, StringComparison.Ordinal))
                            {
                                PlayerSettings.bundleVersion = chosen.version;
                            }
                        }
                    }
                }
                else
                {
                    EditorGUILayout.LabelField("目标主包版本", "暂未发现已构建的主包版本");
                }

                if (GUILayout.Button("刷新", GUILayout.Width(48f)))
                    RefreshBaselines(environment, target);

                var current = GetSelectedBaseline();
                if (!_useManualStateFile && current != null && current.isCurrentWorkspaceFallback &&
                    GUILayout.Button("归档此版本", GUILayout.Width(76f)))
                {
                    try
                    {
                        HotUpdateBaselineArchive.ArchiveCurrentBaseline(environment?.name ?? "Default", target, current.version, current.stateFilePath);
                        RefreshBaselines(environment, target);
                    }
                    catch (Exception ex)
                    {
                        EditorUtility.DisplayDialog("归档失败", ex.Message, "确定");
                    }
                }
            }

            if (!_useManualStateFile)
            {
                var selected = GetSelectedBaseline();
                if (selected != null)
                {
                    EditorGUILayout.LabelField($"已自动匹配状态文件：{selected.stateFilePath}", EditorStyles.miniLabel);
                    if (!selected.isCurrentWorkspaceFallback)
                        EditorGUILayout.LabelField("打补丁时将自动恢复该版本归档的 manifest 与 AOT 裁剪基线。", EditorStyles.miniLabel);
                }
                else
                {
                    EditorGUILayout.HelpBox("当前平台未检测到已构建的主包基线。请先执行一次「构建新主包」，或勾选下方手动指定 .bin 文件。", MessageType.Warning);
                }
            }

            _useManualStateFile = EditorGUILayout.ToggleLeft("手动指定外部 .bin 文件（高级）", _useManualStateFile);
            if (_useManualStateFile)
            {
                using (new EditorGUI.IndentLevelScope())
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUI.BeginChangeCheck();
                    string nextStateFile = EditorGUILayout.TextField("内容状态 (.bin)", _stateFile);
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
            }
        }

        private void RefreshBaselines(HotUpdateEnvironment environment, BuildTarget target)
        {
            _baselines = HotUpdateBaselineArchive.DiscoverBaselines(environment?.name, target);
            _baselinesCacheKey = $"{environment?.name}|{target}|{PlayerSettings.bundleVersion}";
            if (_baselines.Count == 0)
            {
                _selectedBaselineIndex = 0;
                return;
            }
            int matchCurrent = _baselines.FindIndex(b => string.Equals(b.version, PlayerSettings.bundleVersion, StringComparison.OrdinalIgnoreCase));
            _selectedBaselineIndex = matchCurrent >= 0 ? matchCurrent : 0;
        }

        private HotUpdateBaselineRecord GetSelectedBaseline()
        {
            if (_baselines == null || _baselines.Count == 0) return null;
            int idx = Mathf.Clamp(_selectedBaselineIndex, 0, _baselines.Count - 1);
            return _baselines[idx];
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
                    var selectedBaseline = _useManualStateFile ? null : GetSelectedBaseline();
                    string resolvedState = selectedBaseline != null ? selectedBaseline.stateFilePath : _stateFile;
                    bool canPatch = validEnv && validVersion && !string.IsNullOrWhiteSpace(resolvedState) && File.Exists(resolvedState);
                    using (new EditorGUI.DisabledScope(!canPatch))
                    {
                        if (GUILayout.Button("打热更包", GUILayout.Height(34f)))
                            HotUpdateBuildWorkflow.StartPatchBuild(
                                environment,
                                Path.GetFullPath(resolvedState),
                                _compileDlls,
                                autoPublish,
                                _config.enablePreBuildCheck,
                                selectedBaseline);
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

        private void DrawPreviewPage(bool busy)
        {
            if (_scopeReport == null) RefreshPreviewData(refreshCatalogList: true);

            _previewScroll = EditorGUILayout.BeginScrollView(_previewScroll);
            EditorGUILayout.Space(8f);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(12f);
                using (new EditorGUILayout.VerticalScope())
                {
                    DrawSectionHeader("热更资产预览与线上包检视");
                    _previewTab = GUILayout.Toolbar(_previewTab, PreviewTabLabels, GUILayout.Height(26f));
                    EditorGUILayout.Space(8f);

                    if (_previewTab == 0)
                        DrawProjectScopePreview(busy);
                    else
                        DrawCatalogInspectorPreview(busy);

                    EditorGUILayout.Space(14f);
                }
                GUILayout.Space(12f);
            }
            EditorGUILayout.EndScrollView();
        }

        private void DrawProjectScopePreview(bool busy)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("重新扫描当前工程", GUILayout.Width(135f), GUILayout.Height(24f)))
                    RefreshPreviewData(refreshCatalogList: false);
                using (new EditorGUI.DisabledScope(busy))
                {
                    if (GUILayout.Button("自动补注册热更预制体与资源", GUILayout.Width(185f), GUILayout.Height(24f)))
                        FixRegisterContentAssets();
                }
                GUILayout.FlexibleSpace();
                EditorGUILayout.LabelField($"扫描时间：{_scopeReport.GeneratedAt:HH:mm:ss}", EditorStyles.miniLabel, GUILayout.Width(110f));
            }

            EditorGUILayout.Space(6f);
            DrawHotUpdateCapabilityGuide();
            EditorGUILayout.Space(8f);

            // 巡检告警区
            DrawSubHeader($"漏打与配置巡检（{(_scopeReport.Issues.Count == 0 ? "全部正常" : $"{_scopeReport.Issues.Count} 项需处理")}）");
            if (_scopeReport.Issues.Count == 0)
            {
                EditorGUILayout.HelpBox("当前工程的热更分组、预制体、场景与配置表配置完整，未发现漏打风险。", MessageType.Info);
            }
            else
            {
                foreach (var issue in _scopeReport.Issues)
                {
                    var msgType = issue.Severity == AuditSeverity.Error
                        ? MessageType.Error
                        : (issue.Severity == AuditSeverity.Warning ? MessageType.Warning : MessageType.Info);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.HelpBox($"{issue.Title}\n{issue.Detail}", msgType);
                        if (!string.IsNullOrEmpty(issue.FixActionId))
                        {
                            using (new EditorGUI.DisabledScope(busy))
                            {
                                if (GUILayout.Button("一键修复", GUILayout.Width(76f), GUILayout.Height(38f)))
                                {
                                    if (issue.FixActionId == "fix-content-remote") FixContentGroupRemote();
                                    else if (issue.FixActionId == "fix-register-content") FixRegisterContentAssets();
                                }
                            }
                        }
                    }
                }
            }

            EditorGUILayout.Space(8f);
            using (new EditorGUILayout.HorizontalScope())
            {
                _scopeSearch = EditorGUILayout.TextField("搜索资源/脚本", _scopeSearch);
                if (!string.IsNullOrEmpty(_scopeSearch) && GUILayout.Button("清空", GUILayout.Width(48f)))
                    _scopeSearch = "";
            }

            EditorGUILayout.Space(6f);
            // 1. 代码程序集边界
            _showHotCodeFoldout = EditorGUILayout.Foldout(_showHotCodeFoldout,
                $"代码程序集边界（{_scopeReport.Assemblies.Count} 个核心程序集）", toggleOnLabelClick: true, EditorStyles.foldoutHeader);
            if (_showHotCodeFoldout)
            {
                foreach (var asm in _scopeReport.Assemblies)
                {
                    var matchedScripts = FilterStrings(asm.SourceFiles, _scopeSearch);
                    if (!string.IsNullOrEmpty(_scopeSearch) && matchedScripts.Count == 0 &&
                        asm.AssemblyName.IndexOf(_scopeSearch, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;

                    using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            bool expanded = _expandedAssemblies.Contains(asm.AssemblyName);
                            bool nextExpanded = EditorGUILayout.Foldout(expanded, $"{asm.AssemblyName}.dll（{matchedScripts.Count} 个脚本）", true);
                            if (nextExpanded != expanded)
                            {
                                if (nextExpanded) _expandedAssemblies.Add(asm.AssemblyName);
                                else _expandedAssemblies.Remove(asm.AssemblyName);
                            }
                            GUILayout.Label(asm.IsHotUpdate ? "可热更" : "主包 AOT", asm.IsHotUpdate ? _tagRemoteStyle : _tagLocalStyle, GUILayout.Width(68f));
                        }
                        EditorGUILayout.LabelField(asm.DeliveryNote, EditorStyles.miniLabel);

                        if (_expandedAssemblies.Contains(asm.AssemblyName))
                        {
                            using (new EditorGUI.IndentLevelScope())
                            {
                                foreach (string script in matchedScripts)
                                {
                                    using (new EditorGUILayout.HorizontalScope())
                                    {
                                        EditorGUILayout.LabelField(script, EditorStyles.miniLabel);
                                        if (GUILayout.Button("定位", GUILayout.Width(44f), GUILayout.Height(16f)))
                                            PingAsset(script);
                                    }
                                }
                            }
                        }
                    }
                }
            }

            EditorGUILayout.Space(6f);
            // 2. 可热更远端资源
            var filteredRemote = FilterProjectAssets(_scopeReport.RemoteAssets, _scopeSearch);
            long remoteBytes = filteredRemote.Sum(x => x.FileSizeBytes);
            _showRemoteAssetsFoldout = EditorGUILayout.Foldout(_showRemoteAssetsFoldout,
                $"可热更资源 · Remote 组（{filteredRemote.Count} 项，源文件 {HotUpdatePackageInspector.FormatBytes(remoteBytes)}）",
                toggleOnLabelClick: true, EditorStyles.foldoutHeader);
            if (_showRemoteAssetsFoldout)
                DrawProjectAssetList(filteredRemote, "当前没有配置为 Remote 的资源。");

            EditorGUILayout.Space(6f);
            // 3. 主包固定本地资源
            var filteredLocal = FilterProjectAssets(_scopeReport.LocalAssets, _scopeSearch);
            long localBytes = filteredLocal.Sum(x => x.FileSizeBytes);
            _showLocalAssetsFoldout = EditorGUILayout.Foldout(_showLocalAssetsFoldout,
                $"主包固定资源 · Local 组（{filteredLocal.Count} 项，源文件 {HotUpdatePackageInspector.FormatBytes(localBytes)}）",
                toggleOnLabelClick: true, EditorStyles.foldoutHeader);
            if (_showLocalAssetsFoldout)
                DrawProjectAssetList(filteredLocal, "没有 Local 组资源。");
        }

        private void DrawHotUpdateCapabilityGuide()
        {
            _showGuideFoldout = EditorGUILayout.Foldout(_showGuideFoldout, "速查：本工程哪些内容能热更、哪些必须发新主包？", toggleOnLabelClick: true, EditorStyles.foldoutHeader);
            if (!_showGuideFoldout) return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("【可直接发补丁热更】", EditorStyles.boldLabel);
                EditorGUILayout.LabelField("• 代码：Config 程序集（配置结构）、Runtime 程序集（业务逻辑、Domain、业务 UI 面板、协议、ConfigTable）", EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.LabelField("• 资源：所有位于 Remote 分组（HotUpdateContent / HotUpdateDll）中的资源——SampleScene 场景、ConfData 配置表、UI 预制体、图片/材质/音效等（且该组 StaticContent 须关闭）", EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.Space(4f);
                EditorGUILayout.LabelField("【必须重新构建并安装新主包】", EditorStyles.boldLabel);
                EditorGUILayout.LabelField("• Main 程序集代码（启动器 HotUpdateLoader、IoC、EventCenter、UIManager、HttpModule、SaveModule、BehaviorTree 等所有带 Main.asmref 的目录）", EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.LabelField("• 首场景 Bootstrap.unity、AOTDll 补充元数据基线、原生插件（如 SQLCipher .dll/.so）、Unity/HybridCLR 版本或新增了主包裁剪后不存在的 AOT 泛型/类型", EditorStyles.wordWrappedMiniLabel);
            }
        }

        private void DrawProjectAssetList(List<ProjectAssetEntryInfo> items, string emptyHint)
        {
            if (items.Count == 0)
            {
                EditorGUILayout.HelpBox(emptyHint, MessageType.Info);
                return;
            }

            foreach (var group in items.GroupBy(x => x.GroupName))
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField($"分组：{group.Key}（{group.Count()} 项）", EditorStyles.boldLabel);
                    foreach (var item in group)
                    {
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            GUILayout.Label(item.IsRemote ? "Remote" : "Local", item.IsRemote ? _tagRemoteStyle : _tagLocalStyle, GUILayout.Width(54f));
                            EditorGUILayout.LabelField(item.Address, GUILayout.MinWidth(170f));
                            EditorGUILayout.LabelField(item.AssetTypeName, EditorStyles.miniLabel, GUILayout.Width(80f));
                            string labelText = item.Labels.Length > 0 ? "[" + string.Join(",", item.Labels) + "]" : "";
                            EditorGUILayout.LabelField(labelText, EditorStyles.miniLabel, GUILayout.Width(80f));
                            EditorGUILayout.LabelField(HotUpdatePackageInspector.FormatBytes(item.FileSizeBytes), EditorStyles.miniLabel, GUILayout.Width(64f));
                            if (GUILayout.Button("定位", GUILayout.Width(44f), GUILayout.Height(18f)))
                                PingAsset(item.AssetPath);
                        }
                        EditorGUILayout.LabelField("    " + item.AssetPath, EditorStyles.miniLabel);
                    }
                }
            }
        }

        private void DrawCatalogInspectorPreview(bool busy)
        {
            var env = _config.GetSelectedEnvironment();
            var target = EditorUserBuildSettings.activeBuildTarget;
            string version = PlayerSettings.bundleVersion;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("选择要检视的已构建包或线上 CDN 包", EditorStyles.boldLabel);

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("刷新本地/缓存包列表", GUILayout.Width(145f), GUILayout.Height(24f)))
                        RefreshDiscoveredPackages();

                    bool canSyncGit = !busy && env != null && env.publishMode == HotUpdatePublishMode.GitPush &&
                                      string.IsNullOrEmpty(TryValidate(() => HotUpdateEnvironmentConfig.ValidateEnvironment(env, _config.environments)));
                    using (new EditorGUI.DisabledScope(!canSyncGit))
                    {
                        if (GUILayout.Button("拉取 Git 线上历史列表", GUILayout.Width(148f), GUILayout.Height(24f)))
                            SyncGitCacheForPreview(env);
                    }

                    bool canFetchOnline = !_fetchingOnline && env != null &&
                                          string.IsNullOrEmpty(TryValidate(() => HotUpdateEnvironmentConfig.ValidateEnvironment(env, _config.environments))) &&
                                          string.IsNullOrEmpty(TryValidate(() => HotUpdateEnvironmentConfig.ValidateVersion(version)));
                    using (new EditorGUI.DisabledScope(!canFetchOnline))
                    {
                        if (GUILayout.Button(_fetchingOnline ? "正在拉取线上 CDN…" : $"在线拉取当前 CDN（{env?.name} / v{version}）", GUILayout.Height(24f)))
                            FetchOnlineCatalog(env, version, target);
                    }
                }

                EditorGUILayout.Space(4f);
                if (_discoveredPackages == null || _discoveredPackages.Count == 0)
                {
                    EditorGUILayout.HelpBox("暂未在 ServerData 或 Git 缓存中发现 catalog_*.json。可以先构建一次，或点击「在线拉取当前 CDN」/「拉取 Git 线上历史列表」。", MessageType.Info);
                }
                else
                {
                    string[] labels = _discoveredPackages.Select(p => p.DisplayName).ToArray();
                    _selectedPackageIndex = Mathf.Clamp(_selectedPackageIndex, 0, _discoveredPackages.Count - 1);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        _selectedPackageIndex = EditorGUILayout.Popup("已发现的包", _selectedPackageIndex, labels);
                        if (GUILayout.Button("解析此包", GUILayout.Width(76f)))
                            InspectSelectedDiscoveredPackage();
                        if (GUILayout.Button("打开目录", GUILayout.Width(70f)))
                            EditorUtility.RevealInFinder(_discoveredPackages[_selectedPackageIndex].PackageDirectory);
                    }
                }
            }

            if (!string.IsNullOrEmpty(_catalogStatusMessage))
                EditorGUILayout.HelpBox(_catalogStatusMessage, _catalogHasError ? MessageType.Error : MessageType.Info);

            if (_catalogReport == null) return;

            EditorGUILayout.Space(6f);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField($"包来源：{_catalogReport.SourceLabel}", EditorStyles.boldLabel);
                DrawSelectablePath("Catalog 位置", _catalogReport.CatalogLocation);
                EditorGUILayout.LabelField(
                    $"BuildHash：{_catalogReport.BuildResultHash}   |   " +
                    $"Remote 包：{_catalogReport.RemoteBundleCount} 个（{HotUpdatePackageInspector.FormatBytes(_catalogReport.RemoteTotalBytes)}）   |   " +
                    $"Local 包：{_catalogReport.LocalBundleCount} 个（{HotUpdatePackageInspector.FormatBytes(_catalogReport.LocalTotalBytes)}）   |   " +
                    $"总资源条目：{_catalogReport.TotalAssetCount}",
                    EditorStyles.miniLabel);
            }

            // 漏打与路径错位对比结果
            EditorGUILayout.Space(6f);
            DrawSubHeader($"与当前工程预期热更资源的对比结果（{(_catalogReport.ComparisonFindings.Count == 0 ? "完全匹配，无漏打" : $"{_catalogReport.ComparisonFindings.Count} 项异常")}）");
            if (_catalogReport.ComparisonFindings.Count == 0)
            {
                EditorGUILayout.HelpBox("当前工程中所有预期热更的 Remote 资源均已正确打入此包的 Remote Bundle。", MessageType.Info);
            }
            else
            {
                foreach (var finding in _catalogReport.ComparisonFindings)
                {
                    var msgType = finding.Severity == AuditSeverity.Error ? MessageType.Error : MessageType.Warning;
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.HelpBox($"[{finding.Address}] {finding.Reason}\n{finding.AssetPath}", msgType);
                        if (!string.IsNullOrEmpty(finding.AssetPath) && File.Exists(finding.AssetPath))
                        {
                            if (GUILayout.Button("定位", GUILayout.Width(48f), GUILayout.Height(36f)))
                                PingAsset(finding.AssetPath);
                        }
                    }
                }
            }

            // Bundle 与内部资源明细
            EditorGUILayout.Space(8f);
            using (new EditorGUILayout.HorizontalScope())
            {
                _bundleFilter = GUILayout.Toolbar(_bundleFilter, BundleFilterLabels, GUILayout.Height(22f));
                if (GUILayout.Button("全部展开", GUILayout.Width(68f), GUILayout.Height(22f)))
                {
                    foreach (var b in _catalogReport.Bundles) _expandedBundles.Add(b.BundleKey);
                }
                if (GUILayout.Button("全部折叠", GUILayout.Width(68f), GUILayout.Height(22f)))
                {
                    _expandedBundles.Clear();
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                _catalogSearch = EditorGUILayout.TextField("搜索 Bundle 或资源", _catalogSearch);
                if (!string.IsNullOrEmpty(_catalogSearch) && GUILayout.Button("清空", GUILayout.Width(48f)))
                    _catalogSearch = "";
            }

            EditorGUILayout.Space(4f);
            int shownBundles = 0;
            foreach (var bundle in _catalogReport.Bundles)
            {
                if (_bundleFilter == 1 && !bundle.IsRemote) continue;
                if (_bundleFilter == 2 && bundle.IsRemote) continue;

                bool bundleMatches = string.IsNullOrEmpty(_catalogSearch) ||
                                     bundle.FileName.IndexOf(_catalogSearch, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                     bundle.InternalId.IndexOf(_catalogSearch, StringComparison.OrdinalIgnoreCase) >= 0;
                var visibleAssets = bundleMatches
                    ? bundle.Assets
                    : bundle.Assets.Where(a =>
                        a.PrimaryKey.IndexOf(_catalogSearch, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        a.InternalId.IndexOf(_catalogSearch, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        a.Labels.Any(l => l.IndexOf(_catalogSearch, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();

                if (!bundleMatches && visibleAssets.Count == 0) continue;
                shownBundles++;

                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        bool expanded = _expandedBundles.Contains(bundle.BundleKey);
                        string title = $"{bundle.FileName}  （{bundle.Assets.Count} 项资源 · {HotUpdatePackageInspector.FormatBytes(bundle.BundleSizeBytes)}）";
                        bool nextExpanded = EditorGUILayout.Foldout(expanded, title, true);
                        if (nextExpanded != expanded)
                        {
                            if (nextExpanded) _expandedBundles.Add(bundle.BundleKey);
                            else _expandedBundles.Remove(bundle.BundleKey);
                        }
                        GUILayout.Label(bundle.IsRemote ? "Remote" : "Local", bundle.IsRemote ? _tagRemoteStyle : _tagLocalStyle, GUILayout.Width(54f));
                    }

                    if (_expandedBundles.Contains(bundle.BundleKey))
                    {
                        EditorGUILayout.LabelField($"加载路径：{bundle.InternalId}", EditorStyles.miniLabel);
                        if (!string.IsNullOrEmpty(bundle.Hash))
                            EditorGUILayout.LabelField($"Bundle Hash：{bundle.Hash}", EditorStyles.miniLabel);

                        if (visibleAssets.Count == 0)
                        {
                            EditorGUILayout.LabelField("    （依赖/内置着色器或无显式 Address 条目的 Bundle）", EditorStyles.miniLabel);
                        }
                        else
                        {
                            using (new EditorGUI.IndentLevelScope())
                            {
                                foreach (var asset in visibleAssets)
                                {
                                    using (new EditorGUILayout.HorizontalScope())
                                    {
                                        EditorGUILayout.LabelField(asset.PrimaryKey, GUILayout.MinWidth(180f));
                                        EditorGUILayout.LabelField(asset.ResourceTypeName, EditorStyles.miniLabel, GUILayout.Width(95f));
                                        string labelText = asset.Labels.Count > 0 ? "[" + string.Join(",", asset.Labels) + "]" : "";
                                        EditorGUILayout.LabelField(labelText, EditorStyles.miniLabel, GUILayout.Width(80f));
                                        if (asset.InternalId.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) && File.Exists(asset.InternalId))
                                        {
                                            if (GUILayout.Button("定位", GUILayout.Width(44f), GUILayout.Height(16f)))
                                                PingAsset(asset.InternalId);
                                        }
                                    }
                                    EditorGUILayout.LabelField("    " + asset.InternalId, EditorStyles.miniLabel);
                                }
                            }
                        }
                    }
                }
            }

            if (shownBundles == 0)
                EditorGUILayout.HelpBox("当前筛选条件下没有匹配的 Bundle。", MessageType.Info);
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

        private void RefreshPreviewData(bool refreshCatalogList)
        {
            _scopeReport = HotUpdatePackageInspector.InspectProjectScope();
            if (refreshCatalogList) RefreshDiscoveredPackages();
        }

        private void RefreshDiscoveredPackages()
        {
            _discoveredPackages = HotUpdatePackageInspector.DiscoverPackages(_config);
            if (_discoveredPackages.Count > 0 && _catalogReport == null)
            {
                _selectedPackageIndex = 0;
                InspectSelectedDiscoveredPackage();
            }
        }

        private void InspectSelectedDiscoveredPackage()
        {
            if (_discoveredPackages == null || _discoveredPackages.Count == 0) return;
            var source = _discoveredPackages[Mathf.Clamp(_selectedPackageIndex, 0, _discoveredPackages.Count - 1)];
            try
            {
                _scopeReport = HotUpdatePackageInspector.InspectProjectScope();
                _catalogReport = HotUpdatePackageInspector.InspectCatalogFile(source.CatalogPath, source.DisplayName, _scopeReport);
                _catalogStatusMessage = null;
                _catalogHasError = false;
                ExpandRemoteBundles(_catalogReport);
            }
            catch (Exception ex)
            {
                _catalogStatusMessage = $"解析包失败：{ex.Message}";
                _catalogHasError = true;
            }
        }

        private void SyncGitCacheForPreview(HotUpdateEnvironment environment)
        {
            try
            {
                EditorUtility.DisplayProgressBar("热更预览", "正在从 Git 远端同步线上历史包索引…", 0.5f);
                HotUpdateGitPublisher.RefreshCache(environment);
                RefreshDiscoveredPackages();
                _catalogStatusMessage = $"已同步 Git 远端分支「{environment.gitBranch}」，共发现 {_discoveredPackages.Count} 个可检视的包。";
                _catalogHasError = false;
            }
            catch (Exception ex)
            {
                _catalogStatusMessage = $"同步 Git 远端失败：{ex.Message}";
                _catalogHasError = true;
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        private async void FetchOnlineCatalog(HotUpdateEnvironment environment, string version, BuildTarget target)
        {
            _fetchingOnline = true;
            _catalogStatusMessage = $"正在从线上 CDN 拉取 catalog_{version}.json…";
            _catalogHasError = false;
            Repaint();
            try
            {
                _scopeReport = HotUpdatePackageInspector.InspectProjectScope();
                var report = await HotUpdatePackageInspector.FetchOnlineCatalogAsync(environment, version, target, _scopeReport);
                _catalogReport = report;
                _catalogStatusMessage = $"已成功拉取线上实时 Catalog（{report.InspectedAt:HH:mm:ss}）。";
                _catalogHasError = false;
                ExpandRemoteBundles(_catalogReport);
            }
            catch (Exception ex)
            {
                _catalogStatusMessage = ex.Message;
                _catalogHasError = true;
            }
            finally
            {
                _fetchingOnline = false;
                Repaint();
            }
        }

        private void ExpandRemoteBundles(CatalogInspectionReport report)
        {
            _expandedBundles.Clear();
            if (report == null) return;
            foreach (var b in report.Bundles.Where(x => x.IsRemote))
                _expandedBundles.Add(b.BundleKey);
        }

        private void FixContentGroupRemote()
        {
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null) return;
            HotUpdateSetup.EnsureGroupDelivery(settings, HotUpdateSetup.ContentGroup, remote: true);
            HotUpdateSetup.EnsureGroupDelivery(settings, HotUpdateSetup.HotGroup, remote: true);
            AssetDatabase.SaveAssets();
            RefreshPreviewData(refreshCatalogList: false);
            Debug.Log("[HotUpdate] 已将 HotUpdateContent 与 HotUpdateDll 切换为 Remote 路径（独立分包、关闭 StaticContent）。");
        }

        private void FixRegisterContentAssets()
        {
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            var hotSettings = AssetDatabase.LoadAssetAtPath<HotUpdateSettings>(HotUpdateSettings.AssetPath);
            if (settings == null || hotSettings == null) return;
            HotUpdateSetup.RegisterContent(settings, hotSettings);
            AssetDatabase.SaveAssets();
            RefreshPreviewData(refreshCatalogList: false);
            Debug.Log("[HotUpdate] 已自动补注册 SampleScene、ConfData 及 Assets/HotUpdateAssets/Prefabs 下全部预制体。");
        }

        private static List<string> FilterStrings(string[] source, string keyword)
        {
            if (source == null) return new List<string>();
            if (string.IsNullOrWhiteSpace(keyword)) return source.ToList();
            return source.Where(s => s.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        }

        private static List<ProjectAssetEntryInfo> FilterProjectAssets(List<ProjectAssetEntryInfo> source, string keyword)
        {
            if (source == null) return new List<ProjectAssetEntryInfo>();
            if (string.IsNullOrWhiteSpace(keyword)) return source;
            return source.Where(item =>
                item.Address.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0 ||
                item.AssetPath.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0 ||
                item.GroupName.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0 ||
                item.Labels.Any(l => l.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
        }

        private static void PingAsset(string assetPath)
        {
            var obj = AssetDatabase.LoadMainAssetAtPath(assetPath);
            if (obj != null)
            {
                EditorGUIUtility.PingObject(obj);
                Selection.activeObject = obj;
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
            _tagRemoteStyle = new GUIStyle(EditorStyles.miniButton)
            {
                alignment = TextAnchor.MiddleCenter,
                fontStyle = FontStyle.Bold
            };
            _tagRemoteStyle.normal.textColor = EditorGUIUtility.isProSkin ? new Color(0.45f, 0.9f, 0.55f) : new Color(0.08f, 0.45f, 0.18f);

            _tagLocalStyle = new GUIStyle(EditorStyles.miniButton)
            {
                alignment = TextAnchor.MiddleCenter
            };
            _tagLocalStyle.normal.textColor = EditorGUIUtility.isProSkin ? new Color(0.95f, 0.78f, 0.35f) : new Color(0.55f, 0.35f, 0.05f);
        }
    }
}
