using System.IO;
using System.Linq;
using Subtegral.DialogueSystem.DataContainers;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.Experimental.GraphView;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Subtegral.DialogueSystem.Editor
{
    public class StoryGraph : EditorWindow
    {
        private string _fileName = "New Narrative";
        private TextField _fileNameField;
        private StoryGraphView _graphView;
        private bool _hasUnsavedChanges;

        [MenuItem("Graph/Narrative Graph")]
        public static void CreateGraphViewWindow()
        {
            var window = GetWindow<StoryGraph>();
            window.titleContent = new GUIContent("Narrative Graph");
        }

        [OnOpenAsset]
        public static bool OnOpenDialogueAsset(int instanceId, int line)
        {
            var container = EditorUtility.InstanceIDToObject(instanceId) as DialogueContainer;
            if (container == null) return false;
            var window = GetWindow<StoryGraph>();
            window.LoadContainer(container);
            return true;
        }

        public void LoadContainer(DialogueContainer container)
        {
            if (container == null) return;
            string assetPath = AssetDatabase.GetAssetPath(container);
            _fileName = !string.IsNullOrEmpty(assetPath) ? assetPath : container.name;
            _fileNameField?.SetValueWithoutNotify(_fileName);
            var saveUtility = GraphSaveUtility.GetInstance(_graphView);
            if (saveUtility.LoadNarrative(container))
            {
                titleContent.text = container.name;
                _hasUnsavedChanges = false;
            }
        }

        private void ConstructGraphView()
        {
            _graphView = new StoryGraphView(this) { name = "Narrative Graph" };
            _graphView.StretchToParentSize();
            _graphView.graphViewChanged = changes =>
            {
                if ((changes.elementsToRemove != null && changes.elementsToRemove.Any()) ||
                    (changes.edgesToCreate != null && changes.edgesToCreate.Any()) ||
                    (changes.movedElements != null && changes.movedElements.Any()))
                {
                    MarkAsDirty();
                }
                return changes;
            };
            rootVisualElement.Add(_graphView);
        }

        private void GenerateToolbar()
        {
            var toolbar = new Toolbar();

            _fileNameField = new TextField("File:");
            _fileNameField.SetValueWithoutNotify(_fileName);
            _fileNameField.MarkDirtyRepaint();
            _fileNameField.RegisterValueChangedCallback(evt => _fileName = evt.newValue);
            toolbar.Add(_fileNameField);

            toolbar.Add(new Button(() => RequestDataOperation(true)) { text = "Save Data" });
            toolbar.Add(new Button(() => RequestDataOperation(false)) { text = "Load Data" });
            toolbar.Add(new Button(OpenFileAndLoadData) { text = "Select File" });

            rootVisualElement.Add(toolbar);
        }

        private void OpenFileAndLoadData()
        {
            string startDir = AssetDatabase.IsValidFolder(GraphSaveUtility.DefaultFolder)
                ? GraphSaveUtility.DefaultFolder
                : "Assets";
            string path = EditorUtility.OpenFilePanel("Select Dialogue Data File", startDir, "asset");
            if (string.IsNullOrEmpty(path)) return;

            string relativePath = path.Replace('\\', '/').Replace(Application.dataPath.Replace('\\', '/'), "Assets");
            var container = AssetDatabase.LoadAssetAtPath<DialogueContainer>(relativePath);
            if (container != null) LoadContainer(container);
            else EditorUtility.DisplayDialog("Error", "选中的文件不是有效的 DialogueContainer 资源。", "OK");
        }

        private void RequestDataOperation(bool save)
        {
            if (string.IsNullOrWhiteSpace(_fileName))
            {
                EditorUtility.DisplayDialog("Invalid File Name", "请输入有效的文件名或资源路径。", "OK");
                return;
            }

            var saveUtility = GraphSaveUtility.GetInstance(_graphView);
            if (save)
            {
                if (saveUtility.SaveGraph(_fileName))
                {
                    _hasUnsavedChanges = false;
                    titleContent.text = Path.GetFileNameWithoutExtension(_fileName);
                }
            }
            else
            {
                if (saveUtility.LoadNarrative(_fileName))
                {
                    _hasUnsavedChanges = false;
                    titleContent.text = Path.GetFileNameWithoutExtension(_fileName);
                }
            }
        }

        private void OnEnable()
        {
            ConstructGraphView();
            GenerateToolbar();
            GenerateMiniMap();
            GenerateBlackBoard();
        }

        private void GenerateMiniMap()
        {
            var miniMap = new MiniMap { anchored = true };
            var cords = _graphView.contentViewContainer.WorldToLocal(new Vector2(maxSize.x - 10, 30));
            miniMap.SetPosition(new Rect(cords.x, cords.y, 200, 140));
            _graphView.Add(miniMap);
        }

        private void GenerateBlackBoard()
        {
            var blackboard = new Blackboard(_graphView);
            blackboard.Add(new BlackboardSection { title = "Exposed Variables" });
            blackboard.addItemRequested = _ =>
                _graphView.AddPropertyToBlackBoard(ExposedProperty.CreateInstance(), false);
            blackboard.editTextRequested = (_, element, newValue) =>
            {
                var field = (BlackboardField)element;
                var oldPropertyName = field.text;
                if (_graphView.ExposedProperties.Any(x => x.PropertyName == newValue))
                {
                    EditorUtility.DisplayDialog("Error", "该变量名已存在，请更换名称。", "OK");
                    return;
                }
                var targetIndex = _graphView.ExposedProperties.FindIndex(x => x.PropertyName == oldPropertyName);
                if (targetIndex != -1)
                {
                    _graphView.ExposedProperties[targetIndex].PropertyName = newValue;
                    field.text = newValue;
                    MarkAsDirty();
                }
            };

            blackboard.SetPosition(new Rect(10, 30, 200, 300));
            _graphView.Add(blackboard);
            _graphView.Blackboard = blackboard;
        }

        private void OnDisable()
        {
            if (_hasUnsavedChanges)
            {
                bool saveChanges = EditorUtility.DisplayDialog(
                    "Unsaved Changes",
                    "当前对话图有未保存的修改，关闭前是否保存？",
                    "Save", "Don't Save");
                if (saveChanges) RequestDataOperation(true);
            }

            if (_graphView != null && rootVisualElement.Contains(_graphView))
                rootVisualElement.Remove(_graphView);
        }

        public void MarkAsDirty()
        {
            _hasUnsavedChanges = true;
            string name = string.IsNullOrEmpty(_fileName) ? "Narrative Graph" : Path.GetFileNameWithoutExtension(_fileName);
            titleContent.text = $"{name}*";
        }
    }
}
