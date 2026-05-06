// ============================================================================
// MultipleValues.cs — 多返回值（MV）支持
// ----------------------------------------------------------------------------
// CL 允许函数返回 0 个、1 个或多个值。一般 .NET 调用栈上每个方法只能
// 返回单一对象，因此 dotcl 用 MvReturn 这个轻包装把多值"塞进单返回值槽"。
//
// 协议：
//   * (VALUES)        → MvReturn(空数组)
//   * (VALUES x)      → 直接返回 x（不包装），等价于普通单值返回
//   * (VALUES x y)    → MvReturn([x, y])
//   * 编译器在不需要 MV 的位置（如 IF 的条件、PROGN 的非末尾）会插入
//     UnwrapMv 取出主值（第一个），丢弃其余。
//   * MULTIPLE-VALUE-LIST / MULTIPLE-VALUE-BIND / NTH-VALUE 等
//     在消费 MV 前不会 unwrap。
//
// 这种设计使得"主值"路径仍是直接的 LispObject，不引入额外分配——只有
// 真正发生多值时才装箱 MvReturn。
// ============================================================================

namespace DotCL;

/// <summary>
/// 把多返回值塞进单返回值槽的包装；由 (VALUES ...) 在 0 或 2+ 实参时构造。
/// 非 MV 消费点会被编译器插入的 UnwrapMv 解包成主值。
/// </summary>
public class MvReturn : LispObject
{
    public readonly LispObject[] Values;
    public MvReturn(LispObject[] values)
    {
        Values = values;
        DotCL.Diagnostics.AllocCounter.Inc("MvReturn");
    }
    public override string ToString() =>
        Values.Length > 0 ? Values[0].ToString() : "NIL";
}

public static class MultipleValues
{
    [ThreadStatic]
    private static LispObject[]? _values;
    [ThreadStatic]
    private static int _count;
    [ThreadStatic]
    private static LispObject[]? _primaryCache;

    public static void Set(params LispObject[] vals)
    {
        _values = vals;
        _count = vals.Length;
    }

    public static LispObject[] Get()
    {
        if (_values == null || _count <= 0)
            return Array.Empty<LispObject>();
        var result = new LispObject[_count];
        Array.Copy(_values, result, _count);
        return result;
    }

    public static int Count => _count;

    public static LispObject Primary(LispObject value)
    {
        if (value is MvReturn mv)
            value = mv.Values.Length > 0 ? mv.Values[0] : Nil.Instance;
        var cache = _primaryCache ??= new LispObject[1];
        cache[0] = value;
        _values = cache;
        _count = 1;
        return value;
    }

    public static LispObject Values(params LispObject[] vals)
    {
        Set(vals);
        if (vals.Length == 1)
            return vals[0]; // Single value: no wrapper
        // 0 or 2+ values: return MvReturn for stack-based propagation
        return new MvReturn(vals);
    }

    public static void Reset()
    {
        _count = -1; // Sentinel: no explicit values call yet
        // Don't null _values — Get() checks _count first, saves a ThreadStatic write
    }

    // Save/restore for unwind-protect: preserve body's secondary values across cleanup
    public static int SaveCount() => _count;
    public static LispObject[]? SaveValues() => _values;
    public static void RestoreSaved(int savedCount, LispObject[]? savedValues)
    {
        _count = savedCount;
        _values = savedValues;
    }
}
