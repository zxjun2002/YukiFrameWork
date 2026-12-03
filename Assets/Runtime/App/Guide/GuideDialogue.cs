using System;
using System.Threading;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;
using Cysharp.Threading.Tasks;
using Subtegral.DialogueSystem.DataContainers;
using UnityEngine.Scripting;
using Yuki.Dialogue;
using BDAction = BehaviorDesigner.Runtime.Tasks.Action;
using GuideTaskStatus = BehaviorDesigner.Runtime.Tasks.TaskStatus;

namespace Yuki.Guide
{
    [Preserve, TaskCategory("Yuki/Guide"), TaskName("Play Guide Dialogue")]
    public sealed class GuideDialogue : BDAction
    {
        public DialogueContainer dialogue;
        public SharedString dialogueAddress;
        public SharedString weakHint;

        private TutorialManager _runner;
        private GuideView _view;
        private CancellationTokenSource _cts;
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
                if (!DialogueManager.Instance || !DialogueManager.Instance.IsReady)
                    throw new InvalidOperationException("独立对话系统 DialogueManager / DialoguePanel 尚未就绪。");
                if (!dialogue && string.IsNullOrWhiteSpace(dialogueAddress?.Value))
                    throw new InvalidOperationException("引导对话节点缺少 DialogueContainer 或对话地址。");

                _cts = new CancellationTokenSource();
                RunDialogueAsync(_cts.Token).Forget();
            }
            catch (Exception error) { _runner.Fail(error); }
        }

        private async UniTaskVoid RunDialogueAsync(CancellationToken token)
        {
            _runner.SetOverlayVisible(false);
            try
            {
                var ctx = _runner.Context;
                DialogueResult result = dialogue
                    ? await DialogueManager.Instance.PlayAsync(dialogue, ctx?.Variables, ctx?.OnDialogueEvent, token)
                    : await DialogueManager.Instance.PlayAsync(dialogueAddress.Value, ctx?.Variables, ctx?.OnDialogueEvent, token);

                if (token.IsCancellationRequested || _runner == null || _runner.IsStopping) return;
                if (result == DialogueResult.Completed)
                {
                    _runner.Progress();
                    _complete = true;
                }
                else
                {
                    _runner.RequestStop(GuideResult.Failed);
                }
            }
            catch (Exception error)
            {
                if (!token.IsCancellationRequested && _runner != null) _runner.Fail(error);
            }
            finally
            {
                if (_runner != null && !_runner.IsStopping) _runner.SetOverlayVisible(true);
            }
        }

        public override GuideTaskStatus OnUpdate()
        {
            if (_runner == null || _runner.IsStopping) return GuideTaskStatus.Failure;
            return _complete ? GuideTaskStatus.Success : GuideTaskStatus.Running;
        }

        public override void OnEnd()
        {
            if (_cts != null)
            {
                _cts.Cancel();
                _cts.Dispose();
                _cts = null;
            }
            if (_runner != null && !_runner.IsStopping) _runner.SetOverlayVisible(true);
            _view?.Clear(this);
            _view = null;
        }
    }
}
