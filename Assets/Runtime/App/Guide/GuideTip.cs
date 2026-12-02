using System;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;
using UnityEngine;
using UnityEngine.Scripting;
using BDAction = BehaviorDesigner.Runtime.Tasks.Action;
using GuideTaskStatus = BehaviorDesigner.Runtime.Tasks.TaskStatus;

namespace Yuki.Guide
{
    [Preserve, TaskCategory("Yuki/Guide"), TaskName("Guide Tip")]
    public sealed class GuideTip : BDAction
    {
        public SharedString speaker;
        public Sprite portrait;
        public SharedString text;

        private TutorialManager _runner;
        private GuideView _view;
        private bool _continued;

        public override void OnStart()
        {
            _runner = Owner.GetComponentInParent<TutorialManager>();
            _continued = false;
            if (_runner == null || _runner.IsStopping) return;
            try
            {
                _view = _runner.GetView();
                if (_runner.IsWeak)
                {
                    _view.ShowClick(this, null, text?.Value);
                    return;
                }
                _view.ShowTip(this, speaker?.Value, portrait, text?.Value, OnContinue);
            }
            catch (Exception error) { _runner.Fail(error); }
        }

        public override GuideTaskStatus OnUpdate()
        {
            if (_runner == null || _runner.IsStopping) return GuideTaskStatus.Failure;
            return _continued ? GuideTaskStatus.Success : GuideTaskStatus.Running;
        }

        private void OnContinue()
        {
            if (_continued || _runner == null || _runner.IsStopping) return;
            _continued = true;
            _runner.Progress();
            _view?.Clear(this);
            _view?.Refresh(_runner.CanSkip);
        }

        public override void OnEnd()
        {
            _view?.Clear(this);
            _view = null;
        }
    }
}
