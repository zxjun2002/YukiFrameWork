using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Yuki.Guide
{
    [Serializable]
    public sealed class CheckKeyCondition : ICondition
    {
        [SerializeField] private string key;

        public string Key => key;
        public string Desc => string.IsNullOrWhiteSpace(key) ? "CheckKey" : $"CheckKey ({key})";

        public bool CanRun(GuideContext context) => context != null && context.Check(key);
    }

    [Serializable]
    public sealed class CheckSceneCondition : ICondition
    {
        [SerializeField] private string sceneName;

        public string SceneName => sceneName;
        public string Desc => string.IsNullOrWhiteSpace(sceneName) ? "CheckScene" : $"CheckScene ({sceneName})";

        public bool CanRun(GuideContext context) =>
            !string.IsNullOrEmpty(sceneName) && SceneManager.GetActiveScene().name == sceneName;
    }

    [Serializable]
    public sealed class CheckTutorialCompletedCondition : ICondition
    {
        [SerializeField] private string tutorialKey;
        [SerializeField] private bool expected = true;

        public string TutorialKey => tutorialKey;
        public bool Expected => expected;
        public string Desc => string.IsNullOrWhiteSpace(tutorialKey)
            ? "CheckTutorialCompleted"
            : $"CheckTutorialCompleted ({tutorialKey}: {expected})";

        public bool CanRun(GuideContext context) =>
            !string.IsNullOrEmpty(tutorialKey) &&
            TutorialManager.Instance &&
            TutorialManager.Instance.IsCompleted(tutorialKey) == expected;
    }
}
