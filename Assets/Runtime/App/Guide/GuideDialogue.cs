using System;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;
using UnityEngine.Scripting;
using DialogueEditor;
using UnityEngine;
using BDAction = BehaviorDesigner.Runtime.Tasks.Action;
using GuideTaskStatus = BehaviorDesigner.Runtime.Tasks.TaskStatus;

namespace Yuki.Guide
{
    [Preserve, TaskCategory("Yuki/Guide"), TaskName("Play Guide Dialogue")]
    public sealed class GuideDialogue : BDAction
    {
        public DialogueGraph graph;
        public DialogueGraph[] additionalGraphs = Array.Empty<DialogueGraph>();
        public SharedString weakHint;

        private TutorialManager _runner;
        private GuideView _view;
        private GuideDialoguePlayer _player;
        private bool _complete;

        public override void OnStart()
        {
            _runner = Owner.GetComponentInParent<TutorialManager>();
            _complete = false;
            if (_runner == null || _runner.IsStopping) return;
            try
            {
                _view = _runner.GetView();
                if (_runner.IsWeak)
                {
                    _view.ShowClick(this, null, weakHint?.Value);
                    return;
                }
                if (!graph || !graph.entryNode) throw new InvalidOperationException("引导对话缺少有效入口。");
                var host = new GameObject(nameof(GuideDialoguePlayer));
                host.transform.SetParent(Owner.transform, false);
                _player = host.AddComponent<GuideDialoguePlayer>();
                var graphs = new DialogueGraph[1 + (additionalGraphs?.Length ?? 0)];
                graphs[0] = graph;
                additionalGraphs?.CopyTo(graphs, 1);
                _player.Begin(graphs, _runner.Context.DialogueBindings, DrawDialogue);
            }
            catch (Exception error) { _runner.Fail(error); }
        }

        public override GuideTaskStatus OnUpdate()
        {
            if (_runner == null || _runner.IsStopping) return GuideTaskStatus.Failure;
            return _complete ? GuideTaskStatus.Success : GuideTaskStatus.Running;
        }

        private void DrawDialogue(DialogueGraph current)
        {
            switch (current.dataType)
            {
                case DialogueGraph.DataType.Dialogue:
                    var line = current.dialogueInfo;
                    _view.ShowDialogue(this, line.name, line.context, line.sprite, null, Advance);
                    break;
                case DialogueGraph.DataType.Option:
                    _view.ShowDialogue(this, null, null, null, current.optionInfo, Advance);
                    break;
                default:
                    _complete = true;
                    _view.Clear(this);
                    break;
            }
        }

        private void Advance(int index)
        {
            if (_runner.IsStopping || _complete) return;
            try
            {
                _runner.Progress();
                _view.Refresh(_runner.CanSkip);
                _player.Next(index);
            }
            catch (Exception error) { _runner.Fail(error); }
        }

        public override void OnEnd()
        {
            if (_player) _player.Close();
            _player = null;
            _view?.Clear(this);
            _view = null;
        }
    }
}
