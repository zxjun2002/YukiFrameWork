using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

internal sealed partial class UGUIScriptGeneratorContext
{
    internal sealed class LegacyFieldInfo
    {
        public string fieldName;
        public GameObject target;
        public string componentType;
    }

    internal string ResolveTargetFolder(string className)
    {
        if (!string.IsNullOrEmpty(existingScriptFolder))
            return existingScriptFolder.Replace('\\', '/');

        string baseOutput = string.IsNullOrEmpty(scriptOutputPath)
            ? EditorPrefs.GetString("ScriptOutputPath", "Assets/Runtime/App/UIModule/Panel/")
            : scriptOutputPath;
        return Path.Combine(baseOutput, className).Replace('\\', '/');
    }

    internal void LoadRoot(GameObject root)
    {
        rootNode = root;
        uiElements.Clear();
        existingScriptFolder = string.Empty;
        if (root == null) { isRootNodeChecked = false; return; }

        NameSpaceName = UGUIBindingAccess.PanelNamespace(root);
        bindings = UGUIBindingAccess.SettingsFor(root);
        UGUIBindingAccess.Upgrade(bindings, root);

        scriptOutputPath = EditorPrefs.GetString("ScriptOutputPath", "Assets/Runtime/App/UIModule/Panel/");

        string scriptFolder = UGUIBindingAccess.GetScriptFolderForRoot(root);
        if (!string.IsNullOrEmpty(scriptFolder))
        {
            existingScriptFolder = scriptFolder;
        }
        else if (bindings != null)
        {
            string settingsPath = AssetDatabase.GetAssetPath(bindings);
            string editorDir = Path.GetDirectoryName(settingsPath);
            string parentDir = !string.IsNullOrEmpty(editorDir) ? Path.GetDirectoryName(editorDir) : null;
            if (!string.IsNullOrEmpty(parentDir))
                existingScriptFolder = parentDir.Replace('\\', '/');
        }

        // 1) 从 .UIBindings.asset 恢复所有活跃配置项
        if (bindings != null)
        {
            foreach (var entry in bindings.entries.Where(candidate => candidate.active))
            {
                var target = UGUIBindingAccess.ResolveTarget(root, bindings, entry);
                uiElements.Add(new UIElement(entry.fieldName, target)
                {
                    selectedComponentType = entry.componentType,
                    bindingKey = entry.key,
                    lastHierarchyPath = entry.lastHierarchyPath,
                    lastObjectName = entry.lastObjectName,
                    events = entry.events.Select(e => e.Copy()).ToList(),
                    eventsInitialized = true,
                    isLocked = true
                });
            }
        }

        // 2) 补录 Binder 组件上存在但尚未写入配置的序列化 UI 字段
        var binder = UGUIBindingAccess.FindBinder(root);
        if (binder != null)
        {
            foreach (var field in binder.GetType().GetFields(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance))
            {
                if (!field.IsPublic && !field.IsDefined(typeof(SerializeField), true)) continue;
                if (!typeof(Component).IsAssignableFrom(field.FieldType) && field.FieldType != typeof(GameObject)) continue;
                if (typeof(UIBinderBase).IsAssignableFrom(field.FieldType)) continue;

                string logicalName = field.Name.StartsWith("_ref_", StringComparison.Ordinal)
                    ? field.Name.Substring("_ref".Length)
                    : field.Name.StartsWith("_", StringComparison.Ordinal) && field.Name.Length > 1
                        ? field.Name.Substring(1)
                        : field.Name;

                if (uiElements.Any(e => e.fieldName == logicalName)) continue;
                if (bindings != null && bindings.entries.Any(candidate => !candidate.active && candidate.fieldName == logicalName)) continue;

                var target = UGUIBindingAccess.GameObjectOf(field.GetValue(binder) as UnityEngine.Object);
                if (target == null) continue;
                uiElements.Add(new UIElement(logicalName, target)
                {
                    selectedComponentType = field.FieldType.Name,
                    isLocked = true
                });
            }
        }

        RestoreBindings();
        isRootNodeChecked = true;
    }

    internal List<LegacyFieldInfo> GetImportableLegacyFields()
    {
        var result = new List<LegacyFieldInfo>();
        if (rootNode == null) return result;
        var panel = rootNode.GetComponent<BasePanel>();
        if (panel == null) return result;

        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        for (var type = panel.GetType(); type != null && type != typeof(BasePanel) && type != typeof(MonoBehaviour); type = type.BaseType)
        {
            foreach (var field in type.GetFields(flags | BindingFlags.DeclaredOnly))
            {
                if (!field.IsPublic && !field.IsDefined(typeof(SerializeField), true)) continue;
                if (!typeof(Component).IsAssignableFrom(field.FieldType) && field.FieldType != typeof(GameObject)) continue;
                if (typeof(UIBinderBase).IsAssignableFrom(field.FieldType)) continue;

                var value = field.GetValue(panel) as UnityEngine.Object;
                var target = UGUIBindingAccess.GameObjectOf(value);
                if (target == null || UGUIBindingAccess.FindRoot(target) != rootNode) continue;

                string compType = field.FieldType == typeof(GameObject) ? "GameObject" : field.FieldType.Name;
                if (uiElements.Any(e => e != null && e.uiObject == target && e.selectedComponentType == compType))
                    continue;
                if (result.Any(r => r.target == target && r.componentType == compType))
                    continue;

                result.Add(new LegacyFieldInfo
                {
                    fieldName = field.Name,
                    target = target,
                    componentType = compType
                });
            }
        }
        return result;
    }

    internal int ImportLegacyPanelFields()
    {
        var importable = GetImportableLegacyFields();
        if (importable.Count == 0) return 0;

        var usedNames = new HashSet<string>(
            uiElements.Where(e => e != null && !string.IsNullOrEmpty(e.fieldName)).Select(e => e.fieldName),
            StringComparer.Ordinal);
        if (bindings != null)
            usedNames.UnionWith(bindings.entries.Where(e => e.active).Select(e => e.fieldName));

        foreach (var item in importable)
        {
            string baseName = SanitizeIdentifier(item.fieldName);
            if (UGUIBindingAccess.IsReservedMemberName(baseName))
                baseName = $"{baseName}_{item.componentType}";
            string finalName = baseName;
            for (int suffix = 2; usedNames.Contains(finalName) || UGUIBindingAccess.IsReservedMemberName(finalName); suffix++)
                finalName = $"{baseName}_{suffix}";
            usedNames.Add(finalName);

            var element = new UIElement(finalName, item.target)
            {
                selectedComponentType = item.componentType,
                lastHierarchyPath = UGUIBindingAccess.GetRelativePath(rootNode, item.target),
                lastObjectName = item.target.name,
                isLocked = true
            };
            uiElements.Add(element);
        }

        RestoreBindings();
        SaveConfiguration();
        return importable.Count;
    }

    internal UIElement AddElement(GameObject target, string componentType = null)
    {
        componentType = componentType ?? GetDefaultComponentType(target);
        var existing = uiElements.FirstOrDefault(element => element.uiObject == target && element.selectedComponentType == componentType);
        if (existing != null) return existing;
        var elementToAdd = new UIElement("", target) { selectedComponentType = componentType };
        AutoUpdateFieldNameForNew(elementToAdd);
        uiElements.Add(elementToAdd);
        RestoreBindings();
        return elementToAdd;
    }

    internal void SaveConfiguration()
    {
        if (rootNode == null) throw new InvalidOperationException("没有关联的 UI 面板。");
        foreach (var element in uiElements)
        {
            AutoUpdateFieldNameForNew(element);
            InitializeEvents(element);
        }
        var conflict = ValidateConflicts();
        if (conflict != null) throw new InvalidOperationException(conflict.message);

        string className = UGUIBindingAccess.PanelClassName(rootNode);
        string fullPanelName = UGUIBindingAccess.PanelTypeName(rootNode);
        string fullBinderName = UGUIBindingAccess.BinderTypeName(rootNode);
        SaveBindings(ResolveTargetFolder(className), className, fullPanelName, fullBinderName);
    }
}
