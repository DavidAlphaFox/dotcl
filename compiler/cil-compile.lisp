;;; cil-compile.lisp — 可移植 CIL 编译器驱动入口 (A2)
;;;
;;; ============================================================================
;;; 文件用途
;;; ----------------------------------------------------------------------------
;;; 这是 dotcl 编译器的"驱动脚本"——它负责把若干 .lisp 文件读入、调用
;;; cil-compiler 提供的 COMPILE-TOPLEVEL，将得到的 CIL 指令清单写到一个
;;; .sil 文件里。该 .sil 文件随后被 .NET 端的 CilAssembler 装配为可执行 IL。
;;;
;;; 它是 dotcl "自举链" 的关键一环：
;;;   1. 用 SBCL（通过 Roswell）执行本脚本，把 compiler/*.lisp 编译出 cil-out.sil
;;;   2. .NET 端启动后加载 cil-out.sil，进入自托管状态
;;;   3. 之后 dotcl 自己也能再跑这个脚本（#+dotcl 分支）
;;;
;;; ============================================================================
;;; 用法
;;; ----------------------------------------------------------------------------
;;;   DOTCL_INPUTS="f1.lisp f2.lisp" DOTCL_OUTPUT="out.sil" sbcl --load cil-compile.lisp
;;;   DOTCL_INPUTS="f1.lisp f2.lisp" DOTCL_OUTPUT="out.sil" ros  run --load cil-compile.lisp
;;;
;;; ----------------------------------------------------------------------------
;;; 环境变量
;;; ----------------------------------------------------------------------------
;;;   DOTCL_INPUTS  — 以空格分隔的输入 .lisp 文件清单
;;;   DOTCL_OUTPUT  — 输出文件路径（写 /dev/stdout 则输出到标准输出）
;;; ============================================================================

;; 当宿主已经是 dotcl 时，编译器其实已经从 core (.sil) 中加载好了；
;; 再次 LOAD 会让"跨编译产物"(DOTCL-INTERNAL 符号) 与"再次加载产物"
;; (DOTCL.CIL-COMPILER 符号) 之间出现符号身份冲突，
;; 因此用 #-dotcl 排除这一分支——只有 SBCL 等外部宿主才需要预先 LOAD 这些源文件。
#-dotcl
(let ((dir (directory-namestring *load-pathname*)))
  (load (merge-pathnames "cil-compiler.lisp" dir))
  (load (merge-pathnames "cil-macros.lisp" dir))
  #+sbcl (sb-ext:unlock-package :cl)
  (load (merge-pathnames "loop.lisp" dir))
  (load (merge-pathnames "cil-analysis.lisp" dir))
  (load (merge-pathnames "cil-forms.lisp" dir)))

(defpackage :dotcl.cil-compile
  (:use :cl :dotcl.cil-compiler))
(in-package :dotcl.cil-compile)

;;; ----------------------------------------------------------------------------
;;; SBCL 准引用 (quasiquote) 预处理
;;; ----------------------------------------------------------------------------
;;; SBCL 把反引号读成 (SB-INT:QUASIQUOTE ...) 这种特殊形式；dotcl 的编译器
;;; 看不懂它，因此跨编译时需要先把这些形式宏展开成普通的 LIST/CONS 调用。
#+sbcl
(defun sbcl-quasiquote-p (form)
  "判断 FORM 是否为 SBCL 内部的 (SB-INT:QUASIQUOTE ...) / (SB-IMPL:QUASIQUOTE ...) 表达式。"
  (and (consp form)
       (symbolp (car form))
       (string= (symbol-name (car form)) "QUASIQUOTE")
       (let ((pkg (symbol-package (car form))))
         (and pkg (member (package-name pkg) '("SB-INT" "SB-IMPL") :test #'string=)))))

#+sbcl
(defun preprocess-sbcl-quasiquotes (form)
  "递归遍历 FORM，把 SBCL 的准引用形式逐层 MACROEXPAND-1 到普通列表表达式。
   对 dotted-list 也做了完整保留（用 RPLACD 接回去）。"
  (cond
    ((atom form) form)
    ((sbcl-quasiquote-p form)
     (preprocess-sbcl-quasiquotes (macroexpand-1 form)))
    (t
     (let ((result '())
           (current form))
       (loop while (consp current)
             do (push (preprocess-sbcl-quasiquotes (car current)) result)
                (setf current (cdr current)))
       (let ((proper-list (nreverse result)))
         (if (null current)
             proper-list
             (let ((last-cons (last proper-list)))
               (if last-cons
                   (progn (rplacd last-cons (preprocess-sbcl-quasiquotes current))
                          proper-list)
                   (preprocess-sbcl-quasiquotes current)))))))))

#-sbcl
(defun preprocess-sbcl-quasiquotes (form) form)

(defun write-instrs (instrs stream)
  "把指令清单 INSTRS 以可读文本格式写入 STREAM。
   开启 *print-pretty* 让 .sil 文件易于人工阅读、便于在 git diff 中查看。"
  (let ((*print-pretty* t)
        (*print-right-margin* 200))
    (prin1 instrs stream)
    (terpri stream)))

(defun read-all-forms (filename)
  "读入 FILENAME 的全部顶层形式。
   关键点：DEFPACKAGE / IN-PACKAGE / EVAL-WHEN(:compile-toplevel/:execute)
   必须在读取期立即求值，否则后续 READ 在错误的当前包里 INTERN 符号。"
  (let ((forms '()))
    (with-open-file (in filename)
      (handler-case
          (loop (let ((form (read in)))
                  ;; Process package-setting forms at read time so subsequent
                  ;; reads intern symbols in the correct package.
                  (when (consp form)
                    (case (car form)
                      (defpackage (eval form))
                      (in-package (eval form))
                      ;; eval-when :compile-toplevel/:execute: run immediately so that
                      ;; subsequent reads see any new packages/macros.
                      (eval-when
                       (when (or (member :compile-toplevel (cadr form))
                                 (member :execute (cadr form)))
                         (eval `(progn ,@(cddr form)))))))
                  (push form forms)))
        (end-of-file () nil)))
    (nreverse forms)))

(defun split-spaces (s)
  "按空格切分字符串 S，返回非空子串列表。
   用于解析 DOTCL_INPUTS 环境变量这类多文件路径。"
  (let ((result '()) (start 0) (len (length s)))
    (loop for i from 0 to len
          do (when (or (= i len) (char= (char s i) #\Space))
               (when (> i start)
                 (push (subseq s start i) result))
               (setf start (1+ i))))
    (nreverse result)))

(defun portable-getenv (name)
  "可移植的 GETENV：dotcl 用 DOTCL:GETENV，外部宿主走 UIOP。"
  #+dotcl (dotcl:getenv name)
  #-dotcl (uiop:getenv name))

(defun portable-quit (code)
  "可移植的进程退出，返回退出码 CODE。"
  #+dotcl (dotcl:quit code)
  #-dotcl (uiop:quit code))

;;; ----------------------------------------------------------------------------
;;; 主体：从环境变量取参数 → 读入所有形式 → 跨编译 → 输出 .sil
;;; ----------------------------------------------------------------------------

(let* ((inputs-env (portable-getenv "DOTCL_INPUTS"))
       (output-env (portable-getenv "DOTCL_OUTPUT")))
  (unless (and inputs-env output-env
               (> (length inputs-env) 0)
               (> (length output-env) 0))
    (format *error-output* "Error: set DOTCL_INPUTS and DOTCL_OUTPUT environment variables.~%")
    (format *error-output* "Usage: DOTCL_INPUTS=\"f1.lisp f2.lisp\" DOTCL_OUTPUT=\"out.sil\" ~A --load ~A~%"
            #+sbcl "sbcl" #+dotcl "dotcl" #-(or sbcl dotcl) "lisp"
            *load-pathname*)
    (portable-quit 1))
  (let* ((input-files (split-spaces inputs-env))
         (output-file output-env)
         (forms '()))
    ;; 把所有输入文件的顶层形式拼成一个大列表
    (dolist (input-file input-files)
      (setf forms (append forms (read-all-forms input-file))))
    ;; SBCL 模式下统一把准引用平铺成普通列表
    (setf forms (mapcar #'preprocess-sbcl-quasiquotes forms))
    ;; 若本次构建包含了 cil-stdlib.lisp（即正在做 dotcl core 的标准跨编译），
    ;; 在末尾追加一条"标准库加载完成后锁定 CL 包"的运行期指令（issue #93 step 3a）。
    ;; 这里特意用 INTERN/FIND-PACKAGE 形式，避免 SBCL 宿主在读取期就引用 DOTCL 包。
    (when (some (lambda (p) (search "cil-stdlib" (namestring p))) input-files)
      (setf forms (append forms
                          '((funcall (symbol-function
                                       (intern "LOCK-PACKAGE" (find-package "DOTCL")))
                                     "COMMON-LISP")))))
    ;; 进入跨编译模式：编译器按"无运行期帮助"的最小依赖产出指令
    (setf *cross-compiling* t)
    ;; 用 PROGN 包住多文件，确保按顺序求值
    (let* ((expr (if (= (length forms) 1)
                     (first forms)
                     `(progn ,@forms)))
           (instrs (compile-toplevel expr)))
      (if (string= output-file "/dev/stdout")
          (write-instrs instrs *standard-output*)
          (with-open-file (out output-file
                           :direction :output
                           :if-exists :supersede)
            (write-instrs instrs out)))
      (format t "dotcl-a2: ~{~a~^ + ~} -> ~a~%" input-files output-file)))
  (portable-quit 0))
