using System;
using DialogueEditor;
using UnityEngine;

namespace Yuki.Guide
{
    internal sealed class GuideDialoguePlayer : DialogueSystemBase
    {
        private Action<DialogueGraph> _draw;

        internal void Begin(DialogueGraph[] assets, DialogueBinding targets, Action<DialogueGraph> draw)
        {
            graphs = assets;
            bindings = targets;
            _draw = draw;
            Switch();
            Next();
        }

        protected override void Start() { }

        protected override void DrawInfo() => _draw?.Invoke(graph);

        internal void Close()
        {
            _draw = null;
            enabled = false;
            if (Application.isPlaying) Destroy(gameObject);
            else DestroyImmediate(gameObject);
        }
    }
}
