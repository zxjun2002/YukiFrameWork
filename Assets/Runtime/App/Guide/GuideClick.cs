using System;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;
using UnityEngine.Scripting;
using UnityEngine.UI;
using BDAction = BehaviorDesigner.Runtime.Tasks.Action;
using GuideTaskStatus = BehaviorDesigner.Runtime.Tasks.TaskStatus;

namespace Yuki.Guide
{
    [Preserve, TaskCategory("Yuki/Guide"), TaskName("Guide Click")]
    public sealed class GuideClick : BDAction
    {
        public SharedString targetKey;
        public SharedString hint;

        private TutorialManager _runner;
        private GuideView _view;
        private Button _target;
        private bool _clicked;

        public override void OnStart()
        {
            _runner = Owner.GetComponentInParent<TutorialManager>();
            _clicked = false;
        }

        public override GuideTaskStatus OnUpdate()
        {
            if (_runner == null || _runner.IsStopping) return GuideTaskStatus.Failure;
            if (_clicked) return GuideTaskStatus.Success;
            try
            {
                var target = _runner.Context.ResolveTarget(targetKey?.Value);
                if (!target || !target.isActiveAndEnabled || !target.IsInteractable()) target = null;
                if (_target != target)
                {
                    if (_target) _target.onClick.RemoveListener(OnClick);
                    _target = target;
                    if (_target && !_runner.IsWeak) _target.onClick.AddListener(OnClick);
                }
                _view ??= _runner.GetView();
                _view.ShowClick(this, _target, hint?.Value);
                return GuideTaskStatus.Running;
            }
            catch (Exception error) { _runner.Fail(error); return GuideTaskStatus.Failure; }
        }

        private void OnClick()
        {
            if (_clicked || _runner.IsStopping) return;
            _clicked = true;
            _runner.Progress();
            _view.Clear(this);
            _view.Refresh(_runner.CanSkip);
        }

        public override void OnEnd()
        {
            if (_target) _target.onClick.RemoveListener(OnClick);
            _target = null;
            _view?.Clear(this);
            _view = null;
        }
    }
}
