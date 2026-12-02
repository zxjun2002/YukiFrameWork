using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Subtegral.DialogueSystem.DataContainers;
using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;

namespace Subtegral.DialogueSystem.Editor
{
    public class GraphSaveUtility
    {
        public const string DefaultFolder = "Assets/HotUpdateAssets/Dialogue";

        private List<Edge> Edges => _graphView.edges.ToList();
        private List<DialogueNode> Nodes => _graphView.nodes.ToList().Cast<DialogueNode>().ToList();
        private List<Group> CommentBlocks => _graphView.graphElements.ToList().OfType<Group>().ToList();

        private DialogueContainer _dialogueContainer;
        private StoryGraphView _graphView;

        public static GraphSaveUtility GetInstance(StoryGraphView graphView)
        {
            return new GraphSaveUtility { _graphView = graphView };
        }

        public static string ResolveAssetPath(string fileNameOrPath)
        {
            if (string.IsNullOrWhiteSpace(fileNameOrPath)) return null;
            string normalized = fileNameOrPath.Replace('\\', '/').Trim();
            if (normalized.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                return normalized.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) ? normalized : normalized + ".asset";
            return $"{DefaultFolder}/{normalized}.asset";
        }

        public bool SaveGraph(string fileNameOrPath)
        {
            string assetPath = ResolveAssetPath(fileNameOrPath);
            if (string.IsNullOrEmpty(assetPath)) return false;

            var temp = ScriptableObject.CreateInstance<DialogueContainer>();
            if (!SaveNodes(temp))
            {
                UnityEngine.Object.DestroyImmediate(temp);
                EditorUtility.DisplayDialog("无法保存", "请至少从 START 节点连接一个对话节点后再保存。", "OK");
                return false;
            }
            SaveExposedProperties(temp);
            SaveCommentBlocks(temp);

            EnsureFolder(Path.GetDirectoryName(assetPath).Replace('\\', '/'));

            var existing = AssetDatabase.LoadAssetAtPath<DialogueContainer>(assetPath);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(temp, assetPath);
            }
            else
            {
                existing.NodeLinks = temp.NodeLinks;
                existing.DialogueNodeData = temp.DialogueNodeData;
                existing.ExposedProperties = temp.ExposedProperties;
                existing.CommentBlockData = temp.CommentBlockData;
                EditorUtility.SetDirty(existing);
                UnityEngine.Object.DestroyImmediate(temp);
            }

            AssetDatabase.SaveAssets();
            return true;
        }

        public bool LoadNarrative(string fileNameOrPath)
        {
            string assetPath = ResolveAssetPath(fileNameOrPath);
            var container = AssetDatabase.LoadAssetAtPath<DialogueContainer>(assetPath);
            if (container == null)
                container = Resources.Load<DialogueContainer>(fileNameOrPath);
            return LoadNarrative(container);
        }

        public bool LoadNarrative(DialogueContainer container)
        {
            _dialogueContainer = container;
            if (_dialogueContainer == null)
            {
                EditorUtility.DisplayDialog("File Not Found", "目标对话资源不存在！", "OK");
                return false;
            }

            ClearGraph();
            GenerateDialogueNodes();
            ConnectDialogueNodes();
            AddExposedProperties();
            GenerateCommentBlocks();
            return true;
        }

        private bool SaveNodes(DialogueContainer dialogueContainerObject)
        {
            var connectedSockets = Edges.Where(x => x.input?.node != null && x.output?.node != null).ToArray();
            if (connectedSockets.Length == 0) return false;

            foreach (var edge in connectedSockets)
            {
                var outputNode = edge.output.node as DialogueNode;
                var inputNode = edge.input.node as DialogueNode;
                if (outputNode == null || inputNode == null) continue;
                dialogueContainerObject.NodeLinks.Add(new NodeLinkData
                {
                    BaseNodeGUID = outputNode.GUID,
                    PortName = edge.output.portName,
                    TargetNodeGUID = inputNode.GUID
                });
            }

            foreach (var node in Nodes.Where(node => !node.EntyPoint))
            {
                dialogueContainerObject.DialogueNodeData.Add(new DialogueNodeData
                {
                    NodeGUID = node.GUID,
                    Speaker = node.Speaker,
                    Portrait = node.Portrait,
                    DialogueText = node.DialogueText,
                    EventKey = node.EventKey,
                    Position = node.GetPosition().position
                });
            }

            return true;
        }

        private void SaveExposedProperties(DialogueContainer dialogueContainer)
        {
            dialogueContainer.ExposedProperties.Clear();
            foreach (var prop in _graphView.ExposedProperties)
            {
                dialogueContainer.ExposedProperties.Add(new ExposedProperty
                {
                    PropertyName = prop.PropertyName,
                    PropertyValue = prop.PropertyValue
                });
            }
        }

        private void SaveCommentBlocks(DialogueContainer dialogueContainer)
        {
            foreach (var block in CommentBlocks)
            {
                var nodes = block.containedElements.OfType<DialogueNode>().Select(x => x.GUID).ToList();
                dialogueContainer.CommentBlockData.Add(new CommentBlockData
                {
                    ChildNodes = nodes,
                    Title = block.title,
                    Position = block.GetPosition().position
                });
            }
        }

        private void ClearGraph()
        {
            foreach (var edge in Edges)
            {
                edge.input?.Disconnect(edge);
                edge.output?.Disconnect(edge);
                _graphView.RemoveElement(edge);
            }

            foreach (var block in CommentBlocks)
                _graphView.RemoveElement(block);

            var entry = Nodes.Find(x => x.EntyPoint);
            if (entry != null && _dialogueContainer.NodeLinks.Count > 0)
            {
                var dialogueGuids = new HashSet<string>(_dialogueContainer.DialogueNodeData.Select(n => n.NodeGUID));
                var entryLink = _dialogueContainer.NodeLinks.FirstOrDefault(l => !dialogueGuids.Contains(l.BaseNodeGUID));
                entry.GUID = entryLink != null ? entryLink.BaseNodeGUID : _dialogueContainer.NodeLinks[0].BaseNodeGUID;
            }

            foreach (var perNode in Nodes)
            {
                if (perNode.EntyPoint) continue;
                _graphView.RemoveElement(perNode);
            }
        }

        private void GenerateDialogueNodes()
        {
            foreach (var perNode in _dialogueContainer.DialogueNodeData)
            {
                var tempNode = _graphView.CreateNode(
                    perNode.DialogueText,
                    perNode.Position,
                    perNode.Speaker,
                    perNode.Portrait,
                    perNode.EventKey,
                    notifyChange: false);
                tempNode.GUID = perNode.NodeGUID;
                _graphView.AddElement(tempNode);

                var nodePorts = _dialogueContainer.NodeLinks.Where(x => x.BaseNodeGUID == perNode.NodeGUID).ToList();
                foreach (var link in nodePorts)
                    _graphView.AddChoicePort(tempNode, link.PortName, notifyChange: false);
            }
        }

        private void ConnectDialogueNodes()
        {
            var nodes = Nodes;
            for (int i = 0; i < nodes.Count; i++)
            {
                var source = nodes[i];
                var connections = _dialogueContainer.NodeLinks.Where(x => x.BaseNodeGUID == source.GUID).ToList();
                for (int j = 0; j < connections.Count; j++)
                {
                    var targetNode = nodes.FirstOrDefault(x => x.GUID == connections[j].TargetNodeGUID);
                    if (targetNode == null || j >= source.outputContainer.childCount) continue;
                    var outputPort = source.outputContainer[j].Q<Port>();
                    var inputPort = targetNode.inputContainer.childCount > 0 ? targetNode.inputContainer[0] as Port : null;
                    if (outputPort != null && inputPort != null)
                        LinkNodesTogether(outputPort, inputPort);
                }
            }
        }

        private void LinkNodesTogether(Port outputSocket, Port inputSocket)
        {
            var tempEdge = new Edge
            {
                output = outputSocket,
                input = inputSocket
            };
            tempEdge.input.Connect(tempEdge);
            tempEdge.output.Connect(tempEdge);
            _graphView.Add(tempEdge);
        }

        private void AddExposedProperties()
        {
            _graphView.ClearBlackBoardAndExposedProperties();
            foreach (var exposedProperty in _dialogueContainer.ExposedProperties)
                _graphView.AddPropertyToBlackBoard(exposedProperty, loadMode: true);
        }

        private void GenerateCommentBlocks()
        {
            var nodes = Nodes;
            foreach (var commentBlockData in _dialogueContainer.CommentBlockData)
            {
                var block = _graphView.CreateCommentBlock(
                    new Rect(commentBlockData.Position, _graphView.DefaultCommentBlockSize),
                    commentBlockData,
                    notifyChange: false);
                block.AddElements(nodes.Where(x => commentBlockData.ChildNodes.Contains(x.GUID)));
            }
        }

        private static void EnsureFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder) || AssetDatabase.IsValidFolder(folder)) return;
            string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            string leaf = Path.GetFileName(folder);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, leaf);
        }
    }
}
