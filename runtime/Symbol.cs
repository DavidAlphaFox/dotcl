// ============================================================================
// Symbol.cs — Lisp 符号
// ----------------------------------------------------------------------------
// Symbol 是 Lisp 里最基础也最特殊的"标识符 + 多槽存储"对象：
//   * Name           符号名（字符串）
//   * HomePackage    所属包；为 null 时为未 INTERN 的 #:gensym
//   * Value          全局值槽（特殊变量的全局值 / DEFVAR / DEFPARAMETER 用）
//   * Function       全局函数槽（DEFUN 的存储位置）
//   * SetfFunction   (setf name) 形式的函数（issue #58 第一阶段）
//   * Plist          属性表（GET/SETF (GET ...)）
//   * IsSpecial      是否为特殊变量（动态作用域）
//   * IsConstant     是否为常量（DEFCONSTANT）
//   * DynamicSaved   动态绑定栈节点（LET 绑定特殊变量时压栈，退出时回填）
//
// 并发设计（issue #171 Step 1）：
//   可变槽位（Value / Function / SetfFunction）都是 volatile 字段，
//   保证跨线程的引用赋值原子可见；这样 ASP.NET 等并发宿主里 DEFUN / SETF
//   不需要全局 _evalLock 也能保持一致性。后续阶段才会引入 per-symbol 锁 / CAS。
// ============================================================================

namespace DotCL;

/// <summary>
/// Lisp 符号：标识符 + 多个语义槽（值、函数、setf 函数、属性表）。
/// </summary>
public class Symbol : LispObject
{
    public string Name { get; }
    public Package? HomePackage { get; set; }

    // 见文件头部对并发设计的说明
    public volatile LispObject? Value;
    public volatile LispObject? Function;

    /// <summary>
    /// 该符号的 (setf 名) 函数。
    /// 例如对符号 CAR，SetfFunction 保存的是 (defun (setf car) ...) 定义的函数。
    /// 这是 setf 函数权威存储位置（issue #58 第一阶段）。
    /// </summary>
    public volatile LispObject? SetfFunction;

    public LispObject Plist { get; set; }
    public bool IsSpecial { get; set; }
    public bool IsConstant { get; set; }

    /// <summary>
    /// 动态绑定保存栈。
    /// 由 DynamicBindings.Push/Pop 在 LET 绑定特殊变量时压入/弹出，
    /// 退出作用域后用以恢复 Symbol.Value 的旧值。
    /// </summary>
    internal DynamicBindingNode? DynamicSaved;

    public Symbol(string name, Package? homePackage = null)
    {
        Name = name;
        HomePackage = homePackage;
        Plist = Nil.Instance;
    }

    public bool IsBound => Value != null;
    public bool IsFBound => Function != null;

    public override string ToString()
    {
        if (HomePackage == null)
            return $"#:{Name}";
        if (HomePackage.Name == "KEYWORD")
            return $":{Name}";
        return Name;
    }
}

/// <summary>
/// Linked list node for per-symbol dynamic binding save stack.
/// </summary>
internal class DynamicBindingNode
{
    public LispObject? SavedValue;
    public DynamicBindingNode? Next;

    public DynamicBindingNode(LispObject? savedValue, DynamicBindingNode? next)
    {
        SavedValue = savedValue;
        Next = next;
    }
}
