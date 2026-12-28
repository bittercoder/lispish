namespace Lispish;

public sealed partial class Evaluator
{
    // Calls with and without the parts that can be left out, shown by the editor's preview in place of the one example
    // that an error gives. A test runs each line that ends in ;=> and compares the result.
    private static readonly Dictionary<string, string> Usages = new()
    {
        ["if"] = """
            (if true "yes" "no")   ;=> "yes"
            (if false "yes" "no")  ;=> "no"
            (if false "yes")       ;=> nil
            """,
        ["if-let"] = """
            (if-let [x (get {:a 1} :a)] x :none)  ;=> 1
            (if-let [x (get {:a 1} :b)] x :none)  ;=> :none
            (if-let [x (get {:a 1} :b)] x)        ;=> nil
            """,
        ["get"] = """
            (get {:a 1} :a)    ;=> 1
            (get {:a 1} :b)    ;=> nil
            (get {:a 1} :b 0)  ;=> 0
            """,
        ["nth"] = """
            (nth [10 20 30] 1)     ;=> 20
            (nth [10 20 30] 5)     ;=> nil
            (nth [10 20 30] 5 :x)  ;=> :x
            """,
        ["reduce"] = """
            (reduce + [1 2 3])     ;=> 6
            (reduce + 10 [1 2 3])  ;=> 16
            (reduce + [])          ;=> nil
            """,
        ["join"] = """
            (join ["a" "b"])       ;=> "ab"
            (join ", " ["a" "b"])  ;=> "a, b"
            """,
        ["sort"] = """
            (sort [2 3 1])    ;=> (1 2 3)
            (sort > [2 3 1])  ;=> (3 2 1)
            """,
        ["sort-by"] = """
            (sort-by count ["ccc" "a"])    ;=> ("a" "ccc")
            (sort-by count > ["a" "ccc"])  ;=> ("ccc" "a")
            """,
        ["range"] = """
            (range 3)                ;=> (0 1 2)
            (range 1 4)              ;=> (1 2 3)
            (range 0 10 5)           ;=> (0 5)
            (take 3 (range))         ;=> (0 1 2)
            """,
        ["-"] = """
            (- 10 3 2)  ;=> 5
            (- 10)      ;=> -10
            """,
        ["/"] = """
            (/ 12 2 3)  ;=> 2
            (/ 4)       ;=> 1/4
            """,
        ["pad-left"] = """
            (pad-left 4 7)      ;=> "   7"
            (pad-left 4 7 \0)   ;=> "0007"
            """,
        ["pad-right"] = """
            (pad-right 4 7)     ;=> "7   "
            (pad-right 4 7 \.)  ;=> "7..."
            """,
        ["center"] = """
            (center 5 "a")     ;=> "  a  "
            (center 5 "a" \*)  ;=> "**a**"
            """,
        ["dotimes"] = """
            (dotimes [i 3] i)    ;=> nil
            (dotimes [i 3 i] i)  ;=> 3
            """,
        ["for"] = """
            (for [x [1 2 3]] (* x x))                ;=> (1 4 9)
            (for [x [1 2 3] :when (odd? x)] x)       ;=> (1 3)
            (for [x [1 2 3] :while (< x 3)] x)       ;=> (1 2)
            (for [x [1 2] :let [y (* x 10)]] y)      ;=> (10 20)
            """,
        ["doseq"] = """
            (doseq [x [1 2 3]] (println x))                 ;=> nil
            (doseq [x [1 2 3] :when (odd? x)] (println x))  ; prints 1 and 3
            (doseq [x [1 2 3] :while (< x 3)] (println x))  ; prints 1 and 2
            """,
        ["atom"] = """
            (deref (atom 1))                  ;=> 1
            (deref (atom 1 :validator pos?))  ;=> 1
            (def n (atom 1 :validator pos?))
            (reset! n -1)                     ; an error: the validator refuses it
            """,
        ["agent"] = """
            (error-mode (agent 0))                        ;=> :fail
            (error-mode (agent 0 :error-mode :continue))  ;=> :continue
            (error-mode (agent 0 :error-handler (fn [a e] nil)))  ;=> :continue
            """,
        ["chan"] = """
            (chan)           ; no buffer: a put waits for a take
            (chan 10)        ; a put waits when 10 values are unread
            (chan 10 :drop)  ; when full, the new value is dropped
            (chan 10 :slide) ; when full, the oldest is dropped
            """,
        ["alts"] = """
            (def c (chan))
            (await (alts [c] :default :none))  ;=> [:none :default]
            (await (alts [c]))                 ; waits until c has a value
            """,
        ["close!"] = """
            (close! (chan))         ; takers then get nil
            (close! (chan) "lost")  ; takers are given this error
            """,
        ["exit"] = """
            (exit :normal)           ; ends the process that runs it
            (exit worker :shutdown)  ; asks another process to end
            """,
        ["call"] = """
            (call server :total)        ; waits up to 5 seconds
            (call server :total 30000)  ; waits up to 30 seconds
            """,
        ["group-join"] = """
            (group-join :workers)         ; the process that runs it
            (group-join :workers worker)  ; another process
            """,
        ["group-leave"] = """
            (group-leave :workers)         ; the process that runs it
            (group-leave :workers worker)  ; another process
            """,
        ["mailbox->chan"] = """
            (mailbox->chan)             ; every message, holding 16
            (mailbox->chan :job)        ; only messages tagged :job
            (mailbox->chan :job 100)    ; holding up to 100
            """,
        ["sharing-check"] = """
            (sharing-check)          ; returns the mode, :warn at first
            (sharing-check :strict)  ; sets it
            """,
        ["mutable-set"] = """
            (mutable-set 1 2)        ; the type is taken from the items
            (mutable-set Object 1 2) ; a set that takes anything
            """,
        ["mutable-dict"] = """
            (mutable-dict ("a" 1))                  ; String to Int64
            (mutable-dict (String Object) ("a" 1))  ; any value
            """,
        ["defexception"] = """
            (defexception Lost [])  ; derives from System.Exception
            (defexception Missing :base System.ArgumentException [name])
            """,
        ["parinfer-indent"] = """
            (parinfer-indent "(+ 1 2")            ;=> "(+ 1 2)"
            (parinfer-indent "(+ 1 2" :cursor 2)  ;=> ("(+ 1 2)" 2)
            """,
        ["parinfer-paren"] = """
            (parinfer-paren "(+ 1 2)")            ;=> "(+ 1 2)"
            (parinfer-paren "(+ 1 2)" :cursor 2)  ;=> ("(+ 1 2)" 2)
            """,
        ["parinfer-smart"] = """
            (parinfer-smart "(a)" "(a b")            ;=> "(a b)"
            (parinfer-smart "(a)" "(a b" :cursor 4)  ;=> ("(a b)" 4)
            """,
        ["format-code"] = """
            (format-code "(+ 1\n2)")            ; keeps your line breaks
            (format-code "(+ 1 2)" :width 40)   ; also breaks long lines
            """,
        ["reflect"] = """
            (reflect System.String)            ; static members
            (reflect System.String :instance)  ; instance members
            (reflect System.String :all)       ; both
            """,
        ["names"] = """
            (names)         ; every name
            (names :macro)  ; only macros
            """,
        ["namespaces"] = """
            (namespaces)                   ; the top level ones
            (namespaces System)            ; directly inside System
            (namespaces System :recursive) ; at any depth
            """,
        ["types"] = """
            (types System.IO)             ; directly in System.IO
            (types System.IO :recursive)  ; and in namespaces inside it
            """,
        ["require"] = """
            (require "shapes.lsp")                  ; runs the file, once
            (require "shapes.lsp" :as shapes)       ; then shapes/name
            (require "shapes.lsp" :refer (area))    ; then area
            (require "shapes.lsp" :reload true)     ; runs it again
            """,
        ["raise-error"] = """
            (raise-error "No such book")
            (raise-error "No such book" :hint "Add it first.")
            """,
        ["chan-put"] = """
            (chan-put ch 1)        ; waits until there is room
            (chan-put ch 1 token)  ; a CancellationToken can end the wait
            """,
        ["chan-take"] = """
            (chan-take ch)        ; waits for a value
            (chan-take ch token)  ; a CancellationToken can end the wait
            """,
        ["to-writer"] = """
            (to-writer ch writer)             ; completes the writer
            (to-writer ch writer :keep-open)  ; leaves it open
            """,
        ["from-reader"] = """
            (from-reader reader)     ; no buffer
            (from-reader reader 10)  ; reads up to 10 ahead
            """,
        ["from-async-seq"] = """
            (from-async-seq sequence)     ; no buffer
            (from-async-seq sequence 10)  ; reads up to 10 ahead
            """,
    };
}
