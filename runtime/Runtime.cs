// ============================================================================
// Runtime.cs — 运行库主类聚合点
// ----------------------------------------------------------------------------
// dotcl 把所有 Lisp 内建函数的 C# 实现集中在一个 partial class —— `Runtime`。
// 它按功能域被切分到大量 Runtime.*.cs 文件中：
//   Runtime.Arithmetic.cs   算术
//   Runtime.Arrays.cs       数组 / 向量
//   Runtime.CLOS.cs         CLOS 对象系统
//   Runtime.Collections.cs  列表 / cons 操作
//   Runtime.Conditions.cs   条件处理
//   Runtime.Core.cs         核心：EVAL / LOAD / FUNCALL / APPLY 等
//   Runtime.DotNet.cs       .NET 互操作（new/invoke/static/define-class）
//   Runtime.Events.cs       .NET 事件订阅
//   Runtime.FFI.cs          P/Invoke 外部函数接口
//   Runtime.Format.cs       FORMAT 指令处理
//   Runtime.IO.cs           流 I/O / READ / WRITE / OPEN
//   Runtime.Memory.cs       GC 统计 / 分配观测
//   Runtime.Misc.cs         其他杂项内建
//   Runtime.NuGet.cs        NuGet 包加载（dotnet:require）
//   Runtime.Packages.cs     包操作
//   Runtime.Pathnames.cs    路径名算法
//   Runtime.Predicates.cs   类型谓词
//   Runtime.Printer.cs      WRITE/PRINT/PRINC + 循环检测
//   Runtime.Sequences.cs    序列泛操作 / 数组 / 字符串
//   Runtime.Thread.cs       bordeaux-threads 兼容线程 API
//   Runtime.Type.cs         TYPEP / SUBTYPEP / 类型说明符
//   Runtime.WinForms.cs     WinForms 互操作（平台条件编译）
//
// 本文件 (Runtime.cs) 只保留极少量"跨域共用"的小工具，比如 ToUlong。
// ============================================================================

namespace DotCL;

/// <summary>
/// dotcl Common Lisp 实现的运行时主类，按功能域拆分成多个 partial 文件。
/// </summary>
public static partial class Runtime
{
    /// <summary>把 Lisp 整数（Fixnum 或 Bignum）转换为 ulong；非整数则信号 TYPE-ERROR。</summary>
    internal static ulong ToUlong(LispObject obj, string context)
    {
        if (obj is Fixnum f) return (ulong)(long)f.Value;
        if (obj is Bignum b) return (ulong)(System.Numerics.BigInteger)b.Value;
        throw new LispErrorException(new LispTypeError($"{context}: not an integer", obj));
    }
}
