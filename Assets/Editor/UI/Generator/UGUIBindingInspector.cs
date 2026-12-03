using System.Linq;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
internal static class UGUIBindingInspector
{
    static UGUIBindingInspector()
    {
        Editor.finishedDefaultHeaderGUI += DrawHeader;
        EditorApplication.projectChanged += UGUIBindingAccess.ClearCache;
        Undo.undoRedoPerformed += OnUndoRedo;
    }

    private static void OnUndoRedo()
    {
        UGUIBindingAccess.ClearCache();
        var root = UGUIBindingAccess.FindRoot(Selection.activeGameObject);
        var settings = Selection.activeObject as UGUIScriptGeneratorBindings ?? UGUIBindingAccess.SettingsFor(root);
        if (settings != null) UGUIBindingAccess.Notify(settings);
    }

    private static void DrawHeader(Editor editor)
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        if (editor.targets.Length != 1 || !(editor.target is GameObject selected) || !selected.scene.IsValid()) return;
        var root = UGUIBindingAccess.FindRoot(selected);
        if (root == null) return;

        var settings = UGUIBindingAccess.SettingsFor(root);
        UGUIBindingAccess.Upgrade(settings, root);

        // 选中面板根节点时：已挂载 Binder 则统一交由下方 Binder Inspector 总控，避免顶部重复绘制
        if (selected == root)
        {
            if (UGUIBindingAccess.FindBinder(root) != null) return;

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("UI 面板接入 / 迁移 Binder", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling))
            {
                if (settings != null)
                {
                    int activeCount = settings.entries.Count(entry => entry.active);
                    EditorGUILayout.LabelField("待绑定引用", activeCount.ToString());
                }
                UGUIBindingInspectorGUI.DrawLegacyImportButton(root);
                UGUIBindingInspectorGUI.DrawActions(root, settings, generateLabel: "生成 Binder", showBatchWindowButton: true, showConfigButton: false);
            }
            EditorGUILayout.EndVertical();
            return;
        }

        // 选中子控件时：只编辑当前这一个控件的引用与事件
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUILayout.LabelField("UI 引用", EditorStyles.boldLabel);
        using (new EditorGUI.DisabledScope(true)) EditorGUILayout.ObjectField("所属面板", root, typeof(GameObject), true);
        using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling))
        {
            if (settings != null)
            {
                foreach (var entry in settings.entries.Where(entry => entry.active && UGUIBindingAccess.ResolveTarget(root, settings, entry) == selected).ToArray())
                    UGUIBindingInspectorGUI.DrawEntry(settings, root, entry);
            }
            UGUIBindingInspectorGUI.DrawAddReference(root, selected);
            UGUIBindingInspectorGUI.DrawActions(root, settings, generateLabel: "更新生成代码", showBatchWindowButton: false, showConfigButton: false);
        }
        EditorGUILayout.EndVertical();
    }
}

[CustomEditor(typeof(UIBinderBase), true)]
internal sealed class UIBinderInspector : Editor
{
    private bool showHistory;
    private bool showRawFields;

    public override void OnInspectorGUI()
    {
        var binder = (UIBinderBase)target;
        var root = binder != null ? binder.gameObject : null;
        var settings = UGUIBindingAccess.SettingsFor(root);
        UGUIBindingAccess.Upgrade(settings, root);

        EditorGUILayout.LabelField("UI Binder（面板总控）", EditorStyles.boldLabel);
        if (settings == null)
        {
            EditorGUILayout.HelpBox("未找到对应的 .UIBindings.asset 配置，以下显示原始序列化字段。", MessageType.Info);
            DrawDefaultInspector();
            if (root != null) UGUIBindingInspectorGUI.DrawActions(root, null, generateLabel: "更新生成代码", showBatchWindowButton: true, showConfigButton: false);
            return;
        }

        var activeEntries = settings.entries.Where(e => e.active).ToArray();
        int missingCount = root != null
            ? activeEntries.Count(entry => UGUIBindingAccess.ResolveTarget(root, settings, entry) == null)
            : 0;
        EditorGUILayout.LabelField("已配置引用", missingCount > 0 ? $"{activeEntries.Length}（缺失 {missingCount}）" : activeEntries.Length.ToString());

        using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling))
        {
            foreach (var entry in activeEntries)
                UGUIBindingInspectorGUI.DrawEntry(settings, root, entry);

            UGUIBindingInspectorGUI.DrawLegacyImportButton(root);
            UGUIBindingInspectorGUI.DrawActions(root, settings, generateLabel: "更新生成代码", showBatchWindowButton: true, showConfigButton: true);
            UGUIBindingInspectorGUI.DrawHistorySection(settings, root, ref showHistory);
        }

        EditorGUILayout.Space(4);
        showRawFields = EditorGUILayout.Foldout(showRawFields, "调试：原始序列化字段", true);
        if (showRawFields)
        {
            using (new EditorGUI.DisabledScope(true))
                DrawDefaultInspector();
        }
    }
}

[CustomEditor(typeof(UGUIScriptGeneratorBindings))]
internal sealed class UGUIBindingsAssetEditor : Editor
{
    public override void OnInspectorGUI()
    {
        var settings = (UGUIScriptGeneratorBindings)target;
        var root = UGUIBindingAccess.ResolveRoot(settings);

        EditorGUILayout.LabelField("UI 引用配置（只读概览）", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("编辑引用与事件请直接选中面板根节点（Binder Inspector）、子控件，或使用批量窗口。", MessageType.Info);

        EditorGUILayout.LabelField("面板类型", settings.panelTypeName);
        if (!string.IsNullOrEmpty(settings.binderTypeName))
            EditorGUILayout.LabelField("Binder 类型", settings.binderTypeName);
        EditorGUILayout.LabelField("配置版本", $"v{settings.version}");

        var activeEntries = settings.entries.Where(e => e.active).ToArray();
        int historyCount = settings.entries.Count - activeEntries.Length;
        EditorGUILayout.LabelField("引用统计", $"活跃 {activeEntries.Length} / 历史移除 {historyCount}");
        if (settings.needsGeneration)
            EditorGUILayout.HelpBox("存在未同步的修改，请选中面板后点击“更新生成代码”。", MessageType.Warning);

        if (activeEntries.Length > 0)
        {
            EditorGUILayout.Space(4);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            foreach (var entry in activeEntries)
            {
                string events = string.Join(", ", entry.events.Where(e => e.enabled).Select(e => e.eventName));
                string eventText = events.Length > 0 ? $"  [监听: {events}]" : "";
                EditorGUILayout.LabelField($"{entry.fieldName} ({entry.componentType}){eventText}", EditorStyles.miniBoldLabel);
                if (!string.IsNullOrEmpty(entry.lastHierarchyPath))
                    EditorGUILayout.LabelField($"    路径: {entry.lastHierarchyPath}", EditorStyles.miniLabel);
            }
            EditorGUILayout.EndVertical();
        }

        EditorGUILayout.Space(4);
        using (new EditorGUI.DisabledScope(root == null))
        {
            if (GUILayout.Button("定位面板对象"))
                UGUIScriptGeneratorContext.SelectAndPing(root);
        }
        if (root == null)
            EditorGUILayout.LabelField("提示：在场景或 Prefab 编辑模式打开对应面板后可快速定位。", EditorStyles.miniLabel);
    }
}
