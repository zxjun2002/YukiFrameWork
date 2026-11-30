using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Yuki.Guide;

[CustomEditor(typeof(TutorialManager))]
internal sealed class TutorialManagerEditor : Editor
{
    private GuideDefinition _selectedTutorial;

    public override bool RequiresConstantRepaint() => Application.isPlaying;

    public override void OnInspectorGUI()
    {
        var manager = (TutorialManager)target;
        using (new EditorGUI.DisabledScope(true))
        {
            EditorGUILayout.ObjectField("当前教程", manager.CurrentTutorial, typeof(GuideDefinition), false);
            if (!string.IsNullOrEmpty(manager.CurrentAddress))
                EditorGUILayout.TextField("当前地址", manager.CurrentAddress);
            EditorGUILayout.TextField("当前步骤", manager.CurrentStep ?? string.Empty);
            EditorGUILayout.Toggle("可跳过", manager.CanSkip);
            EditorGUILayout.TextField("上次教程", manager.LastTutorial ?? string.Empty);
            EditorGUILayout.TextField("上次结果", manager.LastResult?.ToString() ?? string.Empty);
            if (!string.IsNullOrEmpty(manager.LastFailedCondition))
                EditorGUILayout.TextField("失败条件", manager.LastFailedCondition);
        }

        EditorGUILayout.Space();
        _selectedTutorial = (GuideDefinition)EditorGUILayout.ObjectField(
            "配置教程", _selectedTutorial, typeof(GuideDefinition), false);
        if (manager.CurrentTutorial && GUILayout.Button("配置当前教程"))
            _selectedTutorial = manager.CurrentTutorial;
        if (!_selectedTutorial) return;

        using (new EditorGUI.DisabledScope(manager.CurrentTutorial == _selectedTutorial))
        {
            var definition = new SerializedObject(_selectedTutorial);
            TutorialDefinitionEditor.DrawConditionLists(definition);
            definition.ApplyModifiedProperties();
        }
    }
}

[CustomEditor(typeof(GuideDefinition))]
internal sealed class TutorialDefinitionEditor : Editor
{
    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        DrawPropertiesExcluding(serializedObject, "m_Script", "beforeConditions", "runtimeConditions");
        DrawConditionLists(serializedObject);
        serializedObject.ApplyModifiedProperties();
    }

    internal static void DrawConditionLists(SerializedObject definition)
    {
        DrawConditionList(definition.FindProperty("beforeConditions"), "运行前条件");
        DrawConditionList(definition.FindProperty("runtimeConditions"), "运行时条件");
    }

    private static void DrawConditionList(SerializedProperty conditions, string label)
    {
        EditorGUILayout.Space();
        EditorGUILayout.LabelField(label, EditorStyles.boldLabel);
        for (int i = 0; i < conditions.arraySize; i++)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                var entry = conditions.GetArrayElementAtIndex(i);
                var condition = entry.objectReferenceValue as TutorialCondition;
                EditorGUILayout.LabelField(condition ? $"{condition.name} ({condition.Key})" : "条件资源缺失");
                if (!GUILayout.Button("移除", GUILayout.Width(54))) continue;
                entry.objectReferenceValue = null;
                conditions.DeleteArrayElementAtIndex(i);
                break;
            }
        }

        var button = EditorGUILayout.GetControlRect();
        if (EditorGUI.DropdownButton(button, new GUIContent("＋ 添加条件"), FocusType.Keyboard))
            ShowConditions(conditions, button);
    }

    private static void ShowConditions(SerializedProperty conditions, Rect button)
    {
        var menu = new GenericMenu();
        var owner = (GuideDefinition)conditions.serializedObject.targetObject;
        var propertyPath = conditions.propertyPath;
        var existing = Enumerable.Range(0, conditions.arraySize)
            .Select(i => conditions.GetArrayElementAtIndex(i).objectReferenceValue)
            .ToHashSet();
        var available = AssetDatabase.FindAssets("t:TutorialCondition")
            .Select(guid => AssetDatabase.LoadAssetAtPath<TutorialCondition>(AssetDatabase.GUIDToAssetPath(guid)))
            .Where(condition => condition && !string.IsNullOrWhiteSpace(condition.Key))
            .OrderBy(condition => condition.name, StringComparer.Ordinal);
        foreach (var condition in available)
        {
            var label = new GUIContent($"{condition.name} ({condition.Key})");
            if (existing.Contains(condition))
                menu.AddDisabledItem(label);
            else
                menu.AddItem(label, false, () =>
                {
                    if (!owner || !condition) return;
                    var definition = new SerializedObject(owner);
                    var list = definition.FindProperty(propertyPath);
                    int index = list.arraySize;
                    list.InsertArrayElementAtIndex(index);
                    list.GetArrayElementAtIndex(index).objectReferenceValue = condition;
                    definition.ApplyModifiedProperties();
                });
        }
        if (menu.GetItemCount() == 0)
            menu.AddDisabledItem(new GUIContent("请先创建 Tutorial Condition 资源并填写条件键"));
        menu.DropDown(button);
    }
}
