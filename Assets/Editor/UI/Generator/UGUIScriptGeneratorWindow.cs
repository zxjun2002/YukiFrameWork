using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public class UGUIScriptGenerator : EditorWindow
{
    private enum FilterMode
    {
        All = 0,
        WithEvents = 1,
        Missing = 2
    }

    private static readonly string[] FilterLabels = { "全部", "已监听", "缺失" };

    [SerializeField] private UGUIScriptGeneratorContext context = new UGUIScriptGeneratorContext();
    [SerializeField] private bool followSelection = true;
    [SerializeField] private string searchKeyword = "";
    [SerializeField] private int filterMode;

    private Vector2 sidebarScroll;
    private Vector2 listScroll;
    private bool showHistory;
    private bool isDraggingValid;
    private int dragValidCount;
    private readonly Dictionary<string, string> renameDrafts = new Dictionary<string, string>();
    private readonly List<GameObject> discoveredRoots = new List<GameObject>();
    private double lastDiscoveryTime;

    private GUIStyle _sectionHeaderStyle;
    private GUIStyle _sidebarItemStyle;
    private GUIStyle _sidebarItemSelectedStyle;
    private GUIStyle _badgeTitleStyle;
    private GUIStyle _dropBoxStyle;
    private GUIStyle _primaryButtonStyle;
    private GUIStyle _tagOkStyle;
    private GUIStyle _tagPendingStyle;
    private GUIStyle _tagErrorStyle;
    private GUIStyle _tagEventStyle;

    public List<UIElement> uiElements => context.uiElements;
    public string scriptOutputPath { get => context.scriptOutputPath; set => context.scriptOutputPath = value; }
    public static string NameSpaceName => "Yuki";
    private GameObject rootNode => context.rootNode;
    private bool isRootNodeChecked { get => context.isRootNodeChecked; set => context.isRootNodeChecked = value; }

    [MenuItem("Tool/UGUI Script Generator")]
    public static void ShowWindow()
    {
        var window = GetWindow<UGUIScriptGenerator>("UI Binder Generator");
        window.minSize = new Vector2(820f, 520f);
    }

    internal static void OpenForRoot(GameObject root)
    {
        var window = GetWindow<UGUIScriptGenerator>("UI Binder Generator");
        window.minSize = new Vector2(820f, 520f);
        window.SelectRoot(root);
    }

    private void OnEnable()
    {
        UGUIBindingAccess.Changed += OnConfigurationChanged;
        Selection.selectionChanged += OnSelectionChanged;
        EditorApplication.hierarchyChanged += OnHierarchyChanged;
        RefreshDiscoveredRoots();
        if (rootNode == null) TryAutoSelectInitialRoot();
    }

    private void OnDisable()
    {
        UGUIBindingAccess.Changed -= OnConfigurationChanged;
        Selection.selectionChanged -= OnSelectionChanged;
        EditorApplication.hierarchyChanged -= OnHierarchyChanged;
    }

    private void OnHierarchyChanged()
    {
        RefreshDiscoveredRoots();
        if (rootNode == null) TryAutoSelectInitialRoot();
        Repaint();
    }

    private void OnSelectionChanged()
    {
        if (!followSelection) return;
        var selected = Selection.activeGameObject;
        if (selected == null || !selected.scene.IsValid()) return;
        var foundRoot = UGUIBindingAccess.FindRoot(selected);
        if (foundRoot != null && foundRoot != rootNode)
            SelectRoot(foundRoot);
    }

    private void OnConfigurationChanged(UGUIScriptGeneratorBindings settings)
    {
        if (context.rootNode == null || UGUIBindingAccess.PanelTypeName(context.rootNode) != settings.panelTypeName) return;
        context.LoadRoot(context.rootNode);
        Repaint();
    }

    private void SelectRoot(GameObject root)
    {
        renameDrafts.Clear();
        context.LoadRoot(root);
        Repaint();
    }

    private void TryAutoSelectInitialRoot()
    {
        var selectedRoot = Selection.activeGameObject != null && Selection.activeGameObject.scene.IsValid()
            ? UGUIBindingAccess.FindRoot(Selection.activeGameObject)
            : null;
        if (selectedRoot != null) { SelectRoot(selectedRoot); return; }
        if (discoveredRoots.Count > 0) SelectRoot(discoveredRoots[0]);
    }

    private void RefreshDiscoveredRoots()
    {
        lastDiscoveryTime = EditorApplication.timeSinceStartup;
        discoveredRoots.Clear();
        var seen = new HashSet<GameObject>();

        void TryAdd(GameObject go)
        {
            if (go == null || !go.scene.IsValid() || EditorUtility.IsPersistent(go)) return;
            if (seen.Add(go)) discoveredRoots.Add(go);
        }

        var stage = PrefabStageUtility.GetCurrentPrefabStage();
        if (stage != null && stage.prefabContentsRoot != null)
        {
            var stageRoot = stage.prefabContentsRoot;
            if (stageRoot.GetComponent<BasePanel>() != null ||
                stageRoot.GetComponent<UIBinderBase>() != null ||
                stageRoot.name.EndsWith("Panel", StringComparison.Ordinal))
                TryAdd(stageRoot);
        }

        foreach (var panel in Resources.FindObjectsOfTypeAll<BasePanel>())
            if (panel != null) TryAdd(panel.gameObject);

        foreach (var binder in Resources.FindObjectsOfTypeAll<UIBinderBase>())
            if (binder != null) TryAdd(binder.gameObject);

        if (rootNode != null) TryAdd(rootNode);
    }

    private void PersistConfiguration()
    {
        if (!context.isRootNodeChecked || context.rootNode == null) return;
        try { context.SaveConfiguration(); }
        catch (Exception exception) { Debug.LogWarning("[UGUI ScriptGen] " + exception.Message); }
    }

    private void OnGUI()
    {
        EnsureStyles();
        if (EditorApplication.timeSinceStartup - lastDiscoveryTime > 1.5) RefreshDiscoveredRoots();

        // 全局拖拽处理（在控件消费事件之前）
        if (HandleDragAndDrop()) return;

        bool busy = EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode;

        using (new EditorGUILayout.HorizontalScope(GUILayout.ExpandHeight(true)))
        {
            DrawSidebar();
            DrawVerticalDivider();
            using (new EditorGUILayout.VerticalScope(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true)))
            {
                using (new EditorGUI.DisabledScope(busy))
                {
                    DrawWorkspace(out bool canGenerate, out string statusSummary, out bool hasBlockingError);
                    DrawHorizontalDivider();
                    DrawFooterBar(canGenerate && !busy, statusSummary, hasBlockingError);
                }
            }
        }

        if (isDraggingValid)
            DrawDragOverlay();
    }

    private void DrawSidebar()
    {
        Rect sidebarRect = EditorGUILayout.BeginVertical(GUILayout.Width(200f), GUILayout.ExpandHeight(true));
        Color bg = EditorGUIUtility.isProSkin ? new Color(0.18f, 0.18f, 0.18f) : new Color(0.84f, 0.84f, 0.84f);
        EditorGUI.DrawRect(sidebarRect, bg);

        EditorGUILayout.Space(8f);
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Space(10f);
            EditorGUILayout.LabelField("当前场景 / Prefab 面板", EditorStyles.miniBoldLabel);
            if (GUILayout.Button("刷新", EditorStyles.miniButton, GUILayout.Width(38f)))
                RefreshDiscoveredRoots();
            GUILayout.Space(6f);
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Space(10f);
            followSelection = EditorGUILayout.ToggleLeft("自动跟随 Hierarchy 选中", followSelection, EditorStyles.miniLabel);
        }

        EditorGUILayout.Space(4f);
        sidebarScroll = EditorGUILayout.BeginScrollView(sidebarScroll, GUILayout.ExpandHeight(true));
        if (discoveredRoots.Count == 0)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(10f);
                EditorGUILayout.HelpBox("未发现已打开的面板。\n可打开 Panel Prefab 或将 UI 控件直接拖入右侧窗口。", MessageType.None);
                GUILayout.Space(10f);
            }
        }
        else
        {
            foreach (var candidate in discoveredRoots)
            {
                if (candidate == null) continue;
                DrawSidebarPanelItem(candidate);
            }
        }
        EditorGUILayout.EndScrollView();

        // 底部状态摘要卡片（对齐打包窗口风格）
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Space(6f);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                if (rootNode == null)
                {
                    EditorGUILayout.LabelField("当前面板", EditorStyles.miniBoldLabel);
                    EditorGUILayout.LabelField("未选中", _badgeTitleStyle);
                    EditorGUILayout.LabelField("请从上方选择或拖入控件", EditorStyles.miniLabel);
                }
                else
                {
                    string cls = UGUIBindingAccess.PanelClassName(rootNode);
                    bool hasBinder = UGUIBindingAccess.FindBinder(rootNode) != null;
                    int total = uiElements.Count(e => e != null);
                    int missing = uiElements.Count(e => e != null && e.isLocked && e.uiObject == null);
                    int eventCount = uiElements.Where(e => e != null).Sum(e => e.events.Count(ev => ev.enabled));
                    bool needsGen = context.bindings != null && context.bindings.needsGeneration;

                    EditorGUILayout.LabelField("当前面板", EditorStyles.miniBoldLabel);
                    EditorGUILayout.LabelField(cls, _badgeTitleStyle);
                    EditorGUILayout.LabelField($"Binder：{(hasBinder ? "已挂载" : "待首次生成")}", EditorStyles.miniLabel);
                    EditorGUILayout.LabelField($"引用：{total}   监听：{eventCount}", EditorStyles.miniLabel);
                    if (missing > 0)
                        EditorGUILayout.LabelField($"缺失引用：{missing} 个", _tagErrorStyle);
                    else if (needsGen)
                        EditorGUILayout.LabelField("状态：有未生成修改", _tagPendingStyle);
                    else
                        EditorGUILayout.LabelField("状态：已同步", _tagOkStyle);
                }
            }
            GUILayout.Space(6f);
        }
        EditorGUILayout.Space(6f);
        EditorGUILayout.EndVertical();
    }

    private void DrawSidebarPanelItem(GameObject candidate)
    {
        bool selected = candidate == rootNode;
        string name = UGUIBindingAccess.PanelClassName(candidate);
        bool hasBinder = UGUIBindingAccess.FindBinder(candidate) != null;
        var settings = UGUIBindingAccess.SettingsFor(candidate);
        bool needsGen = settings != null && settings.needsGeneration;

        Texture icon = EditorGUIUtility.FindTexture(hasBinder ? "d_Prefab Icon" : "d_GameObject Icon")
            ?? EditorGUIUtility.FindTexture("Prefab Icon");
        string suffix = needsGen ? " ●" : "";
        var content = new GUIContent(" " + name + suffix, icon, UGUIBindingAccess.PanelTypeName(candidate));
        var style = selected ? _sidebarItemSelectedStyle : _sidebarItemStyle;

        Rect rect = GUILayoutUtility.GetRect(content, style, GUILayout.Height(28f), GUILayout.ExpandWidth(true));
        if (selected)
        {
            Color accent = EditorGUIUtility.isProSkin ? new Color(0.24f, 0.42f, 0.65f, 0.9f) : new Color(0.24f, 0.49f, 0.91f, 0.85f);
            EditorGUI.DrawRect(rect, accent);
        }
        if (GUI.Button(rect, content, style))
        {
            SelectRoot(candidate);
            EditorGUIUtility.PingObject(candidate);
        }
    }

    private void DrawWorkspace(out bool canGenerate, out string statusSummary, out bool hasBlockingError)
    {
        canGenerate = false;
        hasBlockingError = false;
        statusSummary = "请选择面板或将 UI 控件拖入窗口";

        if (rootNode == null)
        {
            DrawEmptyWorkspace();
            return;
        }

        string cls = UGUIBindingAccess.PanelClassName(rootNode);
        bool nameValid = cls.EndsWith("Panel", StringComparison.Ordinal) && cls != "Panel" && cls != "BasePanel";

        // 顶部固定面板信息与工具栏
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Space(14f);
            using (new EditorGUILayout.VerticalScope())
            {
                EditorGUILayout.Space(10f);
                DrawPanelInfoHeader(cls, nameValid);
                EditorGUILayout.Space(8f);
                DrawListToolbar();
                EditorGUILayout.Space(4f);
            }
            GUILayout.Space(14f);
        }

        DrawHorizontalDivider();

        // 中部可滚动引用列表
        bool hasError = !nameValid;
        int missingCount = 0;
        int duplicateCount = 0;
        var elementsToRemove = new List<int>();

        listScroll = EditorGUILayout.BeginScrollView(listScroll, GUILayout.ExpandHeight(true));
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Space(14f);
            using (new EditorGUILayout.VerticalScope())
            {
                EditorGUILayout.Space(6f);

                if (uiElements.Count == 0)
                {
                    DrawInlineDropZone(150f, "暂无 UI 引用\n将 Hierarchy 中的控件（支持多选批量）拖入窗口任意位置\n或点击上方“导入原 BasePanel 字段” / “+ 添加行”");
                }
                else
                {
                    int visibleRow = 0;
                    for (int i = 0; i < uiElements.Count; i++)
                    {
                        var element = uiElements[i];
                        if (element == null) continue;

                        bool isMissing = element.uiObject == null && element.isLocked;
                        bool isDup = context.IsDuplicateSameObjSameType(element);
                        if (isMissing) { missingCount++; hasError = true; }
                        if (isDup) { duplicateCount++; hasError = true; }

                        if (!PassesFilter(element)) continue;

                        DrawElementRow(i, visibleRow++, element, isMissing, isDup, elementsToRemove);
                    }

                    if (visibleRow == 0)
                        EditorGUILayout.HelpBox("当前筛选条件下没有匹配的 UI 引用。", MessageType.Info);

                    EditorGUILayout.Space(6f);
                    DrawInlineDropZone(44f, "将更多 UI 控件拖入窗口任意位置即可批量添加");
                }

                // 历史已移除项折叠区
                if (context.bindings != null)
                {
                    UGUIBindingInspectorGUI.DrawHistorySection(context.bindings, rootNode, ref showHistory);
                }

                EditorGUILayout.Space(10f);
            }
            GUILayout.Space(14f);
        }
        EditorGUILayout.EndScrollView();

        if (elementsToRemove.Count > 0)
        {
            foreach (int index in elementsToRemove.OrderByDescending(i => i))
                uiElements.RemoveAt(index);
            context.CheckRootNodeConsistency();
            PersistConfiguration();
        }

        hasBlockingError = hasError;
        canGenerate = isRootNodeChecked && !hasError;

        if (!nameValid)
            statusSummary = $"命名不规范：面板必须以 Panel 结尾（当前：{cls}）";
        else if (missingCount > 0)
            statusSummary = $"存在 {missingCount} 个丢失引用，请点击“自动重连”或移除后再生成";
        else if (duplicateCount > 0)
            statusSummary = $"存在 {duplicateCount} 条同物体同类型重复引用";
        else
        {
            int activeCount = uiElements.Count(e => e != null && e.uiObject != null);
            int eventCount = uiElements.Where(e => e != null && e.uiObject != null).Sum(e => e.events.Count(ev => ev.enabled));
            statusSummary = $"就绪：{activeCount} 个引用，{eventCount} 个监听事件 → {context.ResolveTargetFolder(cls)}";
        }
    }

    private void DrawEmptyWorkspace()
    {
        GUILayout.FlexibleSpace();
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Space(40f);
            DrawInlineDropZone(180f, "拖入任意 UI 控件即可自动识别所属面板\n\n• 支持从 Hierarchy / Prefab 编辑模式批量多选拖入\n• 自动推荐组件类型与命名规范检查\n• 或直接从左侧栏点击已有面板开始编辑");
            GUILayout.Space(40f);
        }
        GUILayout.FlexibleSpace();
    }

    private void DrawPanelInfoHeader(string cls, bool nameValid)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUILayout.LabelField($"面板：{cls}", _sectionHeaderStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("选中根节点", EditorStyles.miniButton, GUILayout.Width(76f)))
                UGUIScriptGeneratorContext.SelectAndPing(rootNode);
            if (context.bindings != null && GUILayout.Button("定位配置", EditorStyles.miniButton, GUILayout.Width(64f)))
            {
                EditorGUIUtility.PingObject(context.bindings);
                Selection.activeObject = context.bindings;
            }
        }

        Rect line = GUILayoutUtility.GetRect(1f, 1f, GUILayout.ExpandWidth(true));
        Color lineColor = EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, 0.14f) : new Color(0f, 0f, 0f, 0.18f);
        EditorGUI.DrawRect(line, lineColor);
        EditorGUILayout.Space(5f);

        if (!nameValid)
            EditorGUILayout.HelpBox($"面板名称 \"{cls}\" 不符合命名规范：受 UIManager 管理的面板必须统一以 \"Panel\" 结尾（XXXPanel）。", MessageType.Error);

        if (!string.IsNullOrEmpty(context.existingScriptFolder))
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("脚本目录", GUILayout.Width(62f));
                EditorGUILayout.SelectableLabel(context.existingScriptFolder, EditorStyles.textField, GUILayout.Height(EditorGUIUtility.singleLineHeight));
            }
        }
        else
        {
            string previousPath = EditorPrefs.GetString("ScriptOutputPath", "Assets/Runtime/App/UIModule/Panel/");
            if (string.IsNullOrEmpty(scriptOutputPath)) scriptOutputPath = previousPath;

            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("输出目录", GUILayout.Width(62f));
                scriptOutputPath = EditorGUILayout.TextField(scriptOutputPath);
                if (GUILayout.Button("选择…", GUILayout.Width(58f)))
                {
                    string path = EditorUtility.OpenFolderPanel("选择脚本输出目录", scriptOutputPath, "");
                    if (!string.IsNullOrEmpty(path) && path.StartsWith(Application.dataPath, StringComparison.OrdinalIgnoreCase))
                    {
                        scriptOutputPath = "Assets" + path.Substring(Application.dataPath.Length);
                        EditorPrefs.SetString("ScriptOutputPath", scriptOutputPath);
                    }
                }
            }
        }
    }

    private void DrawListToolbar()
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            searchKeyword = EditorGUILayout.TextField(searchKeyword, EditorStyles.toolbarSearchField, GUILayout.MinWidth(140f));
            if (!string.IsNullOrEmpty(searchKeyword) && GUILayout.Button("×", EditorStyles.toolbarButton, GUILayout.Width(20f)))
            {
                searchKeyword = "";
                GUI.FocusControl(null);
            }

            GUILayout.Space(6f);
            filterMode = GUILayout.Toolbar(filterMode, FilterLabels, EditorStyles.miniButton, GUILayout.Width(174f));

            GUILayout.FlexibleSpace();

            if (rootNode.GetComponent<BasePanel>() != null)
            {
                var importable = context.GetImportableLegacyFields();
                if (importable.Count > 0 && GUILayout.Button($"导入原 BasePanel 字段 ({importable.Count})", EditorStyles.miniButton))
                {
                    try
                    {
                        int imported = context.ImportLegacyPanelFields();
                        Debug.Log($"[UGUI ScriptGen] 已导入 {imported} 个原 BasePanel UI 字段。");
                        Repaint();
                    }
                    catch (Exception exception)
                    {
                        Debug.LogError("[UGUI ScriptGen] " + exception.Message);
                    }
                }
            }

            if (GUILayout.Button("+ 添加行", EditorStyles.miniButton, GUILayout.Width(64f)))
            {
                uiElements.Add(new UIElement("", null) { isLocked = false });
                isRootNodeChecked = false;
            }
        }
    }

    private bool PassesFilter(UIElement element)
    {
        switch ((FilterMode)filterMode)
        {
            case FilterMode.WithEvents:
                if (!element.events.Any(e => e.enabled)) return false;
                break;
            case FilterMode.Missing:
                if (!(element.uiObject == null && element.isLocked)) return false;
                break;
        }

        if (string.IsNullOrWhiteSpace(searchKeyword)) return true;
        return (element.fieldName != null && element.fieldName.IndexOf(searchKeyword, StringComparison.OrdinalIgnoreCase) >= 0)
            || (element.selectedComponentType != null && element.selectedComponentType.IndexOf(searchKeyword, StringComparison.OrdinalIgnoreCase) >= 0)
            || (element.uiObject != null && element.uiObject.name.IndexOf(searchKeyword, StringComparison.OrdinalIgnoreCase) >= 0)
            || (element.lastHierarchyPath != null && element.lastHierarchyPath.IndexOf(searchKeyword, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    private void DrawElementRow(int index, int visibleRow, UIElement element, bool isMissing, bool isDup, List<int> elementsToRemove)
    {
        string draftKey = !string.IsNullOrEmpty(element.bindingKey) ? element.bindingKey : "row_" + index;
        bool isRenaming = renameDrafts.TryGetValue(draftKey, out string draftName);

        Rect rowRect = EditorGUILayout.BeginVertical();
        Color zebra = visibleRow % 2 == 0
            ? (EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, 0.03f) : new Color(0f, 0f, 0f, 0.03f))
            : Color.clear;
        if (isMissing || isDup)
            zebra = new Color(0.85f, 0.22f, 0.22f, 0.12f);
        if (zebra.a > 0f) EditorGUI.DrawRect(rowRect, zebra);

        GUILayout.Space(3f);
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Space(4f);

            // 状态 Tag
            if (isMissing)
                GUILayout.Label("缺失", _tagErrorStyle, GUILayout.Width(34f));
            else if (!element.isLocked)
                GUILayout.Label("新增", _tagPendingStyle, GUILayout.Width(34f));
            else
                GUILayout.Label("已绑", _tagOkStyle, GUILayout.Width(34f));

            // 引用物体
            var newUiObject = (GameObject)EditorGUILayout.ObjectField(element.uiObject, typeof(GameObject), true, GUILayout.Width(145f));
            if (newUiObject != element.uiObject)
            {
                element.uiObject = newUiObject;
                if (element.uiObject != null)
                {
                    if (string.IsNullOrEmpty(element.selectedComponentType))
                        element.selectedComponentType = UGUIScriptGeneratorContext.GetDefaultComponentType(element.uiObject);
                    context.AutoUpdateFieldNameForNew(element);
                    context.CheckRootNodeConsistency();
                    PersistConfiguration();
                }
            }

            if (element.uiObject != null)
            {
                string[] availableTypes = element.GetAvailableComponentTypes();
                int currentIndex = Array.IndexOf(availableTypes, element.selectedComponentType);
                if (currentIndex == -1) currentIndex = 0;

                using (new EditorGUI.DisabledScope(element.isLocked))
                {
                    int newIndex = EditorGUILayout.Popup(currentIndex, availableTypes, GUILayout.Width(125f));
                    if (!element.isLocked && newIndex != currentIndex)
                    {
                        if (uiElements.Any(e => e != null && e != element && e.uiObject == element.uiObject && e.selectedComponentType == availableTypes[newIndex]))
                        {
                            EditorUtility.DisplayDialog("重复的 UI 元素", $"物体 “{element.uiObject.name}” 的类型 “{availableTypes[newIndex]}” 已经存在！", "确定");
                        }
                        else
                        {
                            element.UpdateSelectedComponentType(availableTypes[newIndex]);
                            context.AutoUpdateFieldNameForNew(element);
                            PersistConfiguration();
                        }
                    }
                }

                // 属性名与行内改名
                if (isRenaming)
                {
                    draftName = EditorGUILayout.TextField(draftName, GUILayout.MinWidth(140f), GUILayout.ExpandWidth(true));
                    renameDrafts[draftKey] = draftName;
                    if (GUILayout.Button("确定", EditorStyles.miniButton, GUILayout.Width(38f)))
                        ApplyRename(element, draftKey, draftName);
                    if (GUILayout.Button("取消", EditorStyles.miniButton, GUILayout.Width(38f)))
                        renameDrafts.Remove(draftKey);
                }
                else
                {
                    GUILayout.Label(new GUIContent(element.fieldName, $"路径：{element.lastHierarchyPath}"), EditorStyles.label, GUILayout.MinWidth(140f), GUILayout.ExpandWidth(true));
                    if (GUILayout.Button("改名", EditorStyles.miniButton, GUILayout.Width(38f)))
                        renameDrafts[draftKey] = element.fieldName;
                }

                DrawEventSelector(element);
            }
            else if (isMissing)
            {
                GUILayout.Label($"{element.fieldName} ({element.selectedComponentType})", EditorStyles.boldLabel, GUILayout.ExpandWidth(true));
                var tempEntry = new UGUIScriptGeneratorBindings.Entry
                {
                    key = element.bindingKey,
                    fieldName = element.fieldName,
                    componentType = element.selectedComponentType,
                    lastHierarchyPath = element.lastHierarchyPath,
                    lastObjectName = element.lastObjectName
                };
                var candidates = UGUIBindingAccess.FindReconnectCandidates(rootNode, tempEntry);
                using (new EditorGUI.DisabledScope(candidates.Count == 0))
                {
                    string reconnectLabel = candidates.Count > 1 ? $"自动重连({candidates.Count})" : "自动重连";
                    if (GUILayout.Button(reconnectLabel, EditorStyles.miniButton, GUILayout.Width(86f)))
                        ReconnectElement(element, candidates);
                }
            }
            else
            {
                GUILayout.Label("请拖入一个 UI 对象", EditorStyles.miniLabel, GUILayout.ExpandWidth(true));
            }

            if (GUILayout.Button("×", EditorStyles.miniButton, GUILayout.Width(22f)))
                elementsToRemove.Add(index);

            GUILayout.Space(4f);
        }

        if (isMissing)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(42f);
                string pathHint = !string.IsNullOrEmpty(element.lastHierarchyPath) ? element.lastHierarchyPath : element.lastObjectName;
                EditorGUILayout.LabelField($"原路径：{pathHint}", _tagErrorStyle);
            }
        }

        if (isDup)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(42f);
                EditorGUILayout.LabelField($"重复：同一物体“{element.uiObject?.name}”已绑定“{element.selectedComponentType}”", _tagErrorStyle);
            }
        }

        GUILayout.Space(3f);
        EditorGUILayout.EndVertical();
    }

    private void DrawFooterBar(bool canGenerate, string statusSummary, bool hasBlockingError)
    {
        Rect footerRect = EditorGUILayout.BeginHorizontal(GUILayout.Height(44f));
        Color bg = EditorGUIUtility.isProSkin ? new Color(0.2f, 0.2f, 0.2f) : new Color(0.86f, 0.86f, 0.86f);
        EditorGUI.DrawRect(footerRect, bg);

        GUILayout.Space(14f);
        using (new EditorGUILayout.VerticalScope())
        {
            GUILayout.FlexibleSpace();
            EditorGUILayout.LabelField(statusSummary, hasBlockingError ? _tagErrorStyle : EditorStyles.miniLabel);
            GUILayout.FlexibleSpace();
        }

        GUILayout.FlexibleSpace();

        using (new EditorGUILayout.VerticalScope())
        {
            GUILayout.FlexibleSpace();
            using (new EditorGUI.DisabledScope(!canGenerate))
            {
                Color prevBg = GUI.backgroundColor;
                if (canGenerate)
                    GUI.backgroundColor = EditorGUIUtility.isProSkin ? new Color(0.28f, 0.56f, 0.92f) : new Color(0.32f, 0.6f, 0.95f);
                if (GUILayout.Button("生成 / 更新 Binder 与事件契约", _primaryButtonStyle, GUILayout.Width(210f), GUILayout.Height(30f)))
                    context.GenerateScript();
                GUI.backgroundColor = prevBg;
            }
            GUILayout.FlexibleSpace();
        }
        GUILayout.Space(14f);
        EditorGUILayout.EndHorizontal();
    }

    private void DrawEventSelector(UIElement element)
    {
        context.InitializeEvents(element);
        var available = UGUIScriptGeneratorEvents.GetEvents(UGUIScriptGeneratorContext.GetSelectedComponentTypeFromObject(element));
        var selectedEvents = element.events.Where(e => e.enabled).ToList();
        if (available.Count == 0 && selectedEvents.Count == 0)
        {
            GUILayout.Space(154f);
            return;
        }

        string summary = selectedEvents.Count == 0 ? "不监听" : string.Join(", ", selectedEvents.Select(e => e.eventName));
        var content = new GUIContent(summary, $"稳定 Key: {element.bindingKey}\n勾选后加入显式事件接口，取消勾选仅移除绑定。");
        var style = selectedEvents.Count > 0 ? _tagEventStyle : EditorStyles.popup;
        if (!GUILayout.Button(content, style, GUILayout.Width(150f))) return;

        var menu = new GenericMenu();
        menu.AddItem(new GUIContent("不监听"), selectedEvents.Count == 0, () =>
        {
            element.events.ForEach(e => e.enabled = false);
            PersistConfiguration();
            Repaint();
        });
        menu.AddSeparator("");
        foreach (var descriptor in available)
        {
            var selected = element.events.FirstOrDefault(e => e.eventName == descriptor.name);
            menu.AddItem(new GUIContent(descriptor.Label), selected != null && selected.enabled, () =>
            {
                if (selected != null) selected.enabled = !selected.enabled;
                else element.events.Add(context.CreateEventBinding(element, descriptor.name));
                PersistConfiguration();
                Repaint();
            });
        }
        foreach (var missing in selectedEvents.Where(e => available.All(descriptor => descriptor.name != e.eventName)))
            menu.AddItem(new GUIContent(missing.eventName + " (已失效，点击取消)"), true, () =>
            {
                missing.enabled = false;
                PersistConfiguration();
                Repaint();
            });
        menu.ShowAsContext();
    }

    private void DrawInlineDropZone(float height, string text)
    {
        Rect rect = GUILayoutUtility.GetRect(1f, height, GUILayout.ExpandWidth(true));
        Color bg = EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, 0.03f) : new Color(0f, 0f, 0f, 0.04f);
        EditorGUI.DrawRect(rect, bg);
        GUI.Box(rect, text, _dropBoxStyle);
    }

    private void DrawDragOverlay()
    {
        Rect full = new Rect(0f, 0f, position.width, position.height);
        EditorGUI.DrawRect(full, new Color(0.2f, 0.48f, 0.85f, 0.18f));
        Color border = new Color(0.35f, 0.7f, 1f, 0.9f);
        EditorGUI.DrawRect(new Rect(0f, 0f, position.width, 3f), border);
        EditorGUI.DrawRect(new Rect(0f, position.height - 3f, position.width, 3f), border);
        EditorGUI.DrawRect(new Rect(0f, 0f, 3f, position.height), border);
        EditorGUI.DrawRect(new Rect(position.width - 3f, 0f, 3f, position.height), border);
        GUI.Label(full, $"松开鼠标以添加 {dragValidCount} 个 UI 对象", _dropBoxStyle);
    }

    private bool HandleDragAndDrop()
    {
        Event evt = Event.current;
        if (evt.type == EventType.DragExited)
        {
            if (isDraggingValid) { isDraggingValid = false; Repaint(); }
            return false;
        }
        if (evt.type != EventType.DragUpdated && evt.type != EventType.DragPerform) return false;
        if (!new Rect(Vector2.zero, position.size).Contains(evt.mousePosition)) return false;

        var draggedObjects = DragAndDrop.objectReferences
            .Where(obj => obj is GameObject || obj is Component).ToArray();
        DragAndDrop.visualMode = draggedObjects.Length > 0 ? DragAndDropVisualMode.Copy : DragAndDropVisualMode.Rejected;
        isDraggingValid = draggedObjects.Length > 0;
        dragValidCount = draggedObjects.Length;

        if (evt.type == EventType.DragPerform && draggedObjects.Length > 0)
        {
            isDraggingValid = false;
            DragAndDrop.AcceptDrag();

            // 如果当前未选面板，先按第一个拖入对象自动定位并加载所属面板
            if (rootNode == null)
            {
                var firstObj = draggedObjects[0];
                var firstGo = firstObj is Component c ? c.gameObject : (GameObject)firstObj;
                var detectedRoot = UGUIBindingAccess.FindRoot(firstGo);
                if (detectedRoot != null)
                {
                    context.LoadRoot(detectedRoot);
                    RefreshDiscoveredRoots();
                }
            }

            bool added = false;
            foreach (var obj in draggedObjects)
            {
                var component = obj as Component;
                var go = component != null ? component.gameObject : (GameObject)obj;
                // 若直接拖入面板根节点本身且仅拖了这一个，视为切换面板而非把根节点加进列表
                if (draggedObjects.Length == 1 && component == null &&
                    (go.GetComponent<BasePanel>() != null || go.GetComponent<UIBinderBase>() != null || go.name.EndsWith("Panel", StringComparison.Ordinal)) &&
                    UGUIBindingAccess.FindRoot(go) == go)
                {
                    SelectRoot(go);
                    RefreshDiscoveredRoots();
                    evt.Use();
                    return true;
                }

                string componentType = component != null ? component.GetType().Name : UGUIScriptGeneratorContext.GetDefaultComponentType(go);
                if (uiElements.Any(element => element != null && element.uiObject == go && element.selectedComponentType == componentType))
                    continue;

                var elementToAdd = new UIElement("", go) { selectedComponentType = componentType };
                context.AutoUpdateFieldNameForNew(elementToAdd);
                uiElements.Add(elementToAdd);
                added = true;
            }
            if (added)
            {
                context.CheckRootNodeConsistency();
                PersistConfiguration();
            }
            Repaint();
        }
        else
        {
            Repaint();
        }

        evt.Use();
        return true;
    }

    private void ApplyRename(UIElement element, string draftKey, string draftName)
    {
        string trimmed = draftName?.Trim();
        if (string.IsNullOrEmpty(trimmed) || UGUIScriptGeneratorContext.SanitizeIdentifier(trimmed) != trimmed)
        {
            Debug.LogWarning($"[UGUI ScriptGen] 字段名 \"{trimmed}\" 不是有效的 C# 标识符。");
            return;
        }
        if (UGUIBindingAccess.IsReservedMemberName(trimmed))
        {
            Debug.LogWarning($"[UGUI ScriptGen] 字段名 \"{trimmed}\" 与保留成员冲突。");
            return;
        }
        if (uiElements.Any(e => e != null && e != element && e.fieldName == trimmed))
        {
            Debug.LogWarning($"[UGUI ScriptGen] 字段名 \"{trimmed}\" 已存在。");
            return;
        }
        element.fieldName = trimmed;
        renameDrafts.Remove(draftKey);
        PersistConfiguration();
    }

    private void ReconnectElement(UIElement element, List<GameObject> candidates)
    {
        if (candidates.Count == 0) return;
        if (candidates.Count == 1)
        {
            element.uiObject = candidates[0];
            element.lastHierarchyPath = UGUIBindingAccess.GetRelativePath(rootNode, candidates[0]);
            element.lastObjectName = candidates[0].name;
            PersistConfiguration();
            Repaint();
            return;
        }

        var menu = new GenericMenu();
        foreach (var candidate in candidates)
        {
            string rel = UGUIBindingAccess.GetRelativePath(rootNode, candidate);
            menu.AddItem(new GUIContent(string.IsNullOrEmpty(rel) ? candidate.name : rel), false, () =>
            {
                element.uiObject = candidate;
                element.lastHierarchyPath = UGUIBindingAccess.GetRelativePath(rootNode, candidate);
                element.lastObjectName = candidate.name;
                PersistConfiguration();
                Repaint();
            });
        }
        menu.ShowAsContext();
    }

    private static void DrawVerticalDivider()
    {
        Rect rect = GUILayoutUtility.GetRect(1f, 1f, GUILayout.Width(1f), GUILayout.ExpandHeight(true));
        Color color = EditorGUIUtility.isProSkin ? new Color(0.1f, 0.1f, 0.1f) : new Color(0.65f, 0.65f, 0.65f);
        EditorGUI.DrawRect(rect, color);
    }

    private static void DrawHorizontalDivider()
    {
        Rect rect = GUILayoutUtility.GetRect(1f, 1f, GUILayout.Height(1f), GUILayout.ExpandWidth(true));
        Color color = EditorGUIUtility.isProSkin ? new Color(0.1f, 0.1f, 0.1f) : new Color(0.65f, 0.65f, 0.65f);
        EditorGUI.DrawRect(rect, color);
    }

    private void EnsureStyles()
    {
        if (_sectionHeaderStyle != null) return;

        _sectionHeaderStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 13 };
        _sidebarItemStyle = new GUIStyle(EditorStyles.label)
        {
            alignment = TextAnchor.MiddleLeft,
            padding = new RectOffset(10, 8, 4, 4),
            fontSize = 12
        };
        _sidebarItemSelectedStyle = new GUIStyle(_sidebarItemStyle) { fontStyle = FontStyle.Bold };
        _sidebarItemSelectedStyle.normal.textColor = Color.white;
        _badgeTitleStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 13 };

        _dropBoxStyle = new GUIStyle(EditorStyles.helpBox)
        {
            alignment = TextAnchor.MiddleCenter,
            wordWrap = true,
            fontSize = 12
        };

        _primaryButtonStyle = new GUIStyle(GUI.skin.button)
        {
            fontSize = 12,
            fontStyle = FontStyle.Bold
        };

        _tagOkStyle = new GUIStyle(EditorStyles.miniLabel) { fontStyle = FontStyle.Bold };
        _tagOkStyle.normal.textColor = EditorGUIUtility.isProSkin ? new Color(0.45f, 0.9f, 0.55f) : new Color(0.08f, 0.45f, 0.18f);

        _tagPendingStyle = new GUIStyle(EditorStyles.miniLabel) { fontStyle = FontStyle.Bold };
        _tagPendingStyle.normal.textColor = EditorGUIUtility.isProSkin ? new Color(0.95f, 0.78f, 0.35f) : new Color(0.6f, 0.38f, 0.04f);

        _tagErrorStyle = new GUIStyle(EditorStyles.miniLabel) { fontStyle = FontStyle.Bold };
        _tagErrorStyle.normal.textColor = EditorGUIUtility.isProSkin ? new Color(1f, 0.45f, 0.45f) : new Color(0.75f, 0.12f, 0.12f);

        _tagEventStyle = new GUIStyle(EditorStyles.popup) { fontStyle = FontStyle.Bold };
        _tagEventStyle.normal.textColor = EditorGUIUtility.isProSkin ? new Color(0.45f, 0.9f, 0.55f) : new Color(0.08f, 0.45f, 0.18f);
    }
}
