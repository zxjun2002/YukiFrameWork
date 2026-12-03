using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

internal sealed partial class UGUIScriptGeneratorContext
{
    internal const string BINDER_FILE_MARKER = "// UGUI_BINDER_GENERATED: 仅包含自动绑定代码，请勿手动修改。";

    internal Dictionary<string, string> BuildGeneratedScripts(
        string folderPath,
        string className,
        List<UIElement> elements)
    {
        var scripts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        string binderClassName = UGUIBindingAccess.BinderClassName(className);
        string interfaceName = UGUIBindingAccess.EventsInterfaceName(className);
        string binderPath = Path.Combine(folderPath, binderClassName + ".cs");
        string panelPath = Path.Combine(folderPath, className + ".cs");
        string eventsPath = Path.Combine(folderPath, className + ".Events.cs");

        // 1) 始终生成/覆写独立 Binder 脚本（含事件接口 I{ClassName}Events）
        scripts[binderPath] = GenerateBinderFileFullText(className, elements);

        bool hasEnabledEvents = elements.Any(e => e != null && e.uiObject != null && e.events.Any(ev => ev.enabled));

        // 2) 新建面板：首次生成干净主逻辑骨架 + 独立 Events 文件
        if (!File.Exists(panelPath))
        {
            scripts[panelPath] = GeneratePanelScriptContent(className);
            string eventsSource = GenerateEventsFileSkeleton(className);
            string stubs = BuildMissingExplicitEventStubs(interfaceName, "", elements);
            eventsSource = UGUIScriptGeneratorSource.AppendMembers(eventsSource, className, stubs);
            scripts[eventsPath] = eventsSource;
            return scripts;
        }

        // 3) 已有面板：若老面板尚未带 partial 或仍继承非泛型 BasePanel，则仅定点升级类声明头，绝不触碰业务代码
        string mainSource = File.ReadAllText(panelPath);
        string upgradedMain = UGUIScriptGeneratorSource.EnsurePartialAndBinderBase(mainSource, className, binderClassName);
        if (upgradedMain != mainSource)
            scripts[panelPath] = upgradedMain;

        // 4) 统一在 {ClassName}.Events.cs 中增量维护显式接口实现
        string existingProjectCode = CollectPanelPartialSources(folderPath, className);
        bool eventsFileExists = File.Exists(eventsPath);
        if (eventsFileExists || hasEnabledEvents)
        {
            string eventsSource = eventsFileExists ? File.ReadAllText(eventsPath) : GenerateEventsFileSkeleton(className);
            bool interfaceAlreadyDeclared = Directory.Exists(folderPath) &&
                Directory.GetFiles(folderPath, "*.cs")
                    .Where(path => IsPanelPartialCandidate(path, className))
                    .Any(path => UGUIScriptGeneratorSource.ImplementsInterface(File.ReadAllText(path), className, interfaceName));

            if (!interfaceAlreadyDeclared)
                eventsSource = UGUIScriptGeneratorSource.EnsureInterfaceImplemented(eventsSource, className, interfaceName);

            string missingStubs = BuildMissingExplicitEventStubs(interfaceName, existingProjectCode, elements);
            eventsSource = UGUIScriptGeneratorSource.AppendMembers(eventsSource, className, missingStubs);
            scripts[eventsPath] = eventsSource;
        }

        return scripts;
    }

    private static bool IsPanelPartialCandidate(string filePath, string className)
    {
        string fileName = Path.GetFileName(filePath);
        if (string.Equals(fileName, UGUIBindingAccess.BinderClassName(className) + ".cs", StringComparison.OrdinalIgnoreCase))
            return false;
        if (string.Equals(fileName, className + ".Bind.cs", StringComparison.OrdinalIgnoreCase))
            return false;
        if (string.Equals(fileName, className + ".View.cs", StringComparison.OrdinalIgnoreCase))
            return false;
        return true;
    }

    private static string CollectPanelPartialSources(string folderPath, string className)
    {
        if (!Directory.Exists(folderPath)) return "";
        return string.Join("\n", Directory.GetFiles(folderPath, "*.cs")
            .Where(path => IsPanelPartialCandidate(path, className))
            .Select(File.ReadAllText));
    }

    internal static string BuildMissingExplicitEventStubs(string interfaceName, string existingPanelCode, List<UIElement> elements)
    {
        var sb = new StringBuilder();
        var emitted = new HashSet<string>(StringComparer.Ordinal);

        foreach (var e in elements)
        {
            if (e == null || e.uiObject == null) continue;
            foreach (var callback in e.events.Where(c => c.enabled))
            {
                var descriptor = GetEventDescriptor(e, callback);
                if (!emitted.Add(callback.methodName)) continue;
                if (UGUIScriptGeneratorSource.ContainsInterfaceMethod(existingPanelCode, interfaceName, callback.methodName))
                    continue;

                if (sb.Length > 0) sb.AppendLine();
                sb.AppendLine($"        void {interfaceName}.{callback.methodName}({descriptor.Parameters})");
                sb.AppendLine("        {");
                sb.AppendLine("            // TODO: Add your logic here");
                sb.AppendLine("        }");
            }
        }

        return sb.ToString();
    }

    internal static UGUIEventDescriptor GetEventDescriptor(UIElement element, UGUIEventBinding callback)
    {
        var descriptor = UGUIScriptGeneratorEvents.GetEvents(GetSelectedComponentTypeFromObject(element))
            .FirstOrDefault(candidate => candidate.name == callback.eventName);
        if (descriptor == null)
            throw new InvalidOperationException($"{element.fieldName} 不再提供事件 {callback.eventName}，请取消该监听后重试。");
        return descriptor;
    }

    internal string GenerateBinderFileFullText(string className, List<UIElement> elements)
    {
        string binderClassName = UGUIBindingAccess.BinderClassName(className);
        string interfaceName = UGUIBindingAccess.EventsInterfaceName(className);

        var fields = elements
            .Where(element => element != null && element.uiObject != null)
            .Select(element => new { Element = element, Type = GetSelectedComponentTypeFromObject(element) })
            .ToList();

        var namespaces = new SortedSet<string>(StringComparer.Ordinal) { "UnityEngine", "UnityEngine.UI" };
        foreach (var field in fields)
        {
            if (field.Type == null)
                throw new InvalidOperationException($"{field.Element.uiObject.name} 缺少组件 {field.Element.selectedComponentType}。");
            namespaces.UnionWith(UGUIScriptGeneratorEvents.TypeNamespaces(field.Type));
        }

        var enabledBindings = new List<(UIElement Element, UGUIEventBinding Binding, UGUIEventDescriptor Descriptor)>();
        foreach (var field in fields)
        {
            foreach (var callback in field.Element.events.Where(c => c.enabled))
            {
                var descriptor = GetEventDescriptor(field.Element, callback);
                enabledBindings.Add((field.Element, callback, descriptor));
            }
        }

        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated>");
        sb.AppendLine(BINDER_FILE_MARKER);
        sb.AppendLine("// </auto-generated>");
        foreach (string ns in namespaces)
            sb.AppendLine($"using {ns};");
        sb.AppendLine();

        bool hasNs = !string.IsNullOrEmpty(NameSpaceName);
        string indent = hasNs ? "    " : "";
        if (hasNs)
        {
            sb.AppendLine($"namespace {NameSpaceName}");
            sb.AppendLine("{");
        }

        // 事件契约接口
        sb.AppendLine($"{indent}public interface {interfaceName}");
        sb.AppendLine($"{indent}{{");
        var emittedInterfaceMethods = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in enabledBindings)
        {
            if (!emittedInterfaceMethods.Add(item.Binding.methodName)) continue;
            sb.AppendLine($"{indent}    void {item.Binding.methodName}({item.Descriptor.Parameters});");
        }
        sb.AppendLine($"{indent}}}");
        sb.AppendLine();

        // 独立 Binder 组件
        sb.AppendLine($"{indent}[DisallowMultipleComponent]");
        sb.AppendLine($"{indent}public sealed class {binderClassName} : UIBinderBase");
        sb.AppendLine($"{indent}{{");

        foreach (var field in fields)
        {
            bool shortName = UGUIScriptGeneratorEvents.CanUseShortTypeName(field.Type, namespaces, NameSpaceName, binderClassName);
            string componentType = UGUIScriptGeneratorEvents.TypeName(field.Type, shortName);
            string backingField = UGUIBindingAccess.SerializedFieldName(field.Element.fieldName);
            sb.AppendLine($"{indent}    [SerializeField] private {componentType} {backingField};");
        }

        if (fields.Count > 0) sb.AppendLine();

        foreach (var field in fields)
        {
            bool shortName = UGUIScriptGeneratorEvents.CanUseShortTypeName(field.Type, namespaces, NameSpaceName, binderClassName);
            string componentType = UGUIScriptGeneratorEvents.TypeName(field.Type, shortName);
            string backingField = UGUIBindingAccess.SerializedFieldName(field.Element.fieldName);
            sb.AppendLine($"{indent}    public {componentType} {field.Element.fieldName} => {backingField};");
        }

        sb.AppendLine();
        if (enabledBindings.Count > 0)
        {
            sb.AppendLine($"{indent}    private {interfaceName} _events;");
            sb.AppendLine();
        }

        sb.AppendLine($"{indent}    protected override void OnBind(BasePanel panel)");
        sb.AppendLine($"{indent}    {{");
        if (enabledBindings.Count > 0)
        {
            sb.AppendLine($"{indent}        _events = panel as {interfaceName};");
            sb.AppendLine($"{indent}        if (_events == null)");
            sb.AppendLine($"{indent}        {{");
            sb.AppendLine($"{indent}            Debug.LogError($\"[{{nameof({binderClassName})}}] {{panel?.GetType().Name}} 未实现 {{nameof({interfaceName})}}，无法绑定 UI 事件。\", this);");
            sb.AppendLine($"{indent}            return;");
            sb.AppendLine($"{indent}        }}");
            sb.AppendLine();
            foreach (var item in enabledBindings)
            {
                string backingField = UGUIBindingAccess.SerializedFieldName(item.Element.fieldName);
                sb.AppendLine($"{indent}        if ({backingField} != null) {backingField}.{item.Binding.eventName}?.AddListener(Handle_{item.Binding.methodName});");
            }
        }
        sb.AppendLine($"{indent}    }}");
        sb.AppendLine();

        sb.AppendLine($"{indent}    protected override void OnUnbind()");
        sb.AppendLine($"{indent}    {{");
        if (enabledBindings.Count > 0)
        {
            foreach (var item in enabledBindings)
            {
                string backingField = UGUIBindingAccess.SerializedFieldName(item.Element.fieldName);
                sb.AppendLine($"{indent}        if ({backingField} != null) {backingField}.{item.Binding.eventName}?.RemoveListener(Handle_{item.Binding.methodName});");
            }
            sb.AppendLine($"{indent}        _events = null;");
        }
        sb.AppendLine($"{indent}    }}");

        if (enabledBindings.Count > 0)
        {
            var emittedHandlers = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in enabledBindings)
            {
                if (!emittedHandlers.Add(item.Binding.methodName)) continue;
                string callArgs = string.Join(", ", item.Descriptor.argumentTypes.Select((_, idx) => $"value{idx}"));
                sb.AppendLine();
                sb.AppendLine($"{indent}    private void Handle_{item.Binding.methodName}({item.Descriptor.Parameters}) => _events?.{item.Binding.methodName}({callArgs});");
            }
        }

        sb.AppendLine($"{indent}}}");
        if (hasNs) sb.AppendLine("}");
        return sb.ToString();
    }

    internal string GeneratePanelScriptContent(string className)
    {
        string binderClassName = UGUIBindingAccess.BinderClassName(className);
        var sb = new StringBuilder();
        sb.AppendLine("using UnityEngine;");
        sb.AppendLine();
        bool hasNs = !string.IsNullOrEmpty(NameSpaceName);
        string indent = hasNs ? "    " : "";
        if (hasNs)
        {
            sb.AppendLine($"namespace {NameSpaceName}");
            sb.AppendLine("{");
        }
        sb.AppendLine($"{indent}public partial class {className} : BasePanel<{binderClassName}>");
        sb.AppendLine($"{indent}{{");
        sb.AppendLine($"{indent}    #region 生命周期");
        sb.AppendLine($"{indent}    public override void OnShow(BasePanelArg arg = null)");
        sb.AppendLine($"{indent}    {{");
        sb.AppendLine($"{indent}        base.OnShow(arg);");
        sb.AppendLine($"{indent}    }}");
        sb.AppendLine();
        sb.AppendLine($"{indent}    public override void OnClose()");
        sb.AppendLine($"{indent}    {{");
        sb.AppendLine($"{indent}        base.OnClose();");
        sb.AppendLine($"{indent}    }}");
        sb.AppendLine($"{indent}    #endregion");
        sb.AppendLine($"{indent}}}");
        if (hasNs) sb.AppendLine("}");
        return sb.ToString();
    }

    internal string GenerateEventsFileSkeleton(string className)
    {
        string interfaceName = UGUIBindingAccess.EventsInterfaceName(className);
        var sb = new StringBuilder();
        bool hasNs = !string.IsNullOrEmpty(NameSpaceName);
        string indent = hasNs ? "    " : "";
        if (hasNs)
        {
            sb.AppendLine($"namespace {NameSpaceName}");
            sb.AppendLine("{");
        }
        sb.AppendLine($"{indent}public partial class {className} : {interfaceName}");
        sb.AppendLine($"{indent}{{");
        sb.AppendLine($"{indent}}}");
        if (hasNs) sb.AppendLine("}");
        return sb.ToString();
    }
}
