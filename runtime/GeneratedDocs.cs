// ============================================================================
// GeneratedDocs.cs — 由源生成器填充的文档注册中心（占位）
// ----------------------------------------------------------------------------
// 本文件本身只声明 partial class GeneratedDocs，真正的 Register() 方法体
// 由源生成器 LispDocGenerator（位于 runtime.docgen 项目）在编译期发射到
// GeneratedDocs.g.cs。Register() 会把 [LispDoc] 标记的 C# 内建函数文档串
// 在启动期注册到 Symbol 的 documentation 槽，使 (documentation 'fname 'function)
// 在运行期可用。
//
// 之所以做成"分部类 + 源生成器"模式，是为了：
//   1. 不必在源代码里手写大量重复的文档注册调用；
//   2. 编译期就生成 OK，启动期零反射、零字符串解析开销。
// ============================================================================

namespace DotCL;

// Register() 由源生成器 LispDocGenerator (runtime.docgen) 注入到 GeneratedDocs.g.cs。
internal static partial class GeneratedDocs { }
