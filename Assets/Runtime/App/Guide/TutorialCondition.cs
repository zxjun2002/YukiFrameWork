using UnityEngine;

namespace Yuki.Guide
{
    [CreateAssetMenu(menuName = "Yuki/Tutorial Condition", fileName = "TutorialCondition")]
    public sealed class TutorialCondition : ScriptableObject
    {
        [SerializeField] private string key;

        public string Key => key;
        internal bool Evaluate(GuideContext context) => context.Check(key);
    }
}
