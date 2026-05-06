// ============================================================================
// AllocCounter.cs — 可选的对象分配剖析器
// ----------------------------------------------------------------------------
// 用来分析 Lisp 程序的内存分配热点：每种 LispObject 子类型在构造期都会调用
// AllocCounter.Inc("ClassName")，统计实例数。
//
// 默认完全关闭——当 Enabled = false 时 Inc 退化为单分支 no-op，被 JIT 内联
// 后开销可忽略。只有设置环境变量 DOTCL_ALLOC_PROF=1 时才真正记账。
//
// 使用方式：
//   $ DOTCL_ALLOC_PROF=1 dotcl --script foo.lisp
//   再在 Lisp 端调用 (dotcl:alloc-report) / (dotcl:alloc-report-reset)
//
// 实现技巧：每个类型对应一个长度为 1 的 long[]（而非每次 GetOrAdd 单独 long），
// 这样 ConcurrentDictionary 的 GetOrAdd 只在首次出现该类型时分配，后续
// 全部走 Interlocked.Increment 原地累加。
// ============================================================================

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace DotCL.Diagnostics;

/// <summary>
/// 可选的分配剖析器：统计每种 LispObject 子类型的构造次数。
/// 通过环境变量 DOTCL_ALLOC_PROF=1 启用；详见文件头说明。
/// </summary>
public static class AllocCounter
{
    public static readonly bool Enabled =
        System.Environment.GetEnvironmentVariable("DOTCL_ALLOC_PROF") == "1";

    // Per-type counter array. GetOrAdd returns a single-element long[]
    // which we then Interlocked.Increment. Keeps allocations O(unique types).
    private static readonly ConcurrentDictionary<string, long[]> _counters = new();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Inc(string type)
    {
        if (!Enabled) return;
        IncSlow(type);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void IncSlow(string type)
    {
        var arr = _counters.GetOrAdd(type, _ => new long[1]);
        System.Threading.Interlocked.Increment(ref arr[0]);
    }

    public static IReadOnlyList<(string Type, long Count)> Snapshot()
    {
        var result = new List<(string, long)>(_counters.Count);
        foreach (var kvp in _counters)
            result.Add((kvp.Key, System.Threading.Interlocked.Read(ref kvp.Value[0])));
        result.Sort((a, b) => b.Item2.CompareTo(a.Item2));
        return result;
    }

    public static void Reset()
    {
        foreach (var kvp in _counters)
            System.Threading.Interlocked.Exchange(ref kvp.Value[0], 0);
    }
}
