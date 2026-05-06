// ============================================================================
// LispObject.cs — Lisp 对象模型根基与核心子类型
// ----------------------------------------------------------------------------
// 这是整个运行时的"宇宙起点"：所有 Lisp 值都派生自 LispObject。
// 文件定义了：
//   * LispObject        ─ 抽象基类，仅约束 ToString 必须实现
//   * Cons              ─ 点对（CAR/CDR），列表的基本构件
//   * 此外整个运行时还有许多 LispObject 子类型分散在其他文件里：
//       Symbol、Package、LispString、各种 Number、Function、Stream、
//       Pathname、CLOS 实例、条件对象 等。
//
// 设计要点：
//   * 引用类型，统一使用 .NET GC 管理生命周期。
//   * 每次 new Cons / new Symbol 等都会通过 AllocCounter.Inc 计数，
//     便于诊断 GC 压力（受 #+dotcl-debug 编译期开关控制）。
//   * Cons.ToString 内部用 [ThreadStatic] 维持递归深度，避免循环结构
//     把字符串化打成无限栈递归（默认上限 256 层后退化为 "(...)"）。
// ============================================================================

namespace DotCL;

/// <summary>
/// 所有 Lisp 值的根类型。具体子类型分布于运行时各处文件中。
/// </summary>
public abstract class LispObject
{
    /// <summary>返回该对象的可打印字符串表示。所有子类必须实现。</summary>
    public abstract override string ToString();
}

/// <summary>
/// 点对（Cons cell）。Lisp 列表 = Cons 链 + 末尾 NIL。
/// CAR/CDR 都可读可写，因此可以表示任意有向图（包括循环结构）。
/// </summary>
public class Cons : LispObject
{
    public LispObject Car { get; set; }
    public LispObject Cdr { get; set; }

    public Cons(LispObject car, LispObject cdr)
    {
        Car = car;
        Cdr = cdr;
        DotCL.Diagnostics.AllocCounter.Inc("Cons");
    }

    // 用 [ThreadStatic] 跟踪当前线程中正在 ToString 的 Cons 嵌套深度，
    // 防止循环列表 / 极深列表把 ToString 打成栈溢出。
    [ThreadStatic] private static int _printDepth;
    private const int MaxPrintDepth = 256;

    public override string ToString()
    {
        if (_printDepth >= MaxPrintDepth) return "(...)";
        _printDepth++;
        try
        {
            var parts = new List<string>();
            LispObject current = this;
            var visited = new HashSet<Cons>(ReferenceEqualityComparer.Instance);
            while (current is Cons c)
            {
                if (!visited.Add(c)) { parts.Add("..."); break; }
                parts.Add(c.Car.ToString());
                current = c.Cdr;
            }
            if (current is Nil || (current is Cons))
                return $"({string.Join(" ", parts)})";
            else
                return $"({string.Join(" ", parts)} . {current})";
        }
        finally { _printDepth--; }
    }
}

public class Nil : LispObject
{
    public static readonly Nil Instance = new Nil();
    private Nil() { }
    public override string ToString() => "NIL";
}

public class T : LispObject
{
    public static readonly T Instance = new T();
    private T() { }
    public override string ToString() => "T";
}
