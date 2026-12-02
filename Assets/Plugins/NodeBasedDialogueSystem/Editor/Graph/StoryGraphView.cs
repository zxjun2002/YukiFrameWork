using System;
using System.Collections.Generic;
using System.Linq;
using Subtegral.DialogueSystem.DataContainers;
using UnityEditor.Experimental.GraphView;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using Button = UnityEngine.UIElements.Button;

namespace Subtegral.DialogueSystem.Editor
{
    public class StoryGraphView : GraphView
    {
        public readonly Vector2 DefaultNodeSize = new Vector2(260, 210);
        public readonly Vector2 DefaultCommentBlockSize = new Vector2(300, 200);
        public DialogueNode EntryPointNode;
        public Blackboard Blackboard = new Blackboard();
        public List<ExposedProperty> ExposedProperties { get; private set; } = new List<ExposedProperty>();
        private NodeSearchWindow _searchWindow;
        private readonly Action _onGraphChanged;

        public StoryGraphView(StoryGraph editorWindow)
        {
            var sheet = Resources.Load<StyleSheet>("NarrativeGraph");
            if (sheet) styleSheets.Add(sheet);
            SetupZoom(ContentZoomer.DefaultMinScale, ContentZoomer.DefaultMaxScale);

            this.AddManipulator(new ContentDragger());
            this.AddManipulator(new SelectionDragger());
            this.AddManipulator(new RectangleSelector());
            this.AddManipulator(new FreehandSelector());

            var grid = new GridBackground();
            Insert(0, grid);
            grid.StretchToParentSize();

            EntryPointNode = GetEntryPointNodeInstance();
            AddElement(EntryPointNode);

            AddSearchWindow(editorWindow);
            _onGraphChanged = editorWindow.MarkAsDirty;
        }

        private void AddSearchWindow(StoryGraph editorWindow)
        {
            _searchWindow = ScriptableObject.CreateInstance<NodeSearchWindow>();
            _searchWindow.Configure(editorWindow, this);
            nodeCreationRequest = context =>
                SearchWindow.Open(new SearchWindowContext(context.screenMousePosition), _searchWindow);
        }

        public void ClearBlackBoardAndExposedProperties()
        {
            ExposedProperties.Clear();
            Blackboard.Clear();
        }

        public Group CreateCommentBlock(Rect rect, CommentBlockData commentBlockData = null, bool notifyChange = true)
        {
            commentBlockData ??= new CommentBlockData();
            var group = new Group
            {
                autoUpdateGeometry = true,
                title = commentBlockData.Title
            };

            group.RegisterCallback<FocusOutEvent>(_ =>
            {
                if (commentBlockData.Title == group.title) return;
                commentBlockData.Title = group.title;
                _onGraphChanged?.Invoke();
            });

            AddElement(group);
            group.SetPosition(rect);

            if (notifyChange) _onGraphChanged?.Invoke();
            return group;
        }

        public void AddPropertyToBlackBoard(ExposedProperty property, bool loadMode = false)
        {
            var localPropertyName = property.PropertyName;
            var localPropertyValue = property.PropertyValue;
            if (!loadMode && ExposedProperties.Any(x => x.PropertyName == localPropertyName))
            {
                int suffix = 1;
                while (ExposedProperties.Any(x => x.PropertyName == localPropertyName))
                    localPropertyName = $"{property.PropertyName}({suffix++})";
            }

            if (!ExposedProperties.Any(x => x.PropertyName == localPropertyName))
            {
                ExposedProperties.Add(new ExposedProperty
                {
                    PropertyName = localPropertyName,
                    PropertyValue = localPropertyValue
                });
            }

            var container = new VisualElement();
            var field = new BlackboardField { text = localPropertyName, typeText = "string" };
            container.Add(field);

            field.AddManipulator(new ContextualMenuManipulator(evt =>
            {
                evt.menu.AppendAction("Delete", _ =>
                {
                    ExposedProperties.RemoveAll(x => x.PropertyName == field.text);
                    Blackboard.Remove(container);
                    _onGraphChanged?.Invoke();
                });
            }));

            var propertyValueTextField = new TextField("Value:") { value = localPropertyValue };
            propertyValueTextField.RegisterValueChangedCallback(evt =>
            {
                var index = ExposedProperties.FindIndex(x => x.PropertyName == field.text);
                if (index >= 0) ExposedProperties[index].PropertyValue = evt.newValue;
                _onGraphChanged?.Invoke();
            });
            var sa = new BlackboardRow(field, propertyValueTextField);
            container.Add(sa);
            Blackboard.Add(container);

            if (!loadMode) _onGraphChanged?.Invoke();
        }

        public override List<Port> GetCompatiblePorts(Port startPort, NodeAdapter nodeAdapter)
        {
            var compatiblePorts = new List<Port>();
            ports.ForEach(port =>
            {
                if (startPort != port && startPort.node != port.node && startPort.direction != port.direction)
                    compatiblePorts.Add(port);
            });
            return compatiblePorts;
        }

        public void CreateNewDialogueNode(string nodeName, Vector2 position)
        {
            AddElement(CreateNode(nodeName, position));
        }

        public DialogueNode CreateNode(string nodeName, Vector2 position, string speaker = "", Sprite portrait = null,
            string eventKey = "", bool notifyChange = true)
        {
            var tempDialogueNode = new DialogueNode
            {
                title = string.IsNullOrEmpty(speaker) ? nodeName : speaker,
                Speaker = speaker ?? string.Empty,
                Portrait = portrait,
                DialogueText = nodeName ?? string.Empty,
                EventKey = eventKey ?? string.Empty,
                GUID = Guid.NewGuid().ToString()
            };
            var nodeSheet = Resources.Load<StyleSheet>("Node");
            if (nodeSheet) tempDialogueNode.styleSheets.Add(nodeSheet);

            var inputPort = GetPortInstance(tempDialogueNode, Direction.Input, Port.Capacity.Multi);
            inputPort.portName = "Input";
            tempDialogueNode.inputContainer.Add(inputPort);

            var speakerField = new TextField("Speaker") { value = tempDialogueNode.Speaker };
            speakerField.RegisterValueChangedCallback(evt =>
            {
                tempDialogueNode.Speaker = evt.newValue;
                tempDialogueNode.title = string.IsNullOrEmpty(evt.newValue) ? tempDialogueNode.DialogueText : evt.newValue;
                _onGraphChanged?.Invoke();
            });
            tempDialogueNode.mainContainer.Add(speakerField);

            var portraitField = new ObjectField("Portrait")
            {
                objectType = typeof(Sprite),
                allowSceneObjects = false,
                value = tempDialogueNode.Portrait
            };
            portraitField.RegisterValueChangedCallback(evt =>
            {
                tempDialogueNode.Portrait = evt.newValue as Sprite;
                _onGraphChanged?.Invoke();
            });
            tempDialogueNode.mainContainer.Add(portraitField);

            var textField = new TextField("Text") { multiline = true, value = tempDialogueNode.DialogueText };
            textField.style.whiteSpace = WhiteSpace.Normal;
            textField.RegisterValueChangedCallback(evt =>
            {
                tempDialogueNode.DialogueText = evt.newValue;
                if (string.IsNullOrEmpty(tempDialogueNode.Speaker)) tempDialogueNode.title = evt.newValue;
                _onGraphChanged?.Invoke();
            });
            tempDialogueNode.mainContainer.Add(textField);

            var eventField = new TextField("Event Key") { value = tempDialogueNode.EventKey };
            eventField.RegisterValueChangedCallback(evt =>
            {
                tempDialogueNode.EventKey = evt.newValue;
                _onGraphChanged?.Invoke();
            });
            tempDialogueNode.mainContainer.Add(eventField);

            var button = new Button(() => AddChoicePort(tempDialogueNode)) { text = "Add Choice" };
            tempDialogueNode.titleButtonContainer.Add(button);

            tempDialogueNode.RefreshExpandedState();
            tempDialogueNode.RefreshPorts();
            tempDialogueNode.SetPosition(new Rect(position, DefaultNodeSize));

            if (notifyChange) _onGraphChanged?.Invoke();
            return tempDialogueNode;
        }

        public void AddChoicePort(DialogueNode nodeCache, string overriddenPortName = "", bool notifyChange = true)
        {
            var generatedPort = GetPortInstance(nodeCache, Direction.Output);
            var portLabel = generatedPort.contentContainer.Q<Label>("type");
            if (portLabel != null) generatedPort.contentContainer.Remove(portLabel);

            var outputPortCount = nodeCache.outputContainer.Query("connector").ToList().Count;
            var outputPortName = string.IsNullOrEmpty(overriddenPortName)
                ? $"Option {outputPortCount + 1}"
                : overriddenPortName;

            var textField = new TextField { name = string.Empty, value = outputPortName };
            textField.style.flexDirection = FlexDirection.Column;
            textField.RegisterValueChangedCallback(evt =>
            {
                generatedPort.portName = evt.newValue;
                _onGraphChanged?.Invoke();
            });
            generatedPort.contentContainer.Add(new Label("  "));
            generatedPort.contentContainer.Add(textField);

            var deleteButton = new Button(() =>
            {
                RemovePort(nodeCache, generatedPort);
                _onGraphChanged?.Invoke();
            })
            {
                text = "X"
            };
            generatedPort.contentContainer.Add(deleteButton);
            generatedPort.portName = outputPortName;
            nodeCache.outputContainer.Add(generatedPort);
            nodeCache.RefreshPorts();
            nodeCache.RefreshExpandedState();

            if (notifyChange) _onGraphChanged?.Invoke();
        }

        private void RemovePort(Node node, Port socket)
        {
            var targetEdge = edges.ToList()
                .Where(x => x.output == socket && x.output.node == socket.node)
                .ToList();
            foreach (var edge in targetEdge)
            {
                edge.input?.Disconnect(edge);
                RemoveElement(edge);
            }

            node.outputContainer.Remove(socket);
            node.RefreshPorts();
            node.RefreshExpandedState();
        }

        private Port GetPortInstance(DialogueNode node, Direction nodeDirection,
            Port.Capacity capacity = Port.Capacity.Single)
        {
            return node.InstantiatePort(Orientation.Horizontal, nodeDirection, capacity, typeof(float));
        }

        private DialogueNode GetEntryPointNodeInstance()
        {
            var nodeCache = new DialogueNode
            {
                title = "START",
                GUID = Guid.NewGuid().ToString(),
                DialogueText = "ENTRYPOINT",
                EntyPoint = true
            };

            var generatedPort = GetPortInstance(nodeCache, Direction.Output);
            generatedPort.portName = "Next";
            nodeCache.outputContainer.Add(generatedPort);

            nodeCache.capabilities &= ~Capabilities.Movable;
            nodeCache.capabilities &= ~Capabilities.Deletable;

            nodeCache.RefreshExpandedState();
            nodeCache.RefreshPorts();
            nodeCache.SetPosition(new Rect(100, 200, 100, 150));
            return nodeCache;
        }
    }
}
