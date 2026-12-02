using UnityEditor.Experimental.GraphView;
using UnityEngine;

namespace Subtegral.DialogueSystem.Editor
{
    public class DialogueNode : Node
    {
        public string Speaker;
        public Sprite Portrait;
        public string DialogueText;
        public string EventKey;
        public string GUID;
        public bool EntyPoint = false;
    }
}
