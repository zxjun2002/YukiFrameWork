using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Yuki.Guide;

[CustomEditor(typeof(TutorialManager))]
internal sealed class TutorialManagerEditor : Editor
{
    private const string SelectedTutorialKey = "Yuki.TutorialManager.SelectedTutorial";
    private GuideDefinition _selectedTutorial;

    private void OnEnable()
    {
        string guid = SessionState.GetString(SelectedTutorialKey, string.Empty);
        if (!string.IsNullOrEmpty(guid))
            _selectedTutorial = AssetDatabase.LoadAssetAtPath<GuideDefinition>(AssetDatabase.GUIDToAssetPath(guid));
    }

    public override bool RequiresConstantRepaint() => Application.isPlaying;

    public override void OnInspectorGUI()
    {
        var manager = (TutorialManager)target;
        if (manager.CurrentTutorial)
        {
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.ObjectField("当前教程", manager.CurrentTutorial, typeof(GuideDefinition), false);
        }
        else
        {
            EditorGUILayout.LabelField("当前教程", manager.CurrentTutorialAddress ?? "空闲");
        }

        EditorGUILayout.Space();
        var selected = (GuideDefinition)EditorGUILayout.ObjectField(
            "配置教程", _selectedTutorial, typeof(GuideDefinition), false);
        if (selected != _selectedTutorial)
        {
            _selectedTutorial = selected;
            SessionState.SetString(SelectedTutorialKey,
                selected ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(selected)) : string.Empty);
        }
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
                var condition = entry.objectReferenceValue as ScriptableObject;
                EditorGUILayout.LabelField(condition ? ConditionLabel(condition) : "条件资源缺失");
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
        foreach (var condition in FindConditionAssets())
        {
            var label = new GUIContent(ConditionLabel(condition));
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
            menu.AddDisabledItem(new GUIContent("请先创建实现 ICondition 的条件资源"));
        menu.DropDown(button);
    }

    internal static ScriptableObject[] FindConditionAssets() =>
        TypeCache.GetTypesDerivedFrom<ICondition>()
            .Where(type => !type.IsAbstract && typeof(ScriptableObject).IsAssignableFrom(type))
            .SelectMany(type => AssetDatabase.FindAssets($"t:{type.Name}"))
            .Distinct()
            .Select(guid => AssetDatabase.LoadAssetAtPath<ScriptableObject>(AssetDatabase.GUIDToAssetPath(guid)))
            .Where(asset => asset && asset is ICondition &&
                            (asset is not TutorialCondition keyed || !string.IsNullOrWhiteSpace(keyed.Key)))
            .OrderBy(ConditionLabel, StringComparer.Ordinal)
            .ToArray();

    private static string ConditionLabel(ScriptableObject asset) =>
        asset is TutorialCondition keyed ? $"{keyed.name} ({keyed.Key})" : asset.name;
}
