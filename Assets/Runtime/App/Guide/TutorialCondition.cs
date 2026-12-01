using UnityEngine;

namespace Yuki.Guide
{
    [CreateAssetMenu(menuName = "Yuki/Tutorial Condition", fileName = "TutorialCondition")]
    public sealed class TutorialCondition : ScriptableObject, ICondition
    {
        [SerializeField] private string key;

        public string Key => key;
        public bool CanRun(GuideContext context) => context.Check(key);
    }
}
