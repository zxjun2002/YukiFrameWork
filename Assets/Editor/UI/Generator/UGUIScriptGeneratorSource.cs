using System;
using System.Linq;
using System.Text.RegularExpressions;

// 只定位类和成员，不重新格式化用户代码。忽略注释和字符串中的大括号。
internal static class UGUIScriptGeneratorSource
{
    internal static Tuple<int, int> ClassBody(string source, string className)
    {
        string code = MaskNonCode(source);
        var declarations = Regex.Matches(code, @"\bclass\s+@?" + Regex.Escape(className) + @"\b");
        if (declarations.Count != 1)
            throw new InvalidOperationException($"无法唯一定位主类 {className}，请检查类声明。业务脚本未被覆盖。");
        int start = code.IndexOf('{', declarations[0].Index + declarations[0].Length);
        if (start < 0) throw new InvalidOperationException($"类 {className} 缺少开始大括号。");
        int depth = 1;
        for (int i = start + 1; i < code.Length; i++)
        {
            if (code[i] == '{') depth++;
            if (code[i] == '}' && --depth == 0) return Tuple.Create(start, i);
        }
        throw new InvalidOperationException($"类 {className} 的大括号未闭合，业务脚本未被覆盖。");
    }

    internal static bool IsPartialClass(string source, string className)
    {
        if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(className)) return false;
        string code = MaskNonCode(source);
        return Regex.IsMatch(code, @"\bpartial\s+class\s+@?" + Regex.Escape(className) + @"\b");
    }

    internal static string EnsurePartialAndBinderBase(string source, string className, string binderClassName)
    {
        if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(className)) return source;

        string result = source;

        // 1) 自动补全 partial 关键字（仅改类声明头，不触碰类体内业务代码）
        if (!IsPartialClass(result, className))
        {
            string code = MaskNonCode(result);
            var matches = Regex.Matches(code, @"\bclass\s+@?" + Regex.Escape(className) + @"\b");
            if (matches.Count != 1)
                throw new InvalidOperationException($"无法唯一定位主类 {className}，请检查类声明。业务脚本未被覆盖。");
            result = result.Insert(matches[0].Index, "partial ");
        }

        // 2) 若直接继承自非泛型 BasePanel，自动升级为 BasePanel<{binderClassName}>
        if (!string.IsNullOrEmpty(binderClassName))
        {
            string code = MaskNonCode(result);
            var match = Regex.Match(code, @"\bclass\s+@?" + Regex.Escape(className) + @"\b");
            if (match.Success)
            {
                int brace = code.IndexOf('{', match.Index + match.Length);
                if (brace > match.Index + match.Length)
                {
                    int headerStart = match.Index + match.Length;
                    string header = code.Substring(headerStart, brace - headerStart);
                    int colon = header.IndexOf(':');
                    if (colon >= 0)
                    {
                        string baseList = header.Substring(colon + 1);
                        var baseMatch = Regex.Match(baseList, @"\bBasePanel\b(?!\s*<)");
                        if (baseMatch.Success)
                        {
                            int replaceAt = headerStart + colon + 1 + baseMatch.Index;
                            result = result.Remove(replaceAt, baseMatch.Length)
                                .Insert(replaceAt, $"BasePanel<{binderClassName}>");
                        }
                    }
                }
            }
        }

        return result;
    }

    internal static bool ImplementsInterface(string source, string className, string interfaceName)
    {
        if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(className) || string.IsNullOrEmpty(interfaceName))
            return false;
        string code = MaskNonCode(source);
        var match = Regex.Match(code, @"\bclass\s+@?" + Regex.Escape(className) + @"\b");
        if (!match.Success) return false;
        int brace = code.IndexOf('{', match.Index + match.Length);
        if (brace < 0) return false;
        string header = code.Substring(match.Index + match.Length, brace - (match.Index + match.Length));
        int colon = header.IndexOf(':');
        if (colon < 0) return false;
        string baseList = header.Substring(colon + 1);
        return Regex.IsMatch(baseList, @"\b" + Regex.Escape(interfaceName) + @"\b");
    }

    internal static string EnsureInterfaceImplemented(string source, string className, string interfaceName)
    {
        if (ImplementsInterface(source, className, interfaceName)) return source;
        string code = MaskNonCode(source);
        var match = Regex.Match(code, @"\bclass\s+@?" + Regex.Escape(className) + @"\b");
        if (!match.Success)
            throw new InvalidOperationException($"无法定位类 {className}，请检查类声明。");
        int brace = code.IndexOf('{', match.Index + match.Length);
        if (brace < 0)
            throw new InvalidOperationException($"类 {className} 缺少开始大括号。");

        string header = code.Substring(match.Index + match.Length, brace - (match.Index + match.Length));
        int whereIndex = header.IndexOf("where", StringComparison.Ordinal);
        int insertRel = whereIndex >= 0 ? whereIndex : header.Length;
        int insertAbs = match.Index + match.Length + insertRel;
        while (insertAbs > match.Index + match.Length && char.IsWhiteSpace(source[insertAbs - 1]))
            insertAbs--;

        bool hasColon = header.Substring(0, insertRel).Contains(':');
        string addition = hasColon ? $", {interfaceName}" : $" : {interfaceName}";
        return source.Insert(insertAbs, addition);
    }

    internal static bool ContainsInterfaceMethod(string source, string interfaceName, string methodName)
    {
        if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(methodName)) return false;
        string code = MaskNonCode(source);
        // 显式接口实现：void IAUIPanelEvents.CheckBtn_Button_onClick(
        if (!string.IsNullOrEmpty(interfaceName) &&
            Regex.IsMatch(code, @"\bvoid\s+(?:[\w\.]+\.)?@?" + Regex.Escape(interfaceName) + @"\s*\.\s*@?" + Regex.Escape(methodName) + @"\s*\("))
            return true;
        // 隐式接口实现：public void CheckBtn_Button_onClick(
        return Regex.IsMatch(code, @"\bpublic\s+(?:(?:virtual|override|sealed|async|new)\s+)*void\s+@?" + Regex.Escape(methodName) + @"\s*\(");
    }

    internal static string AppendMembers(string source, string className, string members)
    {
        if (string.IsNullOrWhiteSpace(members)) return source;
        var body = ClassBody(source, className);
        int lineStart = source.LastIndexOf('\n', body.Item2 - 1) + 1;
        int insertAt = string.IsNullOrWhiteSpace(source.Substring(lineStart, body.Item2 - lineStart)) ? lineStart : body.Item2;
        string prefix = insertAt > 0 && source[insertAt - 1] == '\n' ? "" : "\n";
        return source.Insert(insertAt, prefix + "\n" + members.Trim('\r', '\n') + "\n");
    }

    internal static string MaskNonCode(string source)
    {
        char[] code = source.ToCharArray();
        for (int i = 0; i < source.Length;)
        {
            int end = SkipLiteralOrComment(source, i);
            if (end == i) { i++; continue; }
            for (int j = i; j < end; j++)
                if (code[j] != '\r' && code[j] != '\n') code[j] = ' ';
            i = end;
        }
        return new string(code);
    }

    private static int SkipLiteralOrComment(string source, int index)
    {
        if (source[index] == '#')
        {
            int lineStart = source.LastIndexOf('\n', index) + 1;
            if (source.Substring(lineStart, index - lineStart).All(char.IsWhiteSpace))
            {
                int end = source.IndexOf('\n', index + 1);
                return end < 0 ? source.Length : end;
            }
        }
        if (source[index] == '/' && index + 1 < source.Length)
        {
            if (source[index + 1] == '/')
            {
                int end = source.IndexOf('\n', index + 2);
                return end < 0 ? source.Length : end;
            }
            if (source[index + 1] == '*')
            {
                int end = source.IndexOf("*/", index + 2, StringComparison.Ordinal);
                if (end < 0) throw new InvalidOperationException("业务代码存在未闭合的注释。");
                return end + 2;
            }
        }

        int quote = index;
        while (quote < source.Length && quote - index < 2 && (source[quote] == '$' || source[quote] == '@')) quote++;
        if (quote >= source.Length || (source[quote] != '"' && (quote != index || source[quote] != '\''))) return index;
        bool character = source[quote] == '\'';
        bool verbatim = source.Substring(index, quote - index).Contains('@');
        bool interpolated = source.Substring(index, quote - index).Contains('$');
        for (int i = quote + 1; i < source.Length; i++)
        {
            if (!verbatim && source[i] == '\\') { i++; continue; }
            if (source[i] == (character ? '\'' : '"'))
            {
                if (verbatim && i + 1 < source.Length && source[i + 1] == '"') { i++; continue; }
                return i + 1;
            }
            if (interpolated && source[i] == '{')
            {
                if (i + 1 < source.Length && source[i + 1] == '{') { i++; continue; }
                i = SkipInterpolation(source, i + 1);
            }
        }
        throw new InvalidOperationException("业务代码存在未闭合的字符串或字符。");
    }

    private static int SkipInterpolation(string source, int index)
    {
        int depth = 1;
        for (int i = index; i < source.Length; i++)
        {
            int end = SkipLiteralOrComment(source, i);
            if (end > i) { i = end - 1; continue; }
            if (source[i] == '{') depth++;
            if (source[i] == '}' && --depth == 0) return i;
        }
        throw new InvalidOperationException("业务代码存在未闭合的字符串插值。");
    }
}
