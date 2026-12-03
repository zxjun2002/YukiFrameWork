using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

internal sealed partial class UGUIScriptGeneratorContext
{
    internal static UGUIScriptGeneratorBindings FindBindings(string panelTypeName)
    {
        if (string.IsNullOrEmpty(panelTypeName)) return null;
        string binderTypeName = UGUIBindingAccess.BinderTypeNameFromPanel(panelTypeName);
        foreach (string guid in AssetDatabase.FindAssets("t:UGUIScriptGeneratorBindings"))
        {
            var candidate = AssetDatabase.LoadAssetAtPath<UGUIScriptGeneratorBindings>(AssetDatabase.GUIDToAssetPath(guid));
            if (candidate == null) continue;
            if (candidate.panelTypeName == panelTypeName ||
                (!string.IsNullOrEmpty(candidate.binderTypeName) && candidate.binderTypeName == binderTypeName))
                return candidate;
        }
        return null;
    }

    internal void RestoreBindings()
    {
        if (rootNode == null) return;
        string fullName = UGUIBindingAccess.PanelTypeName(rootNode);
        if (bindings == null || bindings.panelTypeName != fullName)
            bindings = UGUIBindingAccess.SettingsFor(rootNode) ?? FindBindings(fullName);

        var binder = UGUIBindingAccess.FindBinder(rootNode);
        var panel = rootNode.GetComponent<BasePanel>();

        foreach (var element in uiElements)
        {
            if (element == null) continue;
            if (element.uiObject != null)
            {
                element.lastHierarchyPath = UGUIBindingAccess.GetRelativePath(rootNode, element.uiObject);
                element.lastObjectName = element.uiObject.name;
            }
            if (element.uiObject == null) continue;

            if (element.eventsInitialized)
            {
                // 配置中的方法名是权威映射；域重载后窗口可能还保留修改前的名称。
                var savedEntry = bindings?.entries.FirstOrDefault(candidate => candidate.key == element.bindingKey);
                if (savedEntry != null)
                {
                    foreach (var callback in element.events)
                    {
                        var savedEvent = savedEntry.events.FirstOrDefault(candidate => candidate.eventName == callback.eventName);
                        if (savedEvent != null) callback.methodName = savedEvent.methodName;
                    }
                }
                continue;
            }

            string relPath = element.lastHierarchyPath;
            var entry = bindings?.entries
                .OrderByDescending(candidate => candidate.active)
                .FirstOrDefault(candidate =>
                    candidate.componentType == element.selectedComponentType &&
                    ((!string.IsNullOrEmpty(element.bindingKey) && candidate.key == element.bindingKey) ||
                     (element.isLocked && candidate.fieldName == element.fieldName) ||
                     IsBoundToElement(binder, panel, candidate.fieldName, element) ||
                     (!string.IsNullOrEmpty(relPath) && candidate.lastHierarchyPath == relPath && candidate.lastObjectName == element.uiObject.name)));

            if (entry != null)
            {
                element.bindingKey = entry.key;
                element.fieldName = entry.fieldName;
                element.events = entry.events.Select(e => e.Copy()).ToList();
                element.eventsInitialized = true;
                element.isLocked = true;
            }
            InitializeEvents(element);
        }
    }

    internal static bool IsBoundToElement(UIBinderBase binder, BasePanel panel, string fieldName, UIElement element)
    {
        if (element == null || element.uiObject == null || string.IsNullOrEmpty(fieldName)) return false;

        if (binder != null)
        {
            var bf = UGUIBindingAccess.GetBinderSerializedField(binder, fieldName);
            if (bf != null)
            {
                var value = bf.GetValue(binder);
                if (MatchesElement(value, element)) return true;
            }
        }

        if (panel != null)
        {
            var pf = UGUIBindingAccess.GetLegacyPanelField(panel, fieldName);
            if (pf != null)
            {
                var value = pf.GetValue(panel);
                if (MatchesElement(value, element)) return true;
            }
        }

        return false;
    }

    private static bool MatchesElement(object value, UIElement element)
    {
        if (value is UnityEngine.Object unityObj && unityObj == null) return false;
        if (value is GameObject go) return go == element.uiObject && element.selectedComponentType == "GameObject";
        if (value is Component component)
            return component.gameObject == element.uiObject && component.GetType().Name == element.selectedComponentType;
        return false;
    }

    internal void SaveBindings(string targetFolderPath, string className, string fullPanelClassName, string fullBinderClassName)
    {
        if (bindings == null)
        {
            string editorPath = Path.Combine(targetFolderPath, "Editor").Replace('\\', '/');
            Directory.CreateDirectory(editorPath);
            AssetDatabase.Refresh();
            bindings = ScriptableObject.CreateInstance<UGUIScriptGeneratorBindings>();
            AssetDatabase.CreateAsset(bindings, $"{editorPath}/{className}.UIBindings.asset");
        }

        Undo.RecordObject(bindings, "保存 UI 引用配置");
        bindings.panelTypeName = fullPanelClassName;
        bindings.binderTypeName = fullBinderClassName;
        bindings.version = UGUIScriptGeneratorBindings.CurrentVersion;
        UGUIBindingAccess.CaptureRoot(bindings, rootNode);

        foreach (var entry in bindings.entries) entry.active = false;

        var binder = UGUIBindingAccess.FindBinder(rootNode);
        foreach (var element in uiElements.Where(e => e != null && (e.uiObject != null || (e.isLocked && !string.IsNullOrEmpty(e.bindingKey)))))
        {
            if (string.IsNullOrEmpty(element.bindingKey))
                element.bindingKey = Guid.NewGuid().ToString("N");

            var entry = bindings.entries.FirstOrDefault(candidate => candidate.key == element.bindingKey);
            if (entry == null)
            {
                entry = new UGUIScriptGeneratorBindings.Entry { key = element.bindingKey };
                bindings.entries.Add(entry);
            }

            entry.fieldName = element.fieldName;
            entry.componentType = element.selectedComponentType;
            entry.active = true;

            if (element.uiObject != null)
            {
                UGUIBindingAccess.CaptureTarget(rootNode, bindings, entry, element.uiObject);
            }
            else
            {
                if (!string.IsNullOrEmpty(element.lastHierarchyPath)) entry.lastHierarchyPath = element.lastHierarchyPath;
                if (!string.IsNullOrEmpty(element.lastObjectName)) entry.lastObjectName = element.lastObjectName;
            }

            var binderField = UGUIBindingAccess.GetBinderSerializedField(binder, element.fieldName);
            entry.pendingReference = binder == null || binderField == null ||
                UGUIBindingAccess.GameObjectOf(binderField.GetValue(binder) as UnityEngine.Object) != element.uiObject;
            entry.events = element.events.Select(e => e.Copy()).ToList();
        }

        UGUIBindingAccess.Save(bindings);
    }
}
