using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

internal sealed partial class UGUIScriptGeneratorContext
{
    internal bool GenerateScript()
    {
        try { return GenerateScripts(); }
        catch (Exception exception)
        {
            Debug.LogError($"[UGUI ScriptGen] 生成失败：{exception.Message}");
            return false;
        }
    }

    internal bool GenerateScripts()
    {
        if (rootNode == null)
        {
            Debug.LogError("Please assign a consistent root node (BasePanel or ending with 'Panel').");
            return false;
        }

        string className = UGUIBindingAccess.PanelClassName(rootNode);
        string targetFolderPath = ResolveTargetFolder(className);
        if (string.IsNullOrEmpty(targetFolderPath))
        {
            Debug.LogError("Please provide a valid script output path.");
            return false;
        }

        RestoreBindings();
        var missingElement = uiElements.FirstOrDefault(element => element != null && element.isLocked && element.uiObject == null);
        if (missingElement != null)
            throw new InvalidOperationException(
                $"存在丢失引用的 UI 条目 \"{missingElement.fieldName}\"（原路径：{missingElement.lastHierarchyPath}），请点击“自动重连”、重新指定或移除后再生成。");

        // 刷新新控件字段名
        foreach (var e in uiElements)
            AutoUpdateFieldNameForNew(e);

        // 生成前：精准冲突校验
        var conflict = ValidateConflicts();
        if (conflict != null)
        {
            ShowConflictDialog(conflict);
            return false;
        }

        // 再次确保 root 一致
        foreach (var element in uiElements)
        {
            if (element == null || element.uiObject == null) continue;
            GameObject elementRoot = FindRootNode(element.uiObject);
            if (elementRoot != rootNode)
            {
                Debug.LogError($"UI Element {element.uiObject.name} 不属于面板根节点 {rootNode.name}。");
                return false;
            }
        }

        NameSpaceName = UGUIBindingAccess.PanelNamespace(rootNode);
        if (SanitizeIdentifier(className) != className)
            throw new InvalidOperationException("面板名称必须是有效的 C# 类名。");
        if (!className.EndsWith("Panel", StringComparison.Ordinal) || className == "Panel" || className == "BasePanel")
            throw new InvalidOperationException($"受 UIManager 管理的面板命名必须统一以 \"Panel\" 结尾（规范：XXXPanel），当前为 \"{className}\"。");

        Directory.CreateDirectory(targetFolderPath);

        // 先构造全部目标文件内容，确保无异常再写入磁盘
        var generatedFiles = BuildGeneratedScripts(targetFolderPath, className, uiElements);

        string fullPanelName = string.IsNullOrEmpty(NameSpaceName) ? className : $"{NameSpaceName}.{className}";
        string fullBinderName = string.IsNullOrEmpty(NameSpaceName)
            ? UGUIBindingAccess.BinderClassName(className)
            : $"{NameSpaceName}.{UGUIBindingAccess.BinderClassName(className)}";

        SaveBindings(targetFolderPath, className, fullPanelName, fullBinderName);

        foreach (var pair in generatedFiles)
            WriteScriptIfChanged(pair.Key, pair.Value);

        foreach (var element in uiElements.Where(e => e != null && e.uiObject != null))
            element.isLocked = true;

        // 把待挂载/待赋值信息写入 SessionState，编译完成后自动挂 Binder 并赋引用
        UGUIScriptGeneratorPendingApplier.SetPending(rootNode, fullPanelName, fullBinderName, uiElements);

        bindings.needsGeneration = false;
        UGUIBindingAccess.Save(bindings, false);

        AssetDatabase.Refresh();

        Debug.Log($"[UGUI ScriptGen] Binder 与事件契约已生成：{targetFolderPath}（编译后自动挂载并赋值）");
        return true;
    }

    internal static void WriteScriptIfChanged(string path, string content)
    {
        if (!File.Exists(path) || File.ReadAllText(path) != content)
            File.WriteAllText(path, content);
    }
}
