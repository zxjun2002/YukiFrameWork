using System.Collections.Generic;
using BehaviorDesigner.Runtime;
using UnityEngine;

namespace Yuki.Guide
{
    public enum GuideMode { Forced, Weak }

    public enum GuideResult
    {
        Completed, Skipped, PreconditionFailed, ConditionLost, PlayerInterrupted, Cancelled, Failed, Busy
    }

    [CreateAssetMenu(menuName = "Yuki/Guide", fileName = "Guide")]
    public sealed class GuideDefinition : ScriptableObject
    {
        [SerializeField] private ExternalBehaviorTree tree;
        [SerializeField] private GuideMode mode;
        [SerializeReference] private List<ICondition> beforeConditions = new();
        [SerializeReference] private List<ICondition> runtimeConditions = new();

        public string TutorialKey => name;
        public ExternalBehaviorTree Tree => tree;
        public GuideMode Mode => mode;
        public IReadOnlyList<ICondition> BeforeConditions => beforeConditions;
        public IReadOnlyList<ICondition> RuntimeConditions => runtimeConditions;

        public bool CanExecute(GuideContext context) =>
            Evaluate(beforeConditions, context) && Evaluate(runtimeConditions, context);

        public bool IsRuntimeValid(GuideContext context) =>
            Evaluate(runtimeConditions, context);

        private static bool Evaluate(IReadOnlyList<ICondition> conditions, GuideContext context)
        {
            if (conditions == null) return true;
            for (int i = 0; i < conditions.Count; i++)
            {
                var condition = conditions[i];
                if (condition == null || !condition.CanRun(context)) return false;
            }
            return true;
        }
    }
}
