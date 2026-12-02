using System;
using UnityEngine;

namespace Subtegral.DialogueSystem.DataContainers
{
    [Serializable]
    public class DialogueNodeData
    {
        public string NodeGUID;
        public string Speaker;
        public Sprite Portrait;
        public string DialogueText;
        public string EventKey;
        public Vector2 Position;
    }
}
