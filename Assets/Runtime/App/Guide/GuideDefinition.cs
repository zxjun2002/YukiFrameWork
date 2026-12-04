using System.Collections.Generic;
using BehaviorDesigner.Runtime;
using Sirenix.OdinInspector;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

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
        [SerializeField, LabelText("外部行为树")]
        private ExternalBehaviorTree tree;

        [SerializeField, LabelText("引导模式")]
        private GuideMode mode;

        [SerializeReference]
        [LabelText("执行条件")]
#if UNITY_EDITOR
        [ListDrawerSettings(OnBeginListElementGUI = nameof(DrawBeforeConditionDesc))]
#endif
        private List<ICondition> beforeConditions = new();

        [SerializeReference]
        [LabelText("运行时条件")]
#if UNITY_EDITOR
        [ListDrawerSettings(OnBeginListElementGUI = nameof(DrawRuntimeConditionDesc))]
#endif
        private List<ICondition> runtimeConditions = new();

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

#if UNITY_EDITOR
        private void DrawBeforeConditionDesc(int index)
        {
            if (beforeConditions == null || index < 0 || index >= beforeConditions.Count) return;
            var condition = beforeConditions[index];
            if (condition != null) GUILayout.Label(condition.Desc);
        }

        private void DrawRuntimeConditionDesc(int index)
        {
            if (runtimeConditions == null || index < 0 || index >= runtimeConditions.Count) return;
            var condition = runtimeConditions[index];
            if (condition != null) GUILayout.Label(condition.Desc);
        }

        [Button("Save Config")]
        private void SaveConfig()
        {
            EditorUtility.SetDirty(this);
            AssetDatabase.SaveAssets();
        }
#endif
    }
}
