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
        [SerializeField, Min(0f)] private float skipAfterSeconds = 15f;
        [SerializeField] private List<TutorialCondition> beforeConditions = new();
        [SerializeField] private List<TutorialCondition> runtimeConditions = new();

        public ExternalBehaviorTree Tree => tree;
        public GuideMode Mode => mode;
        public float SkipAfterSeconds => skipAfterSeconds;
        public IReadOnlyList<TutorialCondition> BeforeConditions => beforeConditions;
        public IReadOnlyList<TutorialCondition> RuntimeConditions => runtimeConditions;
    }
}
