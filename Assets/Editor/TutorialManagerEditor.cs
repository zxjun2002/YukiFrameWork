using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using Yuki.Guide;

[CustomEditor(typeof(TutorialManager))]
internal sealed class TutorialManagerEditor : Editor
{
    private const string SelectedTutorialKey = "Yuki.TutorialManager.SelectedTutorial";

    private SerializedProperty _skipAfterSeconds;
    private GuideDefinition _selectedTutorial;
    private SerializedObject _selectedDefinition;
    private ConditionListDrawer _beforeDrawer;
    private ConditionListDrawer _runtimeDrawer;

    private void OnEnable()
    {
        _skipAfterSeconds = serializedObject.FindProperty("skipAfterSeconds");
        string guid = SessionState.GetString(SelectedTutorialKey, string.Empty);
        if (!string.IsNullOrEmpty(guid))
            SetSelectedTutorial(AssetDatabase.LoadAssetAtPath<GuideDefinition>(AssetDatabase.GUIDToAssetPath(guid)));
    }

    private void OnDisable()
    {
        ClearSelectedTutorial();
    }

    public override bool RequiresConstantRepaint() => Application.isPlaying;

    public override void OnInspectorGUI()
    {
        var manager = (TutorialManager)target;

        serializedObject.Update();
        EditorGUILayout.PropertyField(_skipAfterSeconds, new GUIContent("卡住可跳过时长 (秒)"));
        serializedObject.ApplyModifiedProperties();

        EditorGUILayout.Space();
        if (manager.CurrentTutorial)
        {
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.ObjectField("当前教程", manager.CurrentTutorial, typeof(GuideDefinition), false);
        }
        else
        {
            EditorGUILayout.LabelField("当前教程", manager.CurrentTutorialAddress ?? "空闲");
        }

        if (Application.isPlaying)
        {
            EditorGUILayout.LabelField("引导面板", manager.IsReady ? "已就绪" : "未就绪");
            EditorGUILayout.LabelField("等待队列", manager.QueuedCount == 0
                ? "空"
                : $"{manager.QueuedCount} ({string.Join(", ", manager.GetQueuedLabels())})");
            EditorGUILayout.LabelField("已完成数", manager.CompletedCount.ToString());
        }

        EditorGUILayout.Space();
        var selected = (GuideDefinition)EditorGUILayout.ObjectField(
            "配置教程", _selectedTutorial, typeof(GuideDefinition), false);
        if (selected != _selectedTutorial)
        {
            SetSelectedTutorial(selected);
            SessionState.SetString(SelectedTutorialKey,
                selected ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(selected)) : string.Empty);
        }
        if (!_selectedTutorial) return;

        if (_selectedDefinition == null || _selectedDefinition.targetObject != _selectedTutorial)
            SetSelectedTutorial(_selectedTutorial);

        using (new EditorGUI.DisabledScope(manager.CurrentTutorial == _selectedTutorial))
        {
            _selectedDefinition.Update();
            _beforeDrawer.DoLayoutList();
            EditorGUILayout.Space(4f);
            _runtimeDrawer.DoLayoutList();
            _selectedDefinition.ApplyModifiedProperties();

            EditorGUILayout.Space(4f);
            if (GUILayout.Button("Save Config"))
            {
                EditorUtility.SetDirty(_selectedTutorial);
                AssetDatabase.SaveAssets();
            }
        }
    }

    private void SetSelectedTutorial(GuideDefinition definition)
    {
        ClearSelectedTutorial();
        _selectedTutorial = definition;
        if (!definition) return;
        _selectedDefinition = new SerializedObject(definition);
        _beforeDrawer = new ConditionListDrawer(_selectedDefinition, "beforeConditions", "执行条件");
        _runtimeDrawer = new ConditionListDrawer(_selectedDefinition, "runtimeConditions", "运行时条件");
    }

    private void ClearSelectedTutorial()
    {
        _beforeDrawer = null;
        _runtimeDrawer = null;
        _selectedDefinition?.Dispose();
        _selectedDefinition = null;
        _selectedTutorial = null;
    }
}

[CustomEditor(typeof(GuideDefinition))]
internal sealed class TutorialDefinitionEditor : Editor
{
    private ConditionListDrawer _beforeDrawer;
    private ConditionListDrawer _runtimeDrawer;

    private void OnEnable()
    {
        _beforeDrawer = new ConditionListDrawer(serializedObject, "beforeConditions", "执行条件");
        _runtimeDrawer = new ConditionListDrawer(serializedObject, "runtimeConditions", "运行时条件");
    }

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        DrawPropertiesExcluding(serializedObject, "m_Script", "beforeConditions", "runtimeConditions");
        EditorGUILayout.Space(6f);
        _beforeDrawer.DoLayoutList();
        EditorGUILayout.Space(4f);
        _runtimeDrawer.DoLayoutList();
        serializedObject.ApplyModifiedProperties();

        EditorGUILayout.Space(6f);
        if (GUILayout.Button("Save Config"))
        {
            EditorUtility.SetDirty(target);
            AssetDatabase.SaveAssets();
        }
    }
}

internal sealed class ConditionListDrawer
{
    private const float Padding = 4f;
    private const float RemoveWidth = 22f;
    private static GUIStyle _countStyle;

    private readonly SerializedObject _serializedObject;
    private readonly string _propertyPath;
    private readonly string _title;
    private readonly SerializedProperty _property;
    private readonly ReorderableList _list;

    private int _pendingRemoveIndex = -1;

    public ConditionListDrawer(SerializedObject serializedObject, string propertyPath, string title)
    {
        _serializedObject = serializedObject;
        _propertyPath = propertyPath;
        _title = title;
        _property = serializedObject.FindProperty(propertyPath);
        _list = new ReorderableList(serializedObject, _property, true, false, false, false)
        {
            headerHeight = 0f,
            footerHeight = 0f,
            elementHeightCallback = GetElementHeight,
            drawElementCallback = DrawElement,
            drawNoneElementCallback = rect => EditorGUI.LabelField(rect, "无条件（默认通过）", EditorStyles.centeredGreyMiniLabel)
        };
    }

    public void DoLayoutList()
    {
        if (_property == null) return;

        DrawHeader();
        if (!_property.isExpanded) return;

        _pendingRemoveIndex = -1;
        _list.DoLayoutList();

        if (_pendingRemoveIndex >= 0 && _pendingRemoveIndex < _property.arraySize)
        {
            _property.DeleteArrayElementAtIndex(_pendingRemoveIndex);
            _serializedObject.ApplyModifiedProperties();
            _pendingRemoveIndex = -1;
        }
    }

    private void DrawHeader()
    {
        var rect = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight + 6f);
        GUI.Box(rect, GUIContent.none, EditorStyles.toolbar);

        var addRect = new Rect(rect.xMax - 24f, rect.y + 1f, 22f, rect.height - 2f);
        var countRect = new Rect(addRect.x - 68f, rect.y + 2f, 64f, rect.height - 4f);
        var foldoutRect = new Rect(rect.x + 14f, rect.y + 2f, countRect.x - rect.x - 18f, rect.height - 4f);

        _property.isExpanded = EditorGUI.Foldout(foldoutRect, _property.isExpanded, _title, true, EditorStyles.boldLabel);

        _countStyle ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight };
        EditorGUI.LabelField(countRect, $"{_property.arraySize} items", _countStyle);

        if (EditorGUI.DropdownButton(addRect, EditorGUIUtility.IconContent("Toolbar Plus", "添加条件"), FocusType.Passive, EditorStyles.toolbarButton))
            ShowAddMenu(addRect);
    }

    private float GetElementHeight(int index)
    {
        if (index < 0 || index >= _property.arraySize) return EditorGUIUtility.singleLineHeight + Padding * 2f;
        var element = _property.GetArrayElementAtIndex(index);
        float line = EditorGUIUtility.singleLineHeight;
        float spacing = EditorGUIUtility.standardVerticalSpacing;
        // Desc 行 + 类型下拉行
        float height = Padding + line + spacing + line + Padding;

        if (element.managedReferenceValue != null && element.isExpanded)
        {
            ForEachChildProperty(element, child =>
            {
                height += spacing + EditorGUI.GetPropertyHeight(child, true);
            });
        }
        return height;
    }

    private void DrawElement(Rect rect, int index, bool isActive, bool isFocused)
    {
        if (index < 0 || index >= _property.arraySize) return;
        var element = _property.GetArrayElementAtIndex(index);
        var condition = element.managedReferenceValue as ICondition;
        float line = EditorGUIUtility.singleLineHeight;
        float spacing = EditorGUIUtility.standardVerticalSpacing;

        float y = rect.y + Padding;
        string desc = condition != null && !string.IsNullOrWhiteSpace(condition.Desc)
            ? condition.Desc
            : condition != null ? condition.GetType().Name : "(空条件)";
        EditorGUI.LabelField(new Rect(rect.x, y, rect.width, line), desc, EditorStyles.boldLabel);
        y += line + spacing;

        bool hasChildren = condition != null && HasChildProperties(element);
        var removeRect = new Rect(rect.xMax - RemoveWidth, y, RemoveWidth, line);
        float foldoutWidth = hasChildren ? 14f : 0f;
        if (hasChildren)
            element.isExpanded = EditorGUI.Foldout(new Rect(rect.x + 2f, y, foldoutWidth, line), element.isExpanded, GUIContent.none);

        var typeRect = new Rect(rect.x + foldoutWidth + 2f, y, removeRect.x - rect.x - foldoutWidth - 6f, line);
        string typeLabel = condition != null ? $"{condition.GetType().Name} (ICondition)" : "选择条件类型 (ICondition)";
        if (EditorGUI.DropdownButton(typeRect, new GUIContent(typeLabel), FocusType.Keyboard))
            ShowTypeSwitchMenu(typeRect, index, condition?.GetType());

        if (GUI.Button(removeRect, "×", EditorStyles.miniButton))
            _pendingRemoveIndex = index;

        if (!hasChildren || !element.isExpanded) return;

        y += line + spacing;
        float indent = 14f;
        ForEachChildProperty(element, child =>
        {
            float childHeight = EditorGUI.GetPropertyHeight(child, true);
            var childRect = new Rect(rect.x + indent, y, rect.width - indent, childHeight);
            EditorGUI.PropertyField(childRect, child, true);
            y += childHeight + spacing;
        });
    }

    private void ShowAddMenu(Rect buttonRect)
    {
        var menu = new GenericMenu();
        var types = FindConditionTypes();
        var nameCounts = CountTypeNames(types);
        foreach (var type in types)
        {
            string label = nameCounts[type.Name] > 1 ? type.FullName : type.Name;
            menu.AddItem(new GUIContent(label), false, () =>
            {
                _serializedObject.Update();
                var list = _serializedObject.FindProperty(_propertyPath);
                int index = list.arraySize;
                list.InsertArrayElementAtIndex(index);
                var entry = list.GetArrayElementAtIndex(index);
                entry.managedReferenceValue = Activator.CreateInstance(type);
                entry.isExpanded = true;
                list.isExpanded = true;
                _serializedObject.ApplyModifiedProperties();
            });
        }
        if (menu.GetItemCount() == 0)
            menu.AddDisabledItem(new GUIContent("未找到可序列化的 ICondition 实现"));
        menu.DropDown(buttonRect);
    }

    private void ShowTypeSwitchMenu(Rect buttonRect, int index, Type currentType)
    {
        var menu = new GenericMenu();
        var types = FindConditionTypes();
        var nameCounts = CountTypeNames(types);
        foreach (var type in types)
        {
            string label = nameCounts[type.Name] > 1 ? type.FullName : type.Name;
            bool selected = type == currentType;
            menu.AddItem(new GUIContent(label), selected, () =>
            {
                if (selected) return;
                _serializedObject.Update();
                var list = _serializedObject.FindProperty(_propertyPath);
                if (index < 0 || index >= list.arraySize) return;
                var entry = list.GetArrayElementAtIndex(index);
                entry.managedReferenceValue = Activator.CreateInstance(type);
                entry.isExpanded = true;
                _serializedObject.ApplyModifiedProperties();
            });
        }
        if (menu.GetItemCount() == 0)
            menu.AddDisabledItem(new GUIContent("未找到可序列化的 ICondition 实现"));
        menu.DropDown(buttonRect);
    }

    private static Type[] FindConditionTypes() =>
        TypeCache.GetTypesDerivedFrom<ICondition>()
            .Where(t => !t.IsAbstract && !t.IsInterface && !t.IsGenericType &&
                        !typeof(UnityEngine.Object).IsAssignableFrom(t) &&
                        t.GetConstructor(Type.EmptyTypes) != null)
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToArray();

    private static Dictionary<string, int> CountTypeNames(Type[] types)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var type in types)
            counts[type.Name] = counts.TryGetValue(type.Name, out int count) ? count + 1 : 1;
        return counts;
    }

    private static bool HasChildProperties(SerializedProperty parent)
    {
        bool found = false;
        ForEachChildProperty(parent, _ => found = true);
        return found;
    }

    private static void ForEachChildProperty(SerializedProperty parent, Action<SerializedProperty> visitor)
    {
        if (parent.managedReferenceValue == null) return;
        var iterator = parent.Copy();
        var end = parent.GetEndProperty();
        if (!iterator.NextVisible(true)) return;
        while (!SerializedProperty.EqualContents(iterator, end))
        {
            visitor(iterator);
            if (!iterator.NextVisible(false)) break;
        }
    }
}
