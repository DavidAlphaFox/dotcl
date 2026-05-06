// ============================================================================
// Debugger.cs — 交互式调试器（debugger / break loop）
// ----------------------------------------------------------------------------
// 当条件被信号但没有被任何 HANDLER 处理时（"未处理条件"），运行时进入这里
// 提供 SBCL 风格的 break loop：列出当前可用的重启 (restart)、让用户选择恢复
// 路径，或者下钻一个新的 REPL 检查现场。
//
// 设计要点：
//   * [ThreadStatic] _nestLevel 避免调试器递归地自己调试自己；
//   * Enter() 永远不"正常返回"——只能通过非局部跳转（重启）退出；
//   * 输出走 Console.Error，避免污染脚本的 stdout。
// ============================================================================

namespace DotCL;

/// <summary>交互式调试器入口：仅通过 restart 非局部跳转退出。</summary>
public static class Debugger
{
    [ThreadStatic]
    private static int _nestLevel;

    /// <summary>
    /// 进入交互式调试器。绝不会正常返回——仅通过 restart 调用做非局部跳转退出。
    /// </summary>
    public static LispObject Enter(LispObject condition)
    {
        var condMsg = condition is LispCondition lc ? lc.Message : condition.ToString();
        var condType = condition is LispCondition lc2 ? lc2.ConditionTypeName : condition.GetType().Name;

        Console.Error.WriteLine($"; Debugger entered on {condType}:");
        Console.Error.WriteLine($";   {condMsg}");
        Console.Error.WriteLine(";");

        var restarts = CollectRestarts(condition);
        PrintRestarts(restarts);

        // Show abbreviated backtrace
        try
        {
            var trace = Environment.StackTrace;
            Console.Error.WriteLine("; Backtrace (use :bt to re-display):");
            var lines = trace.Split('\n');
            int shown = 0;
            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("at DotCL.") && shown < 10)
                {
                    Console.Error.WriteLine($";   {trimmed}");
                    shown++;
                }
            }
            Console.Error.WriteLine(";");
        }
        catch { }

        int level = _nestLevel;
        _nestLevel++;
        try
        {
            while (true)
            {
                Console.Write($"{level}] ");
                var line = Console.ReadLine();
                if (line == null)
                {
                    // EOF on stdin — try ABORT restart; if none available, throw to escape
                    var abortRestart = RestartClusterStack.FindRestartByName("ABORT", condition);
                    if (abortRestart == null)
                    {
                        throw new LispErrorException(new LispError($"Debugger: stdin closed, no ABORT restart; {condType}: {condMsg}"));
                    }
                    TryInvokeAbort(condition);
                    continue;
                }
                if (string.IsNullOrWhiteSpace(line)) continue;

                var trimmedLine = line.Trim();

                // Restart by number
                if (int.TryParse(trimmedLine, out int idx) && idx >= 0 && idx < restarts.Count)
                {
                    InvokeRestartByIndex(restarts, idx);
                    continue;
                }

                switch (trimmedLine.ToLowerInvariant())
                {
                    case ":abort":
                    case ":q":
                        TryInvokeAbort(condition);
                        continue;
                    case ":continue":
                        TryInvokeContinue(condition);
                        continue;
                    case ":backtrace":
                    case ":bt":
                        PrintBacktrace();
                        continue;
                    case ":help":
                    case ":h":
                        PrintHelp();
                        continue;
                    case ":restarts":
                    case ":r":
                        PrintRestarts(restarts);
                        continue;
                }

                // Eval Lisp expression
                try
                {
                    var reader = new Reader(new System.IO.StringReader(trimmedLine));
                    while (reader.TryRead(out var expr))
                    {
                        var result = Runtime.Eval(expr);
                        Console.WriteLine(Runtime.FormatTop(result, true));
                    }
                }
                catch (EndOfStreamException) { }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"; Error: {ex.Message}");
                }
            }
        }
        finally
        {
            _nestLevel--;
        }
    }

    private static List<LispRestart> CollectRestarts(LispObject condition)
    {
        var result = new List<LispRestart>();
        var restartList = RestartClusterStack.ComputeRestarts(
            condition is LispCondition ? condition : null);
        var cur = restartList;
        while (cur is Cons c)
        {
            if (c.Car is LispRestart r)
                result.Add(r);
            cur = c.Cdr;
        }
        return result;
    }

    private static void InvokeRestartByIndex(List<LispRestart> restarts, int idx)
    {
        var restart = restarts[idx];
        LispObject[] args = Array.Empty<LispObject>();
        if (restart.InteractiveFunction != null)
        {
            var argList = Runtime.Funcall(restart.InteractiveFunction);
            var argsList = new List<LispObject>();
            var cur = argList;
            while (cur is Cons c) { argsList.Add(c.Car); cur = c.Cdr; }
            args = argsList.ToArray();
        }
        if (restart.IsBindRestart)
            restart.Handler(args);
        else
            throw new RestartInvocationException(restart.Tag, args);
    }

    private static void TryInvokeAbort(LispObject? condition)
    {
        var restart = RestartClusterStack.FindRestartByName("ABORT", condition);
        if (restart == null)
        {
            Console.Error.WriteLine("; No ABORT restart available.");
            return;
        }
        if (restart.IsBindRestart)
            restart.Handler(Array.Empty<LispObject>());
        else
            throw new RestartInvocationException(restart.Tag, Array.Empty<LispObject>());
    }

    private static void TryInvokeContinue(LispObject? condition)
    {
        var restart = RestartClusterStack.FindRestartByName("CONTINUE", condition);
        if (restart == null)
        {
            Console.Error.WriteLine("; No CONTINUE restart available.");
            return;
        }
        if (restart.IsBindRestart)
            restart.Handler(Array.Empty<LispObject>());
        else
            throw new RestartInvocationException(restart.Tag, Array.Empty<LispObject>());
    }

    private static void PrintBacktrace()
    {
        var trace = Environment.StackTrace;
        var lines = trace.Split('\n');
        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("at DotCL."))
                Console.Error.WriteLine($";   {trimmed}");
        }
    }

    private static void PrintHelp()
    {
        Console.Error.WriteLine("; Debugger commands:");
        Console.Error.WriteLine(";   <number>     Invoke restart by index");
        Console.Error.WriteLine(";   :abort, :q   Invoke ABORT restart");
        Console.Error.WriteLine(";   :continue    Invoke CONTINUE restart (if available)");
        Console.Error.WriteLine(";   :bt          Show backtrace");
        Console.Error.WriteLine(";   :restarts, :r Show available restarts");
        Console.Error.WriteLine(";   :help, :h    Show this help");
        Console.Error.WriteLine(";   <expr>       Evaluate a Lisp expression");
    }

    private static void PrintRestarts(List<LispRestart> restarts)
    {
        Console.Error.WriteLine("; Available restarts:");
        for (int i = 0; i < restarts.Count; i++)
        {
            var r = restarts[i];
            var desc = r.ToString();
            if (desc.StartsWith("#<RESTART"))
                desc = r.Name;
            Console.Error.WriteLine($";   {i}: [{r.Name}] {desc}");
        }
        Console.Error.WriteLine(";");
    }
}
