using System;
using System.Collections.Generic;
using DialogueEditor;
using UnityEngine.UI;

namespace Yuki.Guide
{
    public sealed class GuideContext
    {
        private readonly Dictionary<string, Func<Button>> _targets = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Func<bool>> _conditions = new(StringComparer.Ordinal);

        public DialogueBinding DialogueBindings { get; } = new();

        public GuideContext BindTarget(string key, Func<Button> resolve)
        {
            _targets.Add(key, resolve ?? throw new ArgumentNullException(nameof(resolve)));
            return this;
        }

        public GuideContext BindCondition(string key, Func<bool> evaluate)
        {
            _conditions.Add(key, evaluate ?? throw new ArgumentNullException(nameof(evaluate)));
            return this;
        }

        internal Button ResolveTarget(string key)
        {
            if (!string.IsNullOrEmpty(key) && _targets.TryGetValue(key, out var resolve)) return resolve();
            return null;
        }

        internal bool Check(string key)
        {
            return !string.IsNullOrEmpty(key) && _conditions.TryGetValue(key, out var evaluate) && evaluate();
        }
    }
}
