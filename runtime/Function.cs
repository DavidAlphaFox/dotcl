// ============================================================================
// Function.cs — 可调用对象（LispFunction）封装
// ----------------------------------------------------------------------------
// 一切可调用的 Lisp 函数（DEFUN、LAMBDA、闭包、内建函数）都被包成 LispFunction：
//   * _func             通用入口：LispObject[] → LispObject
//   * _closureFunc      闭包入口：(env, args) → LispObject，env 由编译器箱化
//   * _func0 .. _func8  定参数快路径：避免对常见 0~8 个实参做数组分配
//   * _nativeFunc1..4   原生 long 参数路径：fixnum 递归不必再装箱（issue #130）
//   * Environment       闭包捕获的本地槽（LispObject[1] 装箱数组组）
//   * Sil               原始 SIL 体（DEFUN 时若 dotcl:*save-sil* 为真则保留）
//
// 设计动机：Lisp 的多返回值与可变实参语义本质上需要 LispObject[]，但绝大多数
// 调用都是少量实参；保留多种 _func* 入口可以让 CilAssembler 在编译期选定最廉
// 价的调用形式，热路径上节省大量数组分配与装箱。
// ============================================================================

using System.Runtime.CompilerServices;

namespace DotCL;

/// <summary>
/// Lisp 函数对象。封装多种调用形式，让编译器和运行时按需选择最快路径。
/// </summary>
public class LispFunction : LispObject
{
    private readonly Func<LispObject[], LispObject> _func;
    public string? Name { get; }
    public int Arity { get; }
    public Func<LispObject[], LispObject> RawFunction => _func;
    public object[]? Environment { get; internal set; }
    // 调试支持：DEFUN 时若 dotcl:*save-sil* 为真则把原始指令清单挂在这里
    public LispObject? Sil { get; internal set; }

    // 闭包委托：显式接收编译器构造的 env 数组
    private readonly Func<object[], LispObject[], LispObject>? _closureFunc;

    // 0~8 参数定参快路径：CilAssembler 为简单函数填充对应槽位，避免每次调用都新建 LispObject[]
    internal Func<LispObject>? _func0;
    internal Func<LispObject, LispObject>? _func1;
    internal Func<LispObject, LispObject, LispObject>? _func2;
    internal Func<LispObject, LispObject, LispObject, LispObject>? _func3;
    internal Func<LispObject, LispObject, LispObject, LispObject, LispObject>? _func4;
    internal Func<LispObject, LispObject, LispObject, LispObject, LispObject, LispObject>? _func5;
    internal Func<LispObject, LispObject, LispObject, LispObject, LispObject, LispObject, LispObject>? _func6;
    internal Func<LispObject, LispObject, LispObject, LispObject, LispObject, LispObject, LispObject, LispObject>? _func7;
    internal Func<LispObject, LispObject, LispObject, LispObject, LispObject, LispObject, LispObject, LispObject, LispObject>? _func8;

    // 原生 long 参数委托：避免 fixnum 递归热路径上对实参的装箱开销
    // 返回值仍是 LispObject，函数体编译路径不需要变（issue #130）
    internal Func<long, LispObject>? _nativeFunc1;
    internal Func<long, long, LispObject>? _nativeFunc2;
    internal Func<long, long, long, LispObject>? _nativeFunc3;
    internal Func<long, long, long, long, LispObject>? _nativeFunc4;

    public LispFunction(Func<LispObject[], LispObject> func, string? name = null, int arity = -1)
    {
        _func = func;
        Name = name;
        Arity = arity;
        DotCL.Diagnostics.AllocCounter.Inc("LispFunction");
    }

    // Closure constructor: env is stored and passed explicitly on each call
    public LispFunction(Func<object[], LispObject[], LispObject> closureFunc,
                        object[] env, string? name = null, int arity = -1)
    {
        _closureFunc = closureFunc;
        Environment = env;
        _func = args => closureFunc(env, args);
        Name = name;
        Arity = arity;
        DotCL.Diagnostics.AllocCounter.Inc("LispFunction+Closure");
    }

    // Backward compat: existing Generated.cs uses Invoke(params)
    // Includes stack overflow guard for C#-implemented functions that can recurse via Lisp dispatch
    [ThreadStatic] private static int _stackCheckCounter;
    public LispObject Invoke(params LispObject[] args)
    {
        if (++_stackCheckCounter % 256 == 0)
        {
            if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
                throw new LispErrorException(new LispProgramError(
                    $"Stack overflow in function {Name ?? "anonymous"}"));
            ConditionSystem.CheckInterrupt();
        }
        return _func(args);
    }

    // Direct-param invoke: avoids array allocation when _funcN is set.
    // Fallback paths through _func include periodic stack overflow check
    // to prevent uncatchable .NET StackOverflowException from recursive macros.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void PeriodicStackCheck()
    {
        if (++_stackCheckCounter % 256 == 0)
        {
            if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
                throw new LispErrorException(new LispProgramError(
                    $"Stack overflow in function {Name ?? "anonymous"}"));
            ConditionSystem.CheckInterrupt();
        }
    }

    public LispObject Invoke0()
        => _func0 != null ? _func0() : InvokeSlow(Array.Empty<LispObject>());

    public LispObject Invoke1(LispObject a)
        => _func1 != null ? _func1(a) : InvokeSlow(new[] { a });

    public LispObject Invoke2(LispObject a, LispObject b)
        => _func2 != null ? _func2(a, b) : InvokeSlow(new[] { a, b });

    public LispObject Invoke3(LispObject a, LispObject b, LispObject c)
        => _func3 != null ? _func3(a, b, c) : InvokeSlow(new[] { a, b, c });

    public LispObject Invoke4(LispObject a, LispObject b, LispObject c, LispObject d)
        => _func4 != null ? _func4(a, b, c, d) : InvokeSlow(new[] { a, b, c, d });

    public LispObject Invoke5(LispObject a, LispObject b, LispObject c, LispObject d, LispObject e)
        => _func5 != null ? _func5(a, b, c, d, e) : InvokeSlow(new[] { a, b, c, d, e });

    public LispObject Invoke6(LispObject a, LispObject b, LispObject c, LispObject d, LispObject e, LispObject f)
        => _func6 != null ? _func6(a, b, c, d, e, f) : InvokeSlow(new[] { a, b, c, d, e, f });

    public LispObject Invoke7(LispObject a, LispObject b, LispObject c, LispObject d, LispObject e, LispObject f, LispObject g)
        => _func7 != null ? _func7(a, b, c, d, e, f, g) : InvokeSlow(new[] { a, b, c, d, e, f, g });

    public LispObject Invoke8(LispObject a, LispObject b, LispObject c, LispObject d, LispObject e, LispObject f, LispObject g, LispObject h)
        => _func8 != null ? _func8(a, b, c, d, e, f, g, h) : InvokeSlow(new[] { a, b, c, d, e, f, g, h });

    // Native fixnum invoke: long args avoid boxing, LispObject return is body result (#130)
    public LispObject InvokeNative1(long a) => _nativeFunc1!(a);
    public LispObject InvokeNative2(long a, long b) => _nativeFunc2!(a, b);
    public LispObject InvokeNative3(long a, long b, long c) => _nativeFunc3!(a, b, c);
    public LispObject InvokeNative4(long a, long b, long c, long d) => _nativeFunc4!(a, b, c, d);

    // Install a native long→LispObject delegate for the appropriate arity.
    public void SetNativeDelegate(Delegate del)
    {
        switch (del)
        {
            case Func<long, LispObject> f1: _nativeFunc1 = f1; break;
            case Func<long, long, LispObject> f2: _nativeFunc2 = f2; break;
            case Func<long, long, long, LispObject> f3: _nativeFunc3 = f3; break;
            case Func<long, long, long, long, LispObject> f4: _nativeFunc4 = f4; break;
            default: throw new ArgumentException($"SetNativeDelegate: unsupported type {del.GetType().Name}");
        }
    }

    // Install a typed direct-call delegate for the appropriate arity.
    // Public so FASL-emitted code (in a separate assembly) can bypass the
    // internal field visibility without extra reflection hops.
    public void SetDirectDelegate(Delegate del)
    {
        switch (del)
        {
            case Func<LispObject> f0: _func0 = f0; break;
            case Func<LispObject, LispObject> f1: _func1 = f1; break;
            case Func<LispObject, LispObject, LispObject> f2: _func2 = f2; break;
            case Func<LispObject, LispObject, LispObject, LispObject> f3: _func3 = f3; break;
            case Func<LispObject, LispObject, LispObject, LispObject, LispObject> f4: _func4 = f4; break;
            case Func<LispObject, LispObject, LispObject, LispObject, LispObject, LispObject> f5: _func5 = f5; break;
            case Func<LispObject, LispObject, LispObject, LispObject, LispObject, LispObject, LispObject> f6: _func6 = f6; break;
            case Func<LispObject, LispObject, LispObject, LispObject, LispObject, LispObject, LispObject, LispObject> f7: _func7 = f7; break;
            case Func<LispObject, LispObject, LispObject, LispObject, LispObject, LispObject, LispObject, LispObject, LispObject> f8: _func8 = f8; break;
            default:
                throw new ArgumentException($"SetDirectDelegate: unsupported delegate type {del.GetType().Name}");
        }
    }

    private LispObject InvokeSlow(LispObject[] args)
    {
        PeriodicStackCheck();
        return _func(args);
    }

    public override string ToString() =>
        Name != null ? $"#<FUNCTION {Name}>" : "#<FUNCTION>";
}
