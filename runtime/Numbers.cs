// ============================================================================
// Numbers.cs — 数值塔（Number Tower）
// ----------------------------------------------------------------------------
// 实现 ANSI CL 完整的数值类型层级：
//   Number
//    ├── Real
//    │    ├── Rational
//    │    │    ├── Integer
//    │    │    │    ├── Fixnum   (long, 64-bit 整数)
//    │    │    │    └── Bignum   (System.Numerics.BigInteger)
//    │    │    └── Ratio         (有理分数)
//    │    └── Float
//    │         ├── SingleFloat   (float, IEEE r4)
//    │         └── DoubleFloat   (double, IEEE r8)
//    └── Complex                  (实部 + 虚部)
//
// 关键设计：
//   * Fixnum 对 [-128, 65535] 区间做装箱缓存，热路径上几乎零分配。
//   * 算术函数（见 Runtime.Arithmetic.cs）按 CLHS 12.1.4.1 做类型收缩 (contagion)：
//     例如 fixnum + double-float → double-float。
//   * 所有 Number 都不可变，equals 按数学相等比较（Fixnum 与 Bignum 同值视为相等）。
// ============================================================================

using System.Numerics;
using System.Runtime.CompilerServices;

namespace DotCL;

/// <summary>数值塔的根。</summary>
public abstract class Number : LispObject { }

/// <summary>
/// 64 位有符号整数。Lisp 中的 fixnum 类型——日常算术里数量最大的对象之一。
/// 因此小整数走静态缓存以摊销分配开销。
/// </summary>
public class Fixnum : Number
{
    public long Value { get; }

    // 小整数装箱缓存：编程中绝大多数算术结果落在这区间内
    private const int CacheMin = -128;
    private const int CacheMax = 65535;
    private const int CacheSize = CacheMax - CacheMin + 1;
    private static readonly Fixnum[] Cache = new Fixnum[CacheSize];

    static Fixnum()
    {
        for (int i = 0; i < CacheSize; i++)
            Cache[i] = new Fixnum(i + CacheMin);
    }

    internal Fixnum(long value)
    {
        Value = value;
        DotCL.Diagnostics.AllocCounter.Inc("Fixnum");
    }

    /// <summary>
    /// 装箱构造的统一入口。在缓存区间内复用静态实例，否则才 new。
    /// 编译器发射出的 CIL 调用 Fixnum.Make 而非 new Fixnum(...)，正是为了享受缓存收益。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Fixnum Make(long value) =>
        (value >= CacheMin && value <= CacheMax) ? Cache[value - CacheMin] : new Fixnum(value);

    public override string ToString() => Value.ToString();

    public override bool Equals(object? obj) =>
        obj is Fixnum other && Value == other.Value;

    public override int GetHashCode() => Value.GetHashCode();
}

public class Bignum : Number
{
    public BigInteger Value { get; }

    public Bignum(BigInteger value)
    {
        Value = value;
        DotCL.Diagnostics.AllocCounter.Inc("Bignum");
    }

    public static Number MakeInteger(BigInteger value)
    {
        if (value >= long.MinValue && value <= long.MaxValue)
            return Fixnum.Make((long)value);
        return new Bignum(value);
    }

    public override string ToString() => Value.ToString();

    public override bool Equals(object? obj) =>
        obj is Bignum other && Value == other.Value;

    public override int GetHashCode() => Value.GetHashCode();
}

public class Ratio : Number
{
    public BigInteger Numerator { get; }
    public BigInteger Denominator { get; }

    private Ratio(BigInteger num, BigInteger den)
    {
        Numerator = num;
        Denominator = den;
        DotCL.Diagnostics.AllocCounter.Inc("Ratio");
    }

    public static Number Make(BigInteger num, BigInteger den)
    {
        if (den == 0) throw new DivideByZeroException("Division by zero");
        if (den < 0) { num = -num; den = -den; }
        var gcd = BigInteger.GreatestCommonDivisor(BigInteger.Abs(num), den);
        num /= gcd;
        den /= gcd;
        if (den == 1)
            return Bignum.MakeInteger(num);
        return new Ratio(num, den);
    }

    public override string ToString() => $"{Numerator}/{Denominator}";

    public override bool Equals(object? obj) =>
        obj is Ratio other && Numerator == other.Numerator && Denominator == other.Denominator;

    public override int GetHashCode() => HashCode.Combine(Numerator, Denominator);
}

public class SingleFloat : Number
{
    public float Value { get; }

    public SingleFloat(float value)
    {
        Value = value;
        DotCL.Diagnostics.AllocCounter.Inc("SingleFloat");
    }

    public override string ToString()
    {
        if (float.IsPositiveInfinity(Value)) return "#.SINGLE-FLOAT-POSITIVE-INFINITY";
        if (float.IsNegativeInfinity(Value)) return "#.SINGLE-FLOAT-NEGATIVE-INFINITY";
        if (float.IsNaN(Value)) return "#.SINGLE-FLOAT-NAN";
        var s = Value.ToString("R");
        if (s.Contains('E') || s.Contains('e'))
            return s;
        if (!s.Contains('.'))
            return s + ".0";
        return s;
    }

    public override bool Equals(object? obj) =>
        obj is SingleFloat other && Value == other.Value;

    public override int GetHashCode() => Value.GetHashCode();
}

public class DoubleFloat : Number
{
    public double Value { get; }

    public DoubleFloat(double value)
    {
        Value = value;
        DotCL.Diagnostics.AllocCounter.Inc("DoubleFloat");
    }

    public override string ToString()
    {
        if (double.IsPositiveInfinity(Value)) return "#.DOUBLE-FLOAT-POSITIVE-INFINITY";
        if (double.IsNegativeInfinity(Value)) return "#.DOUBLE-FLOAT-NEGATIVE-INFINITY";
        if (double.IsNaN(Value)) return "#.DOUBLE-FLOAT-NAN";
        var s = Value.ToString("R");
        if (s.Contains('E') || s.Contains('e'))
            return s.Replace("E", "d").Replace("e", "d");
        if (!s.Contains('.'))
            return s + ".0d0";
        return s + "d0";
    }

    public override bool Equals(object? obj) =>
        obj is DoubleFloat other && Value == other.Value;

    public override int GetHashCode() => Value.GetHashCode();
}

public class LispComplex : Number
{
    public Number Real { get; }
    public Number Imaginary { get; }

    public LispComplex(Number real, Number imaginary)
    {
        Real = real;
        Imaginary = imaginary;
    }

    public override string ToString() => $"#C({Real} {Imaginary})";

    public override bool Equals(object? obj) =>
        obj is LispComplex other && Real.Equals(other.Real) && Imaginary.Equals(other.Imaginary);

    public override int GetHashCode() => HashCode.Combine(Real, Imaginary);
}
