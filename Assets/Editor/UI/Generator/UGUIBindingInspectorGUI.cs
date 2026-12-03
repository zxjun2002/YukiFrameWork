using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

internal static class UGUIBindingInspectorGUI
{
    private static readonly Dictionary<string, Type> ComponentTypes = new Dictionary<string, Type>();
    private static readonly Dictionary<string, string> RenameDrafts = new Dictionary<string, string>();

    internal static void DrawEntry(UGUIScriptGeneratorBindings settings, GameObject root, UGUIScriptGeneratorBindings.Entry entry)
    {
        string draftKey = (settings != null ? settings.panelTypeName : "") + "::" + entry.key;
        bool isRenaming = RenameDrafts.TryGetValue(draftKey, out string draftName);

        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUILayout.BeginHorizontal();
        GUILayout.Label(entry.componentType, EditorStyles.boldLabel);
        GUILayout.FlexibleSpace();
        if (!isRenaming && GUILayout.Button("改名", EditorStyles.miniButton, GUILayout.Width(42)))
            RenameDrafts[draftKey] = entry.fieldName;
        bool remove = GUILayout.Button("移除引用", EditorStyles.miniButton, GUILayout.Width(66));
        EditorGUILayout.EndHorizontal();

        if (isRenaming)
        {
            EditorGUILayout.BeginHorizontal();
            draftName = EditorGUILayout.TextField("字段", draftName);
            RenameDrafts[draftKey] = draftName;
            if (GUILayout.Button("确定", EditorStyles.miniButton, GUILayout.Width(42)))
            {
                try
                {
                    UGUIBindingAccess.RenameEntry(root, settings, entry, draftName?.Trim());
                    RenameDrafts.Remove(draftKey);
                }
                catch (Exception exception)
                {
                    Debug.LogWarning("[UGUI ScriptGen] " + exception.Message);
                }
            }
            if (GUILayout.Button("取消", EditorStyles.miniButton, GUILayout.Width(42)))
                RenameDrafts.Remove(draftKey);
            EditorGUILayout.EndHorizontal();
        }
        else
        {
            EditorGUILayout.LabelField("属性", entry.fieldName);
        }

        if (root != null)
        {
            var target = UGUIBindingAccess.ResolveTarget(root, settings, entry);
            EditorGUI.BeginChangeCheck();
            var replacement = (GameObject)EditorGUILayout.ObjectField("引用对象", target, typeof(GameObject), !EditorUtility.IsPersistent(root));
            if (EditorGUI.EndChangeCheck())
            {
                if (replacement != null && UGUIBindingAccess.ReferenceOf(replacement, entry.componentType) == null)
                    Debug.LogWarning($"该对象缺少组件 {entry.componentType}。");
                else
                {
                    try { UGUIBindingAccess.SetReference(root, settings, entry, replacement); }
                    catch (Exception exception) { Debug.LogWarning(exception.Message); }
                }
            }

            if (target == null)
                DrawMissingReferenceRepair(settings, root, entry);
        }

        var type = ResolveType(root, settings, entry);
        var descriptors = UGUIScriptGeneratorEvents.GetEvents(type);
        string interfaceName = root != null ? UGUIBindingAccess.EventsInterfaceName(UGUIBindingAccess.PanelClassName(root)) : "IEvents";
        foreach (var descriptor in descriptors)
        {
            var callback = entry.events.FirstOrDefault(e => e.eventName == descriptor.name);
            bool enabled = callback != null && callback.enabled;
            var label = new GUIContent(descriptor.Label,
                callback != null ? $"显式接口回调：{interfaceName}.{callback.methodName}" : "勾选后生成显式接口回调");
            bool newEnabled = EditorGUILayout.ToggleLeft(label, enabled);
            if (newEnabled == enabled) continue;
            Undo.RecordObject(settings, "修改 UI 监听");
            if (callback == null)
            {
                var naming = new UGUIScriptGeneratorContext { bindings = settings };
                var element = new UIElement(entry.fieldName, null) { bindingKey = entry.key };
                callback = naming.CreateEventBinding(element, descriptor.name);
                entry.events.Add(callback);
            }
            callback.enabled = newEnabled;
            UGUIBindingAccess.Save(settings);
        }
        foreach (var missing in entry.events.Where(e => e.enabled && descriptors.All(descriptor => descriptor.name != e.eventName)))
        {
            if (!EditorGUILayout.ToggleLeft(missing.eventName + "（事件不可用）", true))
            {
                Undo.RecordObject(settings, "取消失效 UI 监听");
                missing.enabled = false;
                UGUIBindingAccess.Save(settings);
            }
        }
        EditorGUILayout.EndVertical();

        if (remove)
        {
            RenameDrafts.Remove(draftKey);
            Undo.RecordObject(settings, "移除 UI 引用");
            entry.active = false;
            UGUIBindingAccess.Save(settings);
        }
    }

    internal static void DrawMissingReferenceRepair(UGUIScriptGeneratorBindings settings, GameObject root, UGUIScriptGeneratorBindings.Entry entry)
    {
        string pathHint = !string.IsNullOrEmpty(entry.lastHierarchyPath)
            ? entry.lastHierarchyPath
            : !string.IsNullOrEmpty(entry.lastObjectName) ? entry.lastObjectName : "(未知原路径)";
        EditorGUILayout.HelpBox($"引用丢失！原路径：{pathHint}", MessageType.Error);

        var candidates = UGUIBindingAccess.FindReconnectCandidates(root, entry);
        EditorGUILayout.BeginHorizontal();
        using (new EditorGUI.DisabledScope(candidates.Count == 0))
        {
            string btnLabel = candidates.Count > 1 ? $"自动重连 ({candidates.Count} 候选)" : "自动重连";
            if (GUILayout.Button(btnLabel, EditorStyles.miniButton))
                ShowReconnectOrApply(root, settings, entry, candidates);
        }
        EditorGUILayout.EndHorizontal();
    }

    internal static void ShowReconnectOrApply(GameObject root, UGUIScriptGeneratorBindings settings, UGUIScriptGeneratorBindings.Entry entry, List<GameObject> candidates)
    {
        if (candidates == null || candidates.Count == 0) return;
        if (candidates.Count == 1)
        {
            try { UGUIBindingAccess.SetReference(root, settings, entry, candidates[0]); }
            catch (Exception exception) { Debug.LogWarning(exception.Message); }
            return;
        }

        var menu = new GenericMenu();
        foreach (var candidate in candidates)
        {
            string rel = UGUIBindingAccess.GetRelativePath(root, candidate);
            string label = string.IsNullOrEmpty(rel) ? candidate.name : rel;
            menu.AddItem(new GUIContent(label), false, () =>
            {
                try { UGUIBindingAccess.SetReference(root, settings, entry, candidate); }
                catch (Exception exception) { Debug.LogWarning(exception.Message); }
            });
        }
        menu.ShowAsContext();
    }

    internal static void DrawHistorySection(UGUIScriptGeneratorBindings settings, GameObject root, ref bool expanded)
    {
        if (settings == null) return;
        var inactive = settings.entries.Where(e => !e.active).ToArray();
        if (inactive.Length == 0) return;

        EditorGUILayout.Space(4);
        expanded = EditorGUILayout.Foldout(expanded, $"历史已移除记录 ({inactive.Length})", true);
        if (!expanded) return;

        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        foreach (var entry in inactive)
        {
            EditorGUILayout.BeginHorizontal();
            string pathNote = !string.IsNullOrEmpty(entry.lastHierarchyPath) ? $"  [{entry.lastHierarchyPath}]" : "";
            GUILayout.Label($"{entry.fieldName} ({entry.componentType}){pathNote}", EditorStyles.miniLabel);
            GUILayout.FlexibleSpace();

            if (GUILayout.Button("恢复", EditorStyles.miniButton, GUILayout.Width(46)))
            {
                Undo.RecordObject(settings, "恢复 UI 引用");
                entry.active = true;
                entry.pendingReference = true;
                if (root != null)
                {
                    var candidates = UGUIBindingAccess.FindReconnectCandidates(root, entry);
                    if (candidates.Count == 1)
                        UGUIBindingAccess.CaptureTarget(root, settings, entry, candidates[0]);
                }
                UGUIBindingAccess.Save(settings, true);
            }

            if (GUILayout.Button("彻底删除", EditorStyles.miniButton, GUILayout.Width(64)))
            {
                Undo.RecordObject(settings, "彻底删除历史 UI 引用");
                settings.entries.Remove(entry);
                UGUIBindingAccess.Save(settings, false);
            }
            EditorGUILayout.EndHorizontal();
        }

        if (inactive.Length > 1 && GUILayout.Button("清空全部历史记录", EditorStyles.miniButton))
        {
            Undo.RecordObject(settings, "清空历史 UI 引用记录");
            settings.entries.RemoveAll(e => !e.active);
            UGUIBindingAccess.Save(settings, false);
        }
        EditorGUILayout.EndVertical();
    }

    internal static void DrawLegacyImportButton(GameObject root)
    {
        if (root == null || root.GetComponent<BasePanel>() == null) return;
        var probe = new UGUIScriptGeneratorContext();
        probe.LoadRoot(root);
        var importable = probe.GetImportableLegacyFields();
        if (importable.Count == 0) return;

        if (GUILayout.Button($"从原 BasePanel 导入已有 UI 字段 ({importable.Count})"))
        {
            try
            {
                int count = probe.ImportLegacyPanelFields();
                Debug.Log($"[UGUI ScriptGen] 已导入 {count} 个原 BasePanel UI 字段，请点击“更新生成代码”写入 Binder。");
            }
            catch (Exception exception)
            {
                Debug.LogError("[UGUI ScriptGen] " + exception.Message);
            }
        }
    }

    internal static void DrawAddReference(GameObject root, GameObject target)
    {
        if (root == null || target == null) return;
        string[] types = new UIElement("", target).GetAvailableComponentTypes();
        if (types.Length == 0) return;
        string preference = "UGUI_BINDING_ADD_TYPE_" + target.GetInstanceID();
        string selected = SessionState.GetString(preference, UGUIScriptGeneratorContext.GetDefaultComponentType(target));
        int index = Math.Max(0, Array.IndexOf(types, selected));
        EditorGUILayout.BeginHorizontal();
        int newIndex = EditorGUILayout.Popup(index, types);
        if (newIndex != index) SessionState.SetString(preference, types[newIndex]);
        bool add = GUILayout.Button("添加 UI 引用", GUILayout.Width(95));
        EditorGUILayout.EndHorizontal();
        if (!add) return;
        try
        {
            var context = new UGUIScriptGeneratorContext();
            context.LoadRoot(root);
            context.AddElement(target, types[newIndex]);
            context.SaveConfiguration();
        }
        catch (Exception exception) { Debug.LogError("[UGUI ScriptGen] " + exception.Message); }
    }

    internal static void DrawActions(
        GameObject root,
        UGUIScriptGeneratorBindings settings,
        string generateLabel = "更新生成代码",
        bool showBatchWindowButton = false,
        bool showConfigButton = false)
    {
        if (settings != null && settings.needsGeneration)
            EditorGUILayout.HelpBox("引用或监听已修改，点击“" + generateLabel + "”后生效。", MessageType.Info);

        using (new EditorGUI.DisabledScope(root == null))
        {
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(generateLabel))
                EditorApplication.delayCall += () =>
                {
                    if (root == null) return;
                    var context = new UGUIScriptGeneratorContext();
                    context.LoadRoot(root);
                    context.GenerateScript();
                };
            if (showBatchWindowButton && GUILayout.Button("打开批量窗口"))
                UGUIScriptGenerator.OpenForRoot(root);
            EditorGUILayout.EndHorizontal();
        }

        if (showConfigButton && settings != null && GUILayout.Button("定位配置 Asset", EditorStyles.miniButton))
        {
            EditorGUIUtility.PingObject(settings);
            Selection.activeObject = settings;
        }
    }

    private static Type ResolveType(GameObject root, UGUIScriptGeneratorBindings settings, UGUIScriptGeneratorBindings.Entry entry)
    {
        var reference = UGUIBindingAccess.ReferenceOf(UGUIBindingAccess.ResolveTarget(root, settings, entry), entry.componentType);
        if (reference != null) return reference.GetType();
        if (entry.componentType == "GameObject") return typeof(GameObject);
        if (entry.componentType == "Transform") return typeof(Transform);
        if (ComponentTypes.TryGetValue(entry.componentType, out var cached)) return cached;
        var matches = TypeCache.GetTypesDerivedFrom<Component>().Where(type => type.Name == entry.componentType).Take(2).ToArray();
        var resolved = matches.Length == 1 ? matches[0] : null;
        ComponentTypes[entry.componentType] = resolved;
        return resolved;
    }
}
