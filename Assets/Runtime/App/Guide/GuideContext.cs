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
            if (string.IsNullOrWhiteSpace(key))
                throw new ArgumentException("目标键不能为空。", nameof(key));
            _targets[key] = resolve ?? throw new ArgumentNullException(nameof(resolve));
            return this;
        }

        public GuideContext BindCondition(string key, Func<bool> evaluate)
        {
            if (string.IsNullOrWhiteSpace(key))
                throw new ArgumentException("条件键不能为空。", nameof(key));
            _conditions[key] = evaluate ?? throw new ArgumentNullException(nameof(evaluate));
            return this;
        }

        public Button ResolveTarget(string key)
        {
            if (!string.IsNullOrEmpty(key) && _targets.TryGetValue(key, out var resolve)) return resolve();
            return null;
        }

        public bool Check(string key)
        {
            return !string.IsNullOrEmpty(key) && _conditions.TryGetValue(key, out var evaluate) && evaluate();
        }
    }
}
