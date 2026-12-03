using System;
using System.Collections.Generic;
using UnityEngine;

// 只供编辑器生成代码使用；不参与运行时事件分发。
// GUID 仅保存在此配置中维护稳定身份，不写入 C# 源码；也不持久化临时会话/场景实例 ID，避免多人协作产生脏 diff。
public sealed class UGUIScriptGeneratorBindings : ScriptableObject
{
    public const int CurrentVersion = 2;

    public string panelTypeName;
    public string binderTypeName;
    public int version;
    public bool needsGeneration;
    public List<Entry> entries = new List<Entry>();

    [Serializable]
    public sealed class Entry
    {
        public string key;
        public string fieldName;
        public string componentType;
        public string lastHierarchyPath;
        public string lastObjectName;
        public bool active = true;
        public bool pendingReference;
        public List<UGUIEventBinding> events = new List<UGUIEventBinding>();
    }
}

[Serializable]
public sealed class UGUIEventBinding
{
    public string eventName;
    public string methodName;
    public bool enabled = true;

    public UGUIEventBinding Copy() => new UGUIEventBinding
    {
        eventName = eventName,
        methodName = methodName,
        enabled = enabled
    };
}
