using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
internal static class UGUIScriptGeneratorPendingApplier
{
    private const string KEY = "UGUI_SCRIPTGEN_PENDING_JSON";

    [Serializable]
    private class PendingItem
    {
        public string fieldName;
        public string targetGid;
        public int targetInstanceId;
        public string relativePath;
    }

    [Serializable]
    private class PendingPayload
    {
        public string rootGid;
        public int rootInstanceId;
        public string panelFullClassName;
        public string binderFullClassName;
        public List<PendingItem> items = new List<PendingItem>();
        public int retry;
    }

    static UGUIScriptGeneratorPendingApplier()
    {
        // 域重载后会执行这里，确保能把生成的 Panel/Binder 脚本挂回去并赋值
        EditorApplication.delayCall += TryApplyPending;
        CompilationPipeline.compilationFinished += _ => EditorApplication.delayCall += TryApplyPending;
    }

    public static void SetPending(GameObject root, string panelFullClassName, string binderFullClassName, List<UIElement> elements)
    {
        if (root == null) return;

        var payload = new PendingPayload
        {
            rootGid = GlobalObjectId.GetGlobalObjectIdSlow(root).ToString(),
            rootInstanceId = root.GetInstanceID(),
            panelFullClassName = panelFullClassName,
            binderFullClassName = binderFullClassName,
            retry = 0
        };

        foreach (var e in elements)
        {
            if (e == null || e.uiObject == null) continue;

            payload.items.Add(new PendingItem
            {
                fieldName = e.fieldName,
                targetGid = GlobalObjectId.GetGlobalObjectIdSlow(e.uiObject).ToString(),
                targetInstanceId = e.uiObject.GetInstanceID(),
                relativePath = UGUIBindingAccess.GetRelativePath(root, e.uiObject)
            });
        }

        SessionState.SetString(KEY, JsonUtility.ToJson(payload));
        EditorApplication.delayCall += TryApplyPending;
    }

    private static void TryApplyPending()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating) { Reschedule(); return; }

        string json = SessionState.GetString(KEY, "");
        if (string.IsNullOrEmpty(json)) return;

        var payload = JsonUtility.FromJson<PendingPayload>(json);
        if (payload == null) { SessionState.EraseString(KEY); return; }

        var rootObj = ResolveRootObject(payload);
        if (rootObj == null)
        {
            Debug.LogWarning("[UGUI ScriptGen] Pending apply failed: root not found.");
            SessionState.EraseString(KEY);
            return;
        }

        var binderType = FindType(payload.binderFullClassName);
        var panelType = FindType(payload.panelFullClassName);

        if (binderType == null || !typeof(UIBinderBase).IsAssignableFrom(binderType))
        {
            if (payload.retry++ < 50)
            {
                SessionState.SetString(KEY, JsonUtility.ToJson(payload));
                Reschedule();
                return;
            }

            Debug.LogWarning($"[UGUI ScriptGen] Pending apply failed: binder type not found: {payload.binderFullClassName}");
            SessionState.EraseString(KEY);
            return;
        }

        try
        {
            // 1) 新建面板时确保 BasePanel 主脚本已挂载
            if (panelType != null && typeof(BasePanel).IsAssignableFrom(panelType) && rootObj.GetComponent(panelType) == null)
            {
                var panelComp = Undo.AddComponent(rootObj, panelType);
                EditorUtility.SetDirty(panelComp);
            }

            // 2) 挂载并赋值独立 Binder 组件
            var binderComp = rootObj.GetComponent(binderType) ?? Undo.AddComponent(rootObj, binderType);
            Undo.RecordObject(binderComp, "Auto Assign UI Binder Elements");

            var serialized = new SerializedObject(binderComp);
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

            foreach (var item in payload.items)
            {
                string backingName = UGUIBindingAccess.SerializedFieldName(item.fieldName);
                var field = binderType.GetField(backingName, flags) ?? binderType.GetField(item.fieldName, flags);
                if (field == null) continue;

                var targetGo = ResolveTargetObject(rootObj, item);
                if (targetGo == null) continue;

                UnityEngine.Object value = null;
                var ft = field.FieldType;
                if (ft == typeof(GameObject)) value = targetGo;
                else if (ft == typeof(Transform)) value = targetGo.transform;
                else if (typeof(Component).IsAssignableFrom(ft))
                    value = targetGo.GetComponent(ft);

                if (value == null) continue;

                var property = serialized.FindProperty(field.Name);
                if (property != null && property.propertyType == SerializedPropertyType.ObjectReference)
                    property.objectReferenceValue = value;
                else
                    field.SetValue(binderComp, value);
            }

            serialized.ApplyModifiedProperties();
            EditorUtility.SetDirty(binderComp);
            PrefabUtility.RecordPrefabInstancePropertyModifications(binderComp);

            if (PrefabUtility.IsPartOfPrefabInstance(rootObj))
                PrefabUtility.ApplyPrefabInstance(rootObj, InteractionMode.AutomatedAction);
            else if (rootObj.scene.IsValid())
                EditorSceneManager.MarkSceneDirty(rootObj.scene);

            UGUIBindingAccess.OnReferencesApplied(rootObj);

            Debug.Log($"[UGUI ScriptGen] Auto-attached & assigned Binder: {payload.binderFullClassName} -> {rootObj.name}");
            SessionState.EraseString(KEY);
        }
        catch (Exception ex)
        {
            Debug.LogError("[UGUI ScriptGen] Pending apply exception:\n" + ex);
            SessionState.EraseString(KEY);
        }
    }

    private static GameObject ResolveRootObject(PendingPayload payload)
    {
        var obj = (ObjectFromGid(payload.rootGid) ?? EditorUtility.InstanceIDToObject(payload.rootInstanceId)) as GameObject;
        if (obj != null) return obj;

        // Prefab Stage 打开时兜底
        var stage = PrefabStageUtility.GetCurrentPrefabStage();
        if (stage != null && stage.prefabContentsRoot != null &&
            UGUIBindingAccess.PanelTypeName(stage.prefabContentsRoot) == payload.panelFullClassName)
            return stage.prefabContentsRoot;

        return null;
    }

    private static GameObject ResolveTargetObject(GameObject rootObj, PendingItem item)
    {
        var target = (ObjectFromGid(item.targetGid) ?? EditorUtility.InstanceIDToObject(item.targetInstanceId)) as GameObject;
        if (target != null && UGUIBindingAccess.FindRoot(target) == rootObj) return target;
        if (!string.IsNullOrEmpty(item.relativePath))
            return UGUIBindingAccess.FindByRelativePath(rootObj, item.relativePath);
        return target;
    }

    private static void Reschedule()
    {
        EditorApplication.delayCall += TryApplyPending;
    }

    private static UnityEngine.Object ObjectFromGid(string gidStr)
    {
        if (string.IsNullOrEmpty(gidStr)) return null;
        if (!GlobalObjectId.TryParse(gidStr, out var gid)) return null;
        return GlobalObjectId.GlobalObjectIdentifierToObjectSlow(gid);
    }

    private static Type FindType(string fullName)
    {
        if (string.IsNullOrEmpty(fullName)) return null;
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            var t = asm.GetType(fullName);
            if (t != null) return t;
        }
        return null;
    }
}
