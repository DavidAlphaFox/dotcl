// ============================================================================
// LispString.cs — Lisp 字符串包装
// ----------------------------------------------------------------------------
// Lisp 字符串是可变的字符向量，但绝大多数 LispString 实例（FORMAT / PRINTER 的
// 中间产物）实际只读消费。如果一上来就 string.ToCharArray() 复制，热路径上的
// 内存压力会非常大。
//
// 本类用 Copy-on-Write（写时复制）规避这个浪费：
//   * LispString(string)    起点：仅 _str 有效，_chars = null（零拷贝）
//   * LispString(char[])    起点：仅 _chars 有效，_str = null
//   * 任何首次"可变访问"（this[i] = ..., ToUpperInPlace, RawChars 等）
//     才会触发一次 ToCharArray 物化 _chars，并清空 _str。
//
// （改造背景见 D663——之前每个 LispString 都强制 ToCharArray，现在仅按需做。）
// ============================================================================

namespace DotCL;

/// <summary>
/// Lisp 字符串。基于 Copy-on-Write 的字符向量，写时才物化 char[]。
/// </summary>
public class LispString : LispObject
{
    // _str 与 _chars 在任意时刻最多只有一个为 "活跃源"
    private string? _str;
    private char[]? _chars;

    public LispString(string value)
    {
        _str = value;
        DotCL.Diagnostics.AllocCounter.Inc("LispString");
    }
    public LispString(char[] chars)
    {
        _chars = chars;
        DotCL.Diagnostics.AllocCounter.Inc("LispString");
    }

    public int Length => _chars?.Length ?? _str!.Length;

    public char this[int index]
    {
        get => _chars is { } c ? c[index] : _str![index];
        set
        {
            EnsureMutable();
            _chars![index] = value;
        }
    }

    public string Value => _str ?? new string(_chars!);

    // Bulk access for Array.Fill / Array.Copy optimizations — forces materialization
    internal char[] RawChars
    {
        get
        {
            EnsureMutable();
            return _chars!;
        }
    }

    private void EnsureMutable()
    {
        if (_chars == null)
        {
            _chars = _str!.ToCharArray();
            _str = null;
        }
    }

    // In-place mutation methods for NSTRING-* functions
    public void ToUpperInPlace(int start, int end)
    {
        EnsureMutable();
        for (int i = start; i < end; i++)
            _chars![i] = char.ToUpperInvariant(_chars[i]);
    }

    public void ToLowerInPlace(int start, int end)
    {
        EnsureMutable();
        for (int i = start; i < end; i++)
            _chars![i] = char.ToLowerInvariant(_chars[i]);
    }

    public void ToCapitalizeInPlace(int start, int end)
    {
        EnsureMutable();
        // CL capitalize: word boundary starts true; non-alphanumeric sets it true;
        // digits set it false; alphabetic chars: upcase if boundary, else downcase.
        bool wordBoundary = true;
        for (int i = start; i < end; i++)
        {
            char c = _chars![i];
            if (char.IsLetter(c))
            {
                _chars[i] = wordBoundary ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c);
                wordBoundary = false;
            }
            else if (char.IsDigit(c))
            {
                wordBoundary = false;
            }
            else
            {
                wordBoundary = true;
            }
        }
    }

    public override string ToString() => $"\"{EscapeString(Value)}\"";

    private static string EscapeString(string s)
    {
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (var c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                default: sb.Append(c); break;
            }
        }
        return sb.ToString();
    }

    public override bool Equals(object? obj) =>
        obj is LispString other && Value == other.Value;

    public override int GetHashCode() => Value.GetHashCode();
}

public class LispChar : LispObject
{
    public char Value { get; }

    private static readonly LispChar[] AsciiCache = new LispChar[128];

    static LispChar()
    {
        for (int i = 0; i < 128; i++)
            AsciiCache[i] = new LispChar((char)i);
    }

    private LispChar(char value)
    {
        Value = value;
        DotCL.Diagnostics.AllocCounter.Inc("LispChar");
    }

    public static LispChar Make(char value) =>
        value < 128 ? AsciiCache[value] : new LispChar(value);

    public override string ToString()
    {
        // Use Runtime.CharName for named characters to ensure consistency with char-name.
        // Multi-word UCD names (e.g. "SOFT HYPHEN") are now readable: the reader handles
        // #\SOFT HYPHEN by consuming words until it finds a NameChar match.
        var name = Runtime.CharName(Value);
        if (name != null)
            return $"#\\{name}";
        if (Value > ' ' && Value < 127)
            return $"#\\{Value}";
        return $"#\\U+{(int)Value:X4}";
    }

    public override bool Equals(object? obj) =>
        obj is LispChar other && Value == other.Value;

    public override int GetHashCode() => Value.GetHashCode();
}
