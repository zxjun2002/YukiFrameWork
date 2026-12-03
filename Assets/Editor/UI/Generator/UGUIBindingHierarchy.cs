using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
internal static class UGUIBindingHierarchy
{
    private static readonly Dictionary<int, string> Badges = new Dictionary<int, string>();
    private static bool dirty = true;

    static UGUIBindingHierarchy()
    {
        EditorApplication.hierarchyWindowItemOnGUI += Draw;
        EditorApplication.hierarchyChanged += Invalidate;
        EditorApplication.projectChanged += Invalidate;
        Undo.undoRedoPerformed += Invalidate;
        UGUIBindingAccess.Changed += _ => Invalidate();
    }

    private static void Invalidate()
    {
        dirty = true;
        if (!Application.isBatchMode) EditorApplication.RepaintHierarchyWindow();
    }

    private static void Refresh()
    {
        dirty = false;
        Badges.Clear();
        var roots = new HashSet<GameObject>();

        var stage = PrefabStageUtility.GetCurrentPrefabStage();
        if (stage != null && stage.prefabContentsRoot != null &&
            (stage.prefabContentsRoot.GetComponent<BasePanel>() != null ||
             stage.prefabContentsRoot.GetComponent<UIBinderBase>() != null ||
             stage.prefabContentsRoot.name.EndsWith("Panel")))
        {
            roots.Add(stage.prefabContentsRoot);
        }

        foreach (var panel in Resources.FindObjectsOfTypeAll<BasePanel>())
            if (panel != null && panel.gameObject.scene.IsValid() && !EditorUtility.IsPersistent(panel.gameObject))
                roots.Add(panel.gameObject);

        foreach (var binder in Resources.FindObjectsOfTypeAll<UIBinderBase>())
            if (binder != null && binder.gameObject.scene.IsValid() && !EditorUtility.IsPersistent(binder.gameObject))
                roots.Add(binder.gameObject);

        foreach (var root in roots)
        {
            var settings = UGUIBindingAccess.SettingsFor(root);
            if (settings == null) continue;
            foreach (var entry in settings.entries.Where(entry => entry.active))
            {
                var target = UGUIBindingAccess.ResolveTarget(root, settings, entry);
                if (target == null) continue;
                string events = string.Join(", ", entry.events.Where(e => e.enabled).Select(e => e.eventName));
                string tooltip = $"{entry.fieldName} ({entry.componentType})" +
                    (events.Length > 0 ? "\n监听：" + events : "\n仅引用");
                if (Badges.TryGetValue(target.GetInstanceID(), out var previous)) tooltip = previous + "\n" + tooltip;
                Badges[target.GetInstanceID()] = tooltip;
            }
        }
    }

    private static void Draw(int instanceId, Rect row)
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        if (Event.current.type != EventType.Repaint && Event.current.type != EventType.MouseDown) return;
        if (dirty) Refresh();
        if (!Badges.TryGetValue(instanceId, out var tooltip)) return;
        var badge = new Rect(row.xMax - 30, row.y, 28, row.height);
        var previousColor = GUI.contentColor;
        GUI.contentColor = new Color(0.4f, 0.8f, 1f);
        GUI.Label(badge, new GUIContent("UI", tooltip + "\n选中对象后可在 Inspector 顶部直接编辑。"), EditorStyles.miniBoldLabel);
        GUI.contentColor = previousColor;
        if (Event.current.type == EventType.MouseDown && Event.current.button == 0 && badge.Contains(Event.current.mousePosition))
        {
            Selection.activeObject = EditorUtility.InstanceIDToObject(instanceId);
            Event.current.Use();
        }
    }
}
