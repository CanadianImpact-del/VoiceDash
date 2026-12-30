using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;

namespace VoiceDash.App.Tests;

/// <summary>
/// Which of VoiceDash's own types use which. That's read from the compiled program, which can't be fooled by names. What's inside
/// a type, or made by the compiler for it, counts as that type.
/// </summary>
internal static class TypeUse
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
    private static readonly Dictionary<short, OpCode> Codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (OpCode)f.GetValue(null)!).ToDictionary(c => c.Value);

    /// <summary>The types at the top level, each with all that's inside it.</summary>
    public static ILookup<Type, Type> Own { get; } = new[] { typeof(CommandCenter).Assembly, typeof(Core.CommandParser).Assembly }.SelectMany(a => a.GetTypes()).Where(t => Outer(t) is not null).ToLookup(t => Outer(t)!);

    /// <summary>Their source text, all parts of one together.</summary>
    public static ILookup<string, string> Source { get; } = Directory.EnumerateFiles(Path.Combine(TestData.Repository, "src"), "*.cs", SearchOption.AllDirectories)
        .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")).SelectMany(f => TypesIn(File.ReadAllLines(f))).ToLookup(t => t.Name, t => t.Text);

    // The compiler puts the value of a constant in its place, so whose it was is only in the source text.
    private static readonly Dictionary<string, Type> ByConstant = Own.Select(o => o.Key).Where(t => !t.IsEnum)
        .SelectMany(t => t.GetFields(All).Where(f => f.IsLiteral).Select(f => (Name: $"{t.Name}.{f.Name}", Type: t))).ToDictionary(c => c.Name, c => c.Type);

    /// <summary>What each type mentions, in what it is or in what it does.</summary>
    public static IReadOnlyDictionary<Type, HashSet<Type>> Uses { get; } = Own.ToDictionary(o => o.Key,
        o => o.SelectMany(Mentions).SelectMany(Parts).Select(Outer).OfType<Type>().Concat(Constants(o.Key)).Where(t => t != o.Key).ToHashSet());

    private static Type? Outer(Type type)
    {
        while (type.DeclaringType is { } outer) type = outer;
        return type.Namespace?.StartsWith("VoiceDash.", StringComparison.Ordinal) == true && !type.Name.StartsWith('<') ? type : null;
    }

    public static bool IsOwn(Type type) => Outer(type) is not null;

    /// <summary>List&lt;Skill[]&gt; is about lists and about skills.</summary>
    private static IEnumerable<Type> Parts(Type? type) => type switch
    {
        null => [],
        { HasElementType: true } => Parts(type.GetElementType()),
        { IsGenericType: true } => type.GetGenericArguments().SelectMany(Parts).Append(type.GetGenericTypeDefinition()),
        _ => [type],
    };

    public static IEnumerable<MethodBase> Methods(Type type) => type.GetMethods(All).Cast<MethodBase>().Concat(type.GetConstructors(All));

    private static IEnumerable<Type?> Mentions(Type type)
    {
        yield return type.BaseType;
        foreach (var i in type.GetInterfaces()) yield return i;
        foreach (var field in type.GetFields(All)) yield return field.FieldType;
        foreach (var method in Methods(type))
        {
            foreach (var parameter in method.GetParameters()) yield return parameter.ParameterType;
            if (method is MethodInfo m) yield return m.ReturnType;
            foreach (var local in method.GetMethodBody()?.LocalVariables ?? []) yield return local.LocalType;
            foreach (var (_, member) in Members(method))
            {
                yield return member as Type ?? member.DeclaringType;
                if (member is MethodInfo { IsGenericMethod: true } generic) foreach (var argument in generic.GetGenericArguments()) yield return argument;
            }
        }
    }

    /// <summary>The types, methods and fields that a method's instructions name.</summary>
    public static IEnumerable<(OpCode Does, MemberInfo Member)> Members(MethodBase method)
    {
        if (method.GetMethodBody()?.GetILAsByteArray() is not { } il) yield break;
        var ofType = method.DeclaringType is { IsGenericType: true } t ? t.GetGenericArguments() : null;
        var ofMethod = method.IsGenericMethod ? method.GetGenericArguments() : null;
        for (int at = 0; at < il.Length;)
        {
            var code = Codes[il[at] == 0xFE ? BitConverter.ToInt16([il[at + 1], il[at]]) : il[at]];
            at += code.Size;
            if (code.OperandType is OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineType or OperandType.InlineTok)
                yield return (code, method.Module.ResolveMember(BitConverter.ToInt32(il, at), ofType, ofMethod)!);
            at += code.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, at),
                _ => 4,
            };
        }
    }

    private static IEnumerable<Type> Constants(Type type) =>
        Source[type.Name].SelectMany(text => Regex.Matches(text, @"\b[A-Z]\w*\.[A-Z]\w*").Select(m => ByConstant.GetValueOrDefault(m.Value)).OfType<Type>());

    /// <summary>Every type starts at the margin. It ends with a brace at the margin, on the line it starts on, or with a semicolon when it has no braces.</summary>
    private static IEnumerable<(string Name, string Text)> TypesIn(string[] lines)
    {
        for (int i = 0; i < lines.Length; i++)
        {
            if (Regex.Match(lines[i], @"^(?:(?:public|internal|static|sealed|abstract|partial|readonly) )*(?:class|record struct|record|struct|interface|enum|delegate \S+) (\w+)") is not { Success: true } type) continue;
            int from = i;
            if (!lines[i].Contains('{') || lines[i].Count(c => c == '{') != lines[i].Count(c => c == '}'))
                while (!lines[i].StartsWith('}') && !(lines[i].EndsWith(';') && !lines[from..i].Contains("{"))) i++;
            yield return (type.Groups[1].Value, string.Join('\n', lines[from..(i + 1)]));
        }
    }

    /// <summary>Groups of types that all need each other, directly or by way of the others.</summary>
    public static List<List<Type>> Circles()
    {
        var found = new List<List<Type>>();
        Dictionary<Type, int> number = [], lowest = [];
        var open = new Stack<Type>();
        void Visit(Type type) // the way Tarjan found
        {
            number[type] = lowest[type] = number.Count;
            open.Push(type);
            foreach (var next in Uses[type])
                if (!number.ContainsKey(next)) { Visit(next); lowest[type] = Math.Min(lowest[type], lowest[next]); }
                else if (open.Contains(next)) lowest[type] = Math.Min(lowest[type], number[next]);
            if (lowest[type] != number[type]) return;
            var circle = new List<Type>();
            do circle.Add(open.Pop()); while (circle[^1] != type);
            if (circle.Count > 1) found.Add(circle);
        }
        foreach (var type in Uses.Keys) if (!number.ContainsKey(type)) Visit(type);
        return found;
    }
}
