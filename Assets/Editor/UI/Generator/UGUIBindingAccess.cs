using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

internal static class UGUIBindingAccess
{
    internal static event Action<UGUIScriptGeneratorBindings> Changed;

    private static readonly Dictionary<string, UGUIScriptGeneratorBindings> SettingsCache =
        new Dictionary<string, UGUIScriptGeneratorBindings>(StringComparer.Ordinal);
    private static readonly HashSet<UGUIScriptGeneratorBindings> PendingChanges =
        new HashSet<UGUIScriptGeneratorBindings>();
    private static bool notifyQueued;

    private const string SessionKey = "UGUI_BINDING_EDITOR_SESSION";
    private const string TransientPrefix = "UGUI_BINDING_TRANSIENT_";
    private const string TransientRootPrefix = "UGUI_BINDING_ROOT_";

    private static readonly HashSet<string> ReservedMemberNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "name", "tag", "transform", "gameObject", "hideFlags", "enabled", "isActiveAndEnabled",
        "useGUILayout", "runInEditMode", "IsEventsBound", "Bind", "Unbind", "OnBind", "OnUnbind",
        "GetType", "ToString", "Equals", "GetHashCode"
    };

    [Serializable]
    private sealed class TransientRef
    {
        public string globalId;
        public int instanceId;
        public string sessionId;
    }

    private static string SessionId
    {
        get
        {
            string value = SessionState.GetString(SessionKey, "");
            if (!string.IsNullOrEmpty(value)) return value;
            value = Guid.NewGuid().ToString("N");
            SessionState.SetString(SessionKey, value);
            return value;
        }
    }

    internal static string SerializedFieldName(string fieldName)
    {
        if (string.IsNullOrEmpty(fieldName)) return "_";
        return fieldName.StartsWith("_", StringComparison.Ordinal) ? "_ref" + fieldName : "_" + fieldName;
    }

    internal static string BinderClassName(string panelClassName) => panelClassName + "Binder";

    internal static string EventsInterfaceName(string panelClassName) => "I" + panelClassName + "Events";

    internal static bool IsReservedMemberName(string name) => ReservedMemberNames.Contains(name);

    internal static GameObject FindRoot(GameObject target)
    {
        for (var current = target != null ? target.transform : null; current != null; current = current.parent)
        {
            if (current.GetComponent<BasePanel>() != null ||
                current.GetComponent<UIBinderBase>() != null ||
                current.name.EndsWith("Panel", StringComparison.Ordinal))
                return current.gameObject;
        }
        return null;
    }

    internal static UIBinderBase FindBinder(GameObject root) =>
        root != null ? root.GetComponent<UIBinderBase>() : null;

    internal static string PanelClassName(GameObject root)
    {
        if (root == null) return "";
        var panel = root.GetComponent<BasePanel>();
        if (panel != null) return panel.GetType().Name;
        var binder = root.GetComponent<UIBinderBase>();
        if (binder != null)
        {
            string binderName = binder.GetType().Name;
            if (binderName.EndsWith("Binder", StringComparison.Ordinal) && binderName.Length > "Binder".Length)
                return binderName.Substring(0, binderName.Length - "Binder".Length);
        }
        return root.name;
    }

    internal static string PanelNamespace(GameObject root)
    {
        if (root == null) return "Yuki";
        var panel = root.GetComponent<BasePanel>();
        if (panel != null) return panel.GetType().Namespace ?? "";
        var binder = root.GetComponent<UIBinderBase>();
        if (binder != null) return binder.GetType().Namespace ?? "";
        return "Yuki";
    }

    internal static string PanelTypeName(GameObject root)
    {
        if (root == null) return "";
        string ns = PanelNamespace(root);
        string cls = PanelClassName(root);
        return string.IsNullOrEmpty(ns) ? cls : ns + "." + cls;
    }

    internal static string BinderTypeName(GameObject root)
    {
        if (root == null) return "";
        string ns = PanelNamespace(root);
        string cls = BinderClassName(PanelClassName(root));
        return string.IsNullOrEmpty(ns) ? cls : ns + "." + cls;
    }

    internal static string BinderTypeNameFromPanel(string panelTypeName)
    {
        if (string.IsNullOrEmpty(panelTypeName)) return "";
        return panelTypeName + "Binder";
    }

    internal static string GetScriptFolderForRoot(GameObject root)
    {
        if (root == null) return null;
        var panel = root.GetComponent<BasePanel>();
        if (panel != null)
        {
            var script = MonoScript.FromMonoBehaviour(panel);
            string path = script != null ? AssetDatabase.GetAssetPath(script) : null;
            if (!string.IsNullOrEmpty(path))
                return Path.GetDirectoryName(path)?.Replace('\\', '/');
        }
        var binder = root.GetComponent<UIBinderBase>();
        if (binder != null)
        {
            var script = MonoScript.FromMonoBehaviour(binder);
            string path = script != null ? AssetDatabase.GetAssetPath(script) : null;
            if (!string.IsNullOrEmpty(path))
                return Path.GetDirectoryName(path)?.Replace('\\', '/');
        }
        return null;
    }

    internal static UGUIScriptGeneratorBindings SettingsFor(GameObject root)
    {
        if (root == null) return null;
        string name = PanelTypeName(root);
        if (SettingsCache.TryGetValue(name, out var cached) && cached != null) return cached;

        UGUIScriptGeneratorBindings settings = null;
        // 优先 O(1) 同级 Editor 目录直接加载，避免全工程 FindAssets 扫描
        string scriptFolder = GetScriptFolderForRoot(root);
        if (!string.IsNullOrEmpty(scriptFolder))
        {
            string expectedPath = $"{scriptFolder}/Editor/{PanelClassName(root)}.UIBindings.asset";
            var direct = AssetDatabase.LoadAssetAtPath<UGUIScriptGeneratorBindings>(expectedPath);
            if (direct != null && (string.IsNullOrEmpty(direct.panelTypeName) || direct.panelTypeName == name))
                settings = direct;
        }

        if (settings == null)
            settings = UGUIScriptGeneratorContext.FindBindings(name);

        if (settings != null)
            SettingsCache[name] = settings;
        else
            SettingsCache.Remove(name);

        return settings;
    }

    internal static void ClearCache() => SettingsCache.Clear();

    internal static GameObject GameObjectOf(UnityEngine.Object value)
    {
        if (value == null) return null;
        return value is GameObject go ? go : (value as Component)?.gameObject;
    }

    internal static string GetRelativePath(GameObject root, GameObject target)
    {
        if (root == null || target == null) return "";
        if (target == root) return "";
        var stack = new Stack<string>();
        for (var current = target.transform; current != null; current = current.parent)
        {
            if (current == root.transform)
                return string.Join("/", stack);
            stack.Push(current.name);
        }
        return "";
    }

    internal static GameObject FindByRelativePath(GameObject root, string relativePath)
    {
        if (root == null) return null;
        if (string.IsNullOrEmpty(relativePath)) return null;
        var found = root.transform.Find(relativePath);
        return found != null ? found.gameObject : null;
    }

    internal static FieldInfo GetBinderSerializedField(UIBinderBase binder, string fieldName)
    {
        if (binder == null || string.IsNullOrEmpty(fieldName)) return null;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        return binder.GetType().GetField(SerializedFieldName(fieldName), flags)
            ?? binder.GetType().GetField(fieldName, flags);
    }

    internal static FieldInfo GetLegacyPanelField(BasePanel panel, string fieldName)
    {
        if (panel == null || string.IsNullOrEmpty(fieldName)) return null;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        return panel.GetType().GetField(fieldName, flags);
    }

    internal static GameObject ResolveTarget(GameObject root, UGUIScriptGeneratorBindings settings, UGUIScriptGeneratorBindings.Entry entry)
    {
        if (root == null || entry == null) return null;

        var binder = FindBinder(root);
        if (!entry.pendingReference && binder != null)
        {
            var binderField = GetBinderSerializedField(binder, entry.fieldName);
            if (binderField != null)
                return GameObjectOf(binderField.GetValue(binder) as UnityEngine.Object);
        }

        // 待生成 / 待重赋条目：优先查当前会话瞬态缓存
        string panelType = settings != null && !string.IsNullOrEmpty(settings.panelTypeName)
            ? settings.panelTypeName
            : PanelTypeName(root);
        var transient = GetTransientTarget(panelType, entry.key, root);
        if (transient != null) return transient;

        // 未挂载 Binder 时（例如老面板迁移前），兜底从 BasePanel 同名序列化字段读取
        if (binder == null)
        {
            var panel = root.GetComponent<BasePanel>();
            var panelField = GetLegacyPanelField(panel, entry.fieldName);
            if (panelField != null)
            {
                var legacyTarget = GameObjectOf(panelField.GetValue(panel) as UnityEngine.Object);
                if (legacyTarget != null) return legacyTarget;
            }
        }

        if (entry.pendingReference && !string.IsNullOrEmpty(entry.lastHierarchyPath))
        {
            var byPath = FindByRelativePath(root, entry.lastHierarchyPath);
            if (byPath != null && ReferenceOf(byPath, entry.componentType) != null)
                return byPath;
        }

        return null;
    }

    internal static GameObject ResolveTarget(GameObject root, UGUIScriptGeneratorBindings.Entry entry) =>
        ResolveTarget(root, SettingsFor(root), entry);

    internal static List<GameObject> FindReconnectCandidates(GameObject root, UGUIScriptGeneratorBindings.Entry entry)
    {
        var candidates = new List<GameObject>();
        if (root == null || entry == null) return candidates;

        void TryAdd(GameObject go)
        {
            if (go == null || candidates.Contains(go)) return;
            if (ReferenceOf(go, entry.componentType) != null)
                candidates.Add(go);
        }

        // 1) 优先按上次相对路径精确匹配
        if (!string.IsNullOrEmpty(entry.lastHierarchyPath))
            TryAdd(FindByRelativePath(root, entry.lastHierarchyPath));

        // 2) 按上次物体名匹配
        if (!string.IsNullOrEmpty(entry.lastObjectName))
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == entry.lastObjectName)
                    TryAdd(t.gameObject);
            }
        }

        // 3) 兜底：从 fieldName 推导物体名（如 CheckBtn_Button -> CheckBtn）
        if (candidates.Count == 0 && !string.IsNullOrEmpty(entry.fieldName) && !string.IsNullOrEmpty(entry.componentType))
        {
            string suffix = "_" + entry.componentType;
            string guessName = entry.fieldName.EndsWith(suffix, StringComparison.Ordinal)
                ? entry.fieldName.Substring(0, entry.fieldName.Length - suffix.Length)
                : entry.fieldName;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (UGUIScriptGeneratorContext.SanitizeIdentifier(t.name) == guessName)
                    TryAdd(t.gameObject);
            }
        }

        return candidates;
    }

    internal static GameObject ResolveRoot(UGUIScriptGeneratorBindings settings)
    {
        if (settings == null || string.IsNullOrEmpty(settings.panelTypeName)) return null;

        // 1) 优先匹配当前打开的 Prefab Stage
        var stage = PrefabStageUtility.GetCurrentPrefabStage();
        if (stage != null && stage.prefabContentsRoot != null &&
            PanelTypeName(stage.prefabContentsRoot) == settings.panelTypeName)
            return stage.prefabContentsRoot;

        // 2) 检查当前会话缓存的根对象
        var cachedRoot = GetTransientRoot(settings.panelTypeName);
        if (cachedRoot != null && PanelTypeName(cachedRoot) == settings.panelTypeName)
            return cachedRoot;

        // 3) 从已加载场景中的 BasePanel 或 UIBinderBase 唯一匹配
        var candidates = Resources.FindObjectsOfTypeAll<BasePanel>()
            .Where(panel => panel != null && panel.gameObject.scene.IsValid() &&
                            !EditorUtility.IsPersistent(panel.gameObject) &&
                            panel.GetType().FullName == settings.panelTypeName)
            .Select(panel => panel.gameObject)
            .Distinct()
            .Take(2)
            .ToArray();

        if (candidates.Length == 1) return candidates[0];

        if (!string.IsNullOrEmpty(settings.binderTypeName))
        {
            var binderCandidates = Resources.FindObjectsOfTypeAll<UIBinderBase>()
                .Where(binder => binder != null && binder.gameObject.scene.IsValid() &&
                                 !EditorUtility.IsPersistent(binder.gameObject) &&
                                 binder.GetType().FullName == settings.binderTypeName)
                .Select(binder => binder.gameObject)
                .Distinct()
                .Take(2)
                .ToArray();
            if (binderCandidates.Length == 1) return binderCandidates[0];
        }

        return null;
    }

    internal static UnityEngine.Object ReferenceOf(GameObject target, string componentType)
    {
        if (target == null) return null;
        if (componentType == "GameObject") return target;
        if (componentType == "Transform") return target.transform;
        return target.GetComponents<Component>()
            .FirstOrDefault(component => component != null && component.GetType().Name == componentType);
    }

    internal static void CaptureTarget(GameObject root, UGUIScriptGeneratorBindings settings, UGUIScriptGeneratorBindings.Entry entry, GameObject target)
    {
        if (entry == null) return;
        string panelType = settings != null && !string.IsNullOrEmpty(settings.panelTypeName)
            ? settings.panelTypeName
            : PanelTypeName(root);
        SetTransientTarget(panelType, entry.key, target);
        if (target != null && root != null)
        {
            entry.lastHierarchyPath = GetRelativePath(root, target);
            entry.lastObjectName = target.name;
        }
    }

    internal static void CaptureRoot(UGUIScriptGeneratorBindings settings, GameObject root)
    {
        if (settings == null || root == null) return;
        SetTransientRoot(settings.panelTypeName, root);
    }

    internal static void SetReference(GameObject root, UGUIScriptGeneratorBindings settings, UGUIScriptGeneratorBindings.Entry entry, GameObject target)
    {
        if (root == null) throw new InvalidOperationException("没有关联的 UI 面板。");
        if (target != null && FindRoot(target) != root)
            throw new InvalidOperationException("引用必须属于同一个 UI 面板。");

        Undo.RecordObject(settings, "修改 UI 引用");
        CaptureTarget(root, settings, entry, target);
        entry.pendingReference = true;

        var binder = FindBinder(root);
        if (binder != null)
        {
            var serialized = new SerializedObject(binder);
            var property = serialized.FindProperty(SerializedFieldName(entry.fieldName))
                ?? serialized.FindProperty(entry.fieldName);
            if (property != null && property.propertyType == SerializedPropertyType.ObjectReference)
            {
                Undo.RecordObject(binder, "修改 UI 引用");
                property.objectReferenceValue = ReferenceOf(target, entry.componentType);
                serialized.ApplyModifiedProperties();
                EditorUtility.SetDirty(binder);
                PrefabUtility.RecordPrefabInstancePropertyModifications(binder);
                if (root.scene.IsValid()) EditorSceneManager.MarkSceneDirty(root.scene);
                entry.pendingReference = false;
            }
        }

        Save(settings, entry.pendingReference);
    }

    internal static void RenameEntry(GameObject root, UGUIScriptGeneratorBindings settings, UGUIScriptGeneratorBindings.Entry entry, string newFieldName)
    {
        if (settings == null || entry == null) return;
        string sanitized = UGUIScriptGeneratorContext.SanitizeIdentifier(newFieldName);
        if (string.IsNullOrWhiteSpace(newFieldName) || sanitized != newFieldName)
            throw new InvalidOperationException($"字段名 \"{newFieldName}\" 不是有效的 C# 标识符。");
        if (IsReservedMemberName(newFieldName))
            throw new InvalidOperationException($"字段名 \"{newFieldName}\" 与 MonoBehaviour/UIBinderBase 保留成员冲突。");
        if (settings.entries.Any(e => e != entry && e.active && e.fieldName == newFieldName))
            throw new InvalidOperationException($"字段名 \"{newFieldName}\" 已被其他活跃引用占用。");
        if (entry.fieldName == newFieldName) return;

        // 改名前先捕获当前绑定节点，确保编译后由 PendingApplier 无损赋回新字段
        var currentTarget = root != null ? ResolveTarget(root, settings, entry) : null;
        Undo.RecordObject(settings, "重命名 UI 引用字段");
        entry.fieldName = newFieldName;
        entry.pendingReference = true;
        if (currentTarget != null)
            CaptureTarget(root, settings, entry, currentTarget);
        Save(settings, true);
    }

    internal static void Upgrade(UGUIScriptGeneratorBindings settings, GameObject root)
    {
        if (settings == null || root == null) return;
        CaptureRoot(settings, root);
        if (settings.version >= UGUIScriptGeneratorBindings.CurrentVersion) return;

        Undo.RecordObject(settings, "升级 UI 引用配置到 Binder 架构");
        var panel = root.GetComponent<BasePanel>();
        var binder = FindBinder(root);
        bool wasV0 = settings.version == 0;
        if (string.IsNullOrEmpty(settings.binderTypeName))
            settings.binderTypeName = BinderTypeNameFromPanel(settings.panelTypeName);

        foreach (var entry in settings.entries)
        {
            if (wasV0)
                entry.active = panel == null || GetLegacyPanelField(panel, entry.fieldName) != null;

            if (!entry.active) continue;

            GameObject target = null;
            if (binder != null)
            {
                var bf = GetBinderSerializedField(binder, entry.fieldName);
                if (bf != null) target = GameObjectOf(bf.GetValue(binder) as UnityEngine.Object);
            }
            if (target == null && panel != null)
            {
                var pf = GetLegacyPanelField(panel, entry.fieldName);
                if (pf != null) target = GameObjectOf(pf.GetValue(panel) as UnityEngine.Object);
            }

            if (target != null)
                CaptureTarget(root, settings, entry, target);

            if (binder == null || GetBinderSerializedField(binder, entry.fieldName) == null)
            {
                entry.pendingReference = true;
                settings.needsGeneration = true;
            }
        }

        settings.version = UGUIScriptGeneratorBindings.CurrentVersion;
        Save(settings, false);
    }

    internal static void OnReferencesApplied(GameObject root)
    {
        var settings = SettingsFor(root);
        if (settings == null) return;
        CaptureRoot(settings, root);
        var binder = FindBinder(root);
        foreach (var entry in settings.entries.Where(candidate => candidate.active))
        {
            var binderField = GetBinderSerializedField(binder, entry.fieldName);
            entry.pendingReference = binderField == null;
            var target = ResolveTarget(root, settings, entry);
            if (target != null)
                CaptureTarget(root, settings, entry, target);
        }
        Save(settings, false);
    }

    internal static void Save(UGUIScriptGeneratorBindings settings, bool needsGeneration = true)
    {
        if (settings == null) return;
        if (needsGeneration) settings.needsGeneration = true;
        EditorUtility.SetDirty(settings);
        AssetDatabase.SaveAssetIfDirty(settings);
        Notify(settings);
    }

    internal static void Notify(UGUIScriptGeneratorBindings settings)
    {
        if (settings == null) return;
        SettingsCache.Remove(settings.panelTypeName);
        PendingChanges.Add(settings);
        if (notifyQueued) return;
        notifyQueued = true;
        EditorApplication.delayCall += DispatchChanges;
    }

    private static void DispatchChanges()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            EditorApplication.delayCall += DispatchChanges;
            return;
        }
        notifyQueued = false;
        var changes = PendingChanges.ToArray();
        PendingChanges.Clear();
        foreach (var changed in changes)
            if (changed != null) Changed?.Invoke(changed);
        if (!Application.isBatchMode)
        {
            EditorApplication.RepaintHierarchyWindow();
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }
    }

    private static void SetTransientTarget(string panelTypeName, string entryKey, GameObject target)
    {
        if (string.IsNullOrEmpty(panelTypeName) || string.IsNullOrEmpty(entryKey)) return;
        string stateKey = TransientPrefix + panelTypeName + "::" + entryKey;
        if (target == null)
        {
            SessionState.EraseString(stateKey);
            return;
        }
        var data = new TransientRef
        {
            globalId = GlobalObjectId.GetGlobalObjectIdSlow(target).ToString(),
            instanceId = target.GetInstanceID(),
            sessionId = SessionId
        };
        SessionState.SetString(stateKey, JsonUtility.ToJson(data));
    }

    private static GameObject GetTransientTarget(string panelTypeName, string entryKey, GameObject root)
    {
        if (string.IsNullOrEmpty(panelTypeName) || string.IsNullOrEmpty(entryKey)) return null;
        string json = SessionState.GetString(TransientPrefix + panelTypeName + "::" + entryKey, "");
        if (string.IsNullOrEmpty(json)) return null;
        var data = JsonUtility.FromJson<TransientRef>(json);
        if (data == null) return null;

        if (data.sessionId == SessionId && data.instanceId != 0)
        {
            var byId = EditorUtility.InstanceIDToObject(data.instanceId) as GameObject;
            if (byId != null && FindRoot(byId) == root) return byId;
        }
        var byGid = ObjectFromId(data.globalId) as GameObject;
        if (byGid != null && FindRoot(byGid) == root) return byGid;
        return null;
    }

    private static void SetTransientRoot(string panelTypeName, GameObject root)
    {
        if (string.IsNullOrEmpty(panelTypeName) || root == null) return;
        var data = new TransientRef
        {
            globalId = GlobalObjectId.GetGlobalObjectIdSlow(root).ToString(),
            instanceId = root.GetInstanceID(),
            sessionId = SessionId
        };
        SessionState.SetString(TransientRootPrefix + panelTypeName, JsonUtility.ToJson(data));
    }

    private static GameObject GetTransientRoot(string panelTypeName)
    {
        if (string.IsNullOrEmpty(panelTypeName)) return null;
        string json = SessionState.GetString(TransientRootPrefix + panelTypeName, "");
        if (string.IsNullOrEmpty(json)) return null;
        var data = JsonUtility.FromJson<TransientRef>(json);
        if (data == null) return null;

        if (data.sessionId == SessionId && data.instanceId != 0)
        {
            var byId = EditorUtility.InstanceIDToObject(data.instanceId) as GameObject;
            if (byId != null) return byId;
        }
        return ObjectFromId(data.globalId) as GameObject;
    }

    private static UnityEngine.Object ObjectFromId(string id) =>
        !string.IsNullOrEmpty(id) && GlobalObjectId.TryParse(id, out var value)
            ? GlobalObjectId.GlobalObjectIdentifierToObjectSlow(value)
            : null;
}
