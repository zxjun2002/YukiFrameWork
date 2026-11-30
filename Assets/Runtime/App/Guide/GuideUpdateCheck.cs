using System;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;
using UnityEngine.Scripting;
using GuideTaskStatus = BehaviorDesigner.Runtime.Tasks.TaskStatus;

namespace Yuki.Guide
{
    [Preserve, TaskCategory("Yuki/Guide/Legacy"), TaskName("Check During Update")]
    [TaskDescription("Compatibility node for existing trees. Configure new conditions on the guide definition.")]
    public sealed class GuideUpdateCheck : Conditional
    {
        public SharedString conditionKey;

        public override GuideTaskStatus OnUpdate()
        {
            var runner = Owner.GetComponentInParent<TutorialManager>();
            if (runner == null || runner.IsStopping) return GuideTaskStatus.Failure;
            try
            {
                return runner.WatchCondition(conditionKey?.Value) ? GuideTaskStatus.Success : GuideTaskStatus.Failure;
            }
            catch (Exception error) { runner.Fail(error); return GuideTaskStatus.Failure; }
        }
    }
}
