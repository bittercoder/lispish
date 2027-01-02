namespace Lispish;

public sealed partial class Evaluator
{
    // How a macro that declares no shape is written, where its parameters alone do not say it: "clauses" tells a reader
    // nothing. A shape would also change what errors, the editor's warnings and the formatter make of a call.
    internal static readonly Dictionary<string, string> WrittenSignatures = new()
    {
        ["$"] = "($ [binding...] [:culture culture] template)",
        ["->"] = "(-> x step...)",
        ["->>"] = "(->> x step...)",
        ["<!"] = "(<! ch)",
        [">!"] = "(>! ch value)",
        ["case"] = "(case x value result... [default])",
        ["check-arg"] = "(check-arg parameter test expected [option...])",
        ["defpattern"] = "(defpattern name [parameter...] body...)",
        ["defserver"] = "(defserver name clause...)",
        ["defstage"] = "(defstage name [:key value...])",
        ["defunion"] = "(defunion name [:struct] (case field...)... [(:members member...)])",
        ["after-commit"] = "(after-commit body...)", ["delay-async"] = "(delay-async ms)",
        ["dosync-async"] = "(dosync-async [:isolation level] body...)",
        ["commute!"] = "(commute! tref f arg...)",
        ["or-else"] = "(or-else branch other... [(after milliseconds body...)])",
        ["deprecate"] = "(deprecate name :since version [:use replacement])",
        ["doc"] = "(doc name)",
        ["signature"] = "(signature name)",
        ["doto"] = "(doto x step...)",
        ["flow"] = "(flow name [doc] clause...)",
        ["fstr"] = "(fstr part...)",
        ["go"] = "(go body...)",
        ["match"] = "(match x [pattern result]... [:else result])",
        ["pipeline"] = "(pipeline name source step...)",
        ["receive"] = "(receive [pattern result]... [(after milliseconds body...)])",
        ["select"] = "(select [:priority] clause... [(:default body...)])",
    };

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
            (mutable-set 1 2)          ; the type is taken from the items
            (mutable-set object 1 2)   ; a set that takes anything
            """,
        ["mutable-dict"] = """
            (mutable-dict ("a" 1) ("b" 2))
            (mutable-dict (String Object) ("a" 1))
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
            (types :record)               ; the records that can be named here
            """,
        ["require"] = """
            (require "shapes.lsp")                  ; runs the file, once
            (require "shapes.lsp" :as shapes)       ; then shapes/name
            (require "shapes.lsp" :refer (area))    ; then area
            (require "shapes.lsp" :reload true)     ; runs it again
            """,
        ["raise-error"] = """
            (raise-error "No such book")   ; an error
            (raise-error "No such book" :hint "Add it first.")   ; an error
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
        ["$"] = """
            ($ "1 + 2 = {(+ 1 2)}")            ;=> "1 + 2 = 3"
            ($ [name "Ada"] "hi {name}")      ;=> "hi Ada"
            ($ "{1234.5:N2} owed")            ;=> "1,234.50 owed"
            """,
        ["->"] = """
            (-> 5 (- 1))                      ;=> 4
            (-> "a b" (.ToUpper) (.Length))   ;=> 3
            """,
        ["->>"] = """
            (->> [1 2 3] (map inc))                ;=> (2 3 4)
            (->> [1 2 3] (filter odd?) (reduce +))  ;=> 4
            """,
        ["<!"] = """
            (def d (chan 1))
            (>! d :hi)
            (<! d)   ;=> :hi
            (def done (chan))
            (close! done)
            (<! done)   ;=> nil
            """,
        [">!"] = """
            (def d (chan 1))
            (>! d :hi)   ;=> true
            (def shut (chan))
            (close! shut)
            (>! shut 1)   ;=> false
            """,
        ["case"] = """
            (case 2 1 "one" 2 "two")        ;=> "two"
            (case :c (:a :b) 1 (:c :d) 2)   ;=> 2
            (case 9 1 "one" "many")         ;=> "many"
            """,
        ["check-arg"] = """
            (defn half [n]
              (check-arg n (even? n) "an even number")
              (/ n 2))
            (half 8)   ;=> 4
            (defn root [n]
              (check-arg n (>= n 0) "zero or more" :hint "Pass a positive number.")
              (System.Math:Sqrt n))
            """,
        ["defpattern"] = """
            (defpattern pair [a b] `(list ~a ~b))
            (match (list 1 2) (pair p q) (+ p q))   ;=> 3
            (defpattern tagged [v] `(list :tag ~v))
            (match (list :tag 1) (tagged t) t)   ;=> 1
            """,
        ["defserver"] = """
            (defserver counter
              (init [] 0)
              (tell :add total (noreply (inc total)))
              (call :get total :returns Integer (reply total total)))
            (defserver stack
              (init [start] start)
              (call (list :push item) held (reply :ok (cons item held))))
            """,
        ["defstage"] = """
            (defstage twice :kind :map :op :twice :args [] :opts []
              :output :items :doc "Passes each item twice."
              :run (fn [context] nil))
            (defstage quiet :kind :sink :op :quiet :args [] :opts []
              :output :none :doc "Drops each item."
              :run (fn [context] nil))
            """,
        ["defunion"] = """
            (defunion shape (circle radius) (square side))
            (:radius (circle 2))   ;=> 2
            (defunion light (red) (green))
            (light? (red))   ;=> true
            (defunion door (ajar) (:members (method Knock [this] Object "come in")))
            (.Knock (ajar))   ;=> "come in"
            """,
        ["delay-async"] = """
            (delay-async 10)   ; waits 10 ms
            (defn-async later [value]
              (delay-async 10)
              value)
            """,
        ["deprecate"] = """
            (defn old [] 1)
            (deprecate old :since "0.2")
            (defn size [s] (* s s))
            (defn surface [s] (size s))
            (deprecate surface :since "0.3" :use size)
            """,
        ["signature"] = """
            (signature map)
            (signature defn)
            """,
        ["doc"] = """
            (doc map)
            (doc if)
            """,
        ["doto"] = """
            (doto (new System.Text.StringBuilder)
              (.Append "a")
              (.Append "b"))
            (doto [1 2] (println))   ;=> [1 2]
            """,
        ["flow"] = """
            (flow doubles
              (numbers (flow/source (range 3)))
              (show (flow/sink println) :in numbers))
            (flow evens
              "Keeps the even numbers."
              (pipeline (range 6) (ch/filter even?) (ch/each println)))
            """,
        ["fstr"] = """
            (fstr "total: " (+ 1 2))               ;=> "total: 3"
            (fstr (:fmt "N2" 1.5))                 ;=> "1.50"
            (fstr (:each [y [1 2] :sep ", "] y))   ;=> "1, 2"
            """,
        ["go"] = """
            (def task (go (+ 1 2)))
            (await task)   ;=> 3
            (def out (chan 1))
            (go (>! out :ready))
            (<! out)   ;=> :ready
            """,
        ["match"] = """
            (match [1 2] [a b] (+ a b))                  ;=> 3
            (match 5 (? even?) :even :else :odd)         ;=> :odd
            (match 7 m :when (> m 2) :big :else :small)  ;=> :big
            """,
        ["pipeline"] = """
            (pipeline printer (range 3) (ch/each println))
            (pipeline evens
              (range 9)
              (ch/filter even? :parallel 4)
              (ch/each println))
            """,
        ["receive"] = """
            (send (self) :ping)
            (receive :ping :pong)   ;=> :pong
            (receive
              (list :add a b) (+ a b)
              (after 10 :nothing))   ;=> :nothing
            """,
        ["select"] = """
            (def a (chan 1))
            (>! a 1)
            (select ((<! a) v v))   ;=> 1
            (def b (chan))
            (select ((<! b) v v)
                    (:default :none))   ;=> :none
            """,
        ["??"] = """
            (?? nil 8080)              ;=> 8080
            (?? false true)            ;=> false
            """,
        ["add!"] = """
            (def timer (new System.Timers.Timer))
            (add! (.Elapsed timer) (fn [sender args] (println "tick")))
            """,
        ["and"] = """
            (and true (< 1 2))    ;=> true
            (and true false)      ;=> false
            (and)                 ;=> true
            """,
        ["as"] = """
            (as System.Action (fn [] (println "hi")))
            """,
        ["await"] = """
            (await (go 1))   ;=> 1
            (await (System.Threading.Tasks.Task:Delay 10))
            """,
        ["base"] = """
            (defclass Loud
              (method ToString [this] string
                (.ToUpper (base .ToString this))))
            """,
        ["cast"] = """
            (.CompareTo (cast System.IComparable 1) 2)   ;=> -1
            (.Length (cast string "ab"))                 ;=> 2
            """,
        ["check-on-error"] = """
            (defn twice [m]
              (check-on-error m (number? m) "a number" (* 2 m)))
            (twice 4)   ;=> 8
            """,
        ["cond"] = """
            (cond (< 1 0) "no" :else "yes")   ;=> "yes"
            (cond false 1 (= 1 2) 2)          ;=> nil
            """,
        ["def"] = """
            (def price 3)
            (def people ["Ada" "Alan"])
            """,
        ["defclass"] = """
            (defclass Point
              (property X int)
              (property Y int))
            (defclass Greeter
              (method Greet [this (name string)] string
                (str "hi " name)))
            """,
        ["defgeneric"] = """
            (defgeneric area [shape])
            (defgeneric combine [a b])
            """,
        ["definterface"] = """
            (definterface INamed
              (property Name string get))
            (definterface IShape
              (Area [this] double)
              (Describe [this] string "a shape"))
            """,
        ["declare"] = """
            (defn fetch [&key path url]
              (declare (exactly-one path url))
              (or path url))
            (defn paint [&key (format :plain) colour]
              "A colour is only for rich text."
              (declare (only colour :when format :rich))
              [format colour])
            """,
        ["defmacro"] = """
            (defmacro twice [form] `(do ~form ~form))
            (defmacro if-some [value & body]
              "Runs the body if the value is not nil."
              `(when (not (nil? ~value)) ~@body))
            """,
        ["defmethod"] = """
            (defgeneric kind [v])
            (defmethod kind [v] "thing")
            (defmethod kind [(v string)] "text")
            (kind "a")   ;=> "text"
            (defgeneric pair-up [a b])
            (defmethod pair-up [(a int) (b int)] (+ a b))
            """,
        ["defn"] = """
            (defn add [a b] (+ a b))
            (defn greet "Says hello." [name] (str "hi " name))
            (defn total [& numbers] (reduce + numbers))
            (defn shout [(s :type String) &optional (end "!")] :returns String (str s end))
            """,
        ["defn-async"] = """
            (defn-async wait [ms] (delay-async ms))
            (defn-async later "Gives the value after a moment." [value]
              (delay-async 10)
              value)
            """,
        ["defprotocol"] = """
            (defprotocol shape (area [s]))
            (defprotocol store
              (fetch [s key])
              (keep [s key value]))
            """,
        ["defenum"] = """
            (defenum Colour :red :amber :green)
            (defenum Strategy
              "What to do when a child ends."
              (:one-for-one "restarts the child that ended")
              (:one-for-all "restarts them all"))
            """,
        ["declare-dotnet"] = """
            (declare-dotnet System.Guid (member NewGuid :effect :effects))
            (declare-dotnet System.IO.Path :effect :pure (member GetFullPath [path] :effect :reads))
            """,
        ["declare-dotnet-assembly"] = """
            (declare-dotnet-assembly "System.Private.CoreLib" :versions "[9.0,)")
            (declare-dotnet-assembly "Wolverine.Http" :versions "[3.0,4.0)")
            """,
        ["defconstraint"] = """
            (defconstraint short :on [String List] [] :check (fn [v] (< (count v) 3))
              :error (fn [v] "must be shorter than 3"))
            (defconstraint multiple-of "The number has to divide by n." :on Integer [(n :type Integer)]
              :check (fn [value n] (= 0 (mod value n))) :error (fn [value n] (str "has to be a multiple of " n)))
            """,
        ["defconversion"] = """
            (defrecord Celsius [(degrees :type Double)])
            (defconversion [(c :type Celsius)] :returns Double (:degrees c))
            (defconversion :explicit [(d :type Double)] :returns Celsius (Celsius d))
            """,
        ["defmeta"] = """
            (defmeta owner [(team :type String)] :on #{:function})
            (defmeta route "Where it is served." [(path :type String)] :on #{:function} :repeats true)
            """,
        ["meta"] = """
            (defn old-total (:meta (since "1.0")) [] 0)
            (:version (:since (meta old-total)))   ;=> "1.0"
            (defn total [] 0)
            (meta total)   ;=> nil
            """,
        ["meta-of"] = """
            (defmeta owner [(team :type String)] :on #{:function :parameter})
            (defn pay (:meta (owner "billing")) [amount] amount)
            (:team (meta-of pay owner))   ;=> "billing"
            (meta-of pay.amount owner)   ;=> nil
            """,
        ["values-of"] = """
            (count (values-of System.DayOfWeek))  ;=> 7
            (values-of (one-of :light :dark))    ;=> ([:light nil] [:dark nil])
            """,
        ["expect"] = """
            (expect (List Integer) (list 1 2))   ;=> (1 2)
            (expect Integer "ten")               ;; an error: the value must be an Integer
            """,
        ["matches?"] = """
            (matches? (List Integer) (list 1 2))   ;=> true
            (matches? Integer "ten")               ;=> false
            """,
        ["explain"] = """
            (:at (first (explain (List Integer) (list 1 "two"))))   ;=> [1]
            (explain Integer 1)                                     ;=> ()
            """,
        ["fits?"] = """
            (fits? Integer Number)   ;=> true
            (fits? Number Integer)   ;=> false
            """,
        ["check"] = """
            (defn wait [(seconds :type Integer)] seconds)
            (:title (first (check (wait "ten"))))   ;=> "Wrong type"
            """,
        ["infer"] = """
            (= (:type (infer [1 2 3])) (quote Vector))   ;=> true
            (= (:type (infer (first [1 2]))) (quote (or Integer nil)))   ;=> true
            (:knowledge (infer (eval '(+ 1 2))))         ;=> :unknown
            """,
        ["effect-of"] = """
            (defn shout [x] (println x))
            (:effect (effect-of shout))   ;=> :effects
            (:effect (effect-of +))       ;=> :pure
            """,
        ["unknowns"] = """
            (defn answer [] 42)
            (:in (first (unknowns)))   ;=> answer
            (unknowns nope)            ;; an error: no module of that name
            """,
        ["language"] = """
            (language :types :strict)
            (defn double [(n :type Integer)] (* n 2))
            (double 2)         ;=> 4
            (language :types :lax)   ;; an error: :types is :strict or :loose
            """,
        ["strict-check"] = """
            (defn id [x] x)
            (:title (first (strict-check)))   ;=> "Result of unknown type"
            (strict-check nope)               ;; an error: no module of that name
            """,
        ["defrecord"] = """
            (defrecord book [title author])
            (:title (book "Emma" "Austen"))   ;=> "Emma"
            (defrecord point [px py])
            (point? (point 1 2))   ;=> true
            """,
        ["defunion-types"] = """
            (defrecord heads [])
            (defrecord tails [])
            (defclass Heads)
            (defclass Tails)
            (defunion-types Coin Heads Tails)
            (defclass Circle)
            (defunion-types Shape Circle)
            """,
        ["do"] = """
            (do (println "hi") 2)   ;=> 2
            (do)                    ;=> nil
            """,
        ["extend"] = """
            (defrecord square [side])
            (defprotocol shape (area [s]))
            (extend square shape
              (area [s] (* (:side s) (:side s))))
            (area (square 3))   ;=> 9
            (defprotocol named (label [v]))
            (extend string named
              (label [s] s))
            """,
        ["fn"] = """
            ((fn [v] (+ v 1)) 2)              ;=> 3
            ((fn [a & more] more) 1 2 3)      ;=> (2 3)
            (map (fn [v] (* v v)) [1 2 3])    ;=> (1 4 9)
            """,
        ["fn-async"] = """
            (def wait (fn-async [ms] (delay-async ms)))
            (await ((fn-async [v] v) 5))   ;=> 5
            """,
        ["import"] = """
            (import System.Text.StringBuilder)
            (import System.Text.StringBuilder :as Builder)
            (import (System.Net.Http HttpClient))
            """,
        ["lazy-seq"] = """
            (defn from [k] (lazy-seq (cons k (from (inc k)))))
            (take 3 (from 1))   ;=> (1 2 3)
            (lazy-seq (list 1))   ;=> (1)
            """,
        ["let"] = """
            (let [a 1] (+ a 1))              ;=> 2
            (let [a 1 b (+ a 1)] b)          ;=> 2
            (let [[a b] [1 2]] (+ a b))      ;=> 3
            """,
        ["macroexpand"] = """
            (macroexpand '(when true 1))
            (macroexpand '(-> 1 inc))
            """,
        ["macroexpand-1"] = """
            (macroexpand-1 '(when true 1))
            (macroexpand-1 '(unless false 1))
            """,
        ["macroexpand-all"] = """
            (macroexpand-all '(when true (unless false 1)))
            (macroexpand-all '(list (-> 1 inc)))
            """,
        ["module"] = """
            (module shapes (export area)
              (defn area [s] (* s s)))
            (module greetings (export hello bye)
              (defn hello [] "hi")
              (defn bye [] "bye"))
            """,
        ["modules"] = """
            (modules)   ; the modules that have been required
            """,
        ["needs"] = """
            (needs sequences)
            (needs sequences strings)
            """,
        ["new"] = """
            (new System.Text.StringBuilder)
            (new System.Text.StringBuilder "ab")
            """,
        ["or"] = """
            (or false true)    ;=> true
            (or)               ;=> false
            """,
        ["quasiquote"] = """
            `(1 ~(+ 1 1))          ;=> (1 2)
            `(1 ~@(list 2 3))      ;=> (1 2 3)
            """,
        ["quote"] = """
            'items            ;=> items
            '(+ 1 2)          ;=> (+ 1 2)
            """,
        ["raise-event"] = """
            (defclass Bell
              (event Rang System.EventHandler)
              (method Ring [this] void
                (raise-event this Rang this System.EventArgs:Empty)))
            """,
        ["recur"] = """
            (loop [k 0] (if (< k 3) (recur (inc k)) k))   ;=> 3
            (defn down [k] (if (> k 0) (recur (dec k)) k))
            (down 5)   ;=> 0
            """,
        ["reify"] = """
            (reify
              (:implements System.IDisposable
                (Dispose [this] (println "closed"))))
            (reify
              (:implements System.IComparable
                (CompareTo [this other] 0)))
            """,
        ["remove!"] = """
            (def timer (new System.Timers.Timer))
            (def tick (fn [sender args] (println "tick")))
            (add! (.Elapsed timer) tick)
            (remove! (.Elapsed timer) tick)
            """,
        ["set!"] = """
            (def count 1)
            (set! count 2)
            count   ;=> 2
            (def b (new System.Text.StringBuilder "abc"))
            (set! (.Length b) 1)
            (str b)   ;=> "a"
            """,
        ["throw"] = """
            (throw (new System.ArgumentException "bad"))   ; an error
            (try (throw (new System.Exception "no"))
              (catch System.Exception e (.Message e)))   ;=> "no"
            """,
        ["try"] = """
            (try (/ 1 0)
              (catch System.DivideByZeroException e :zero))   ;=> :zero
            (try (+ 1 2)
              (finally (println "done")))   ;=> 3
            (try (throw (new System.Exception "no"))
              (catch System.Exception e :when (= (.Message e) "no") :caught))   ;=> :caught
            """,
        ["typeof"] = """
            (typeof System.String)
            (typeof int)
            """,
        ["unless"] = """
            (unless false "ran")   ;=> "ran"
            (unless true "ran")    ;=> nil
            """,
        ["when"] = """
            (when true (println "a") 2)   ;=> 2
            (when false 2)                ;=> nil
            """,
        ["when-let"] = """
            (when-let [v (get {:a 1} :a)] (+ v 1))   ;=> 2
            (when-let [v (get {:a 1} :b)] v)         ;=> nil
            """,
        ["while"] = """
            (def k 0)
            (while (< k 3) (set! k (+ k 1)))
            k   ;=> 3
            (while false (println "never"))   ;=> nil
            """,
        ["unquote"] = """
            (def two 2)
            `(1 ~two)   ;=> (1 2)
            `(sum ~(+ 1 2))   ;=> (sum 3)
            """,
        ["unquote-splicing"] = """
            `(+ ~@(list 1 2))   ;=> (+ 1 2)
            `[0 ~@[1 2] 3]      ;=> [0 1 2 3]
            """,
        ["using"] = """
            (using [r (new System.IO.StringReader "a")]
              (.ReadLine r))   ;=> "a"
            (using [a (new System.IO.StringReader "x")
                    b (new System.IO.StringReader "y")]
              (str (.ReadLine a) (.ReadLine b)))   ;=> "xy"
            """,
        ["doseq-chan"] = """
            (def in (chan 2))
            (>! in 1)
            (close! in)
            (doseq-chan [v in] (println v))
            (def none (chan))
            (close! none)
            (doseq-chan [v none] (println v) v)
            """,
        ["loop"] = """
            (loop [k 0] (if (< k 3) (recur (inc k)) k))           ;=> 3
            (loop [k 0 sum 0] (if (< k 3) (recur (inc k) (+ sum k)) sum))  ;=> 3
            """,
        ["send"] = """
            (def helper (spawn (fn [] nil)))
            (send helper :go)
            """,
        ["dosync"] = """
            (def total (tref 0))
            (dosync (swap! total + 5))   ;=> 5
            (def from (tref 10))
            (def to (tref 0))
            (dosync
              (swap! from - 3)
              (swap! to + 3))
            (list @from @to)   ;=> (7 3)
            """,
        ["commute!"] = """
            (def total (tref 0))
            (def log (tref #{}))
            (dosync
              (commute! total + 5)
              (commute! log conj :sale))
            (list @total @log)   ;=> (5 #{:sale})
            """,
        ["or-else"] = """
            (def tea (tref 0))
            (def coffee (tref 2))
            (defn take-one [shelf] (dosync (when (= @shelf 0) (retry)) (swap! shelf dec)))
            (dosync (or-else (take-one tea) (take-one coffee)))   ;=> 1
            (dosync (or-else (take-one tea) :none))               ;=> :none
            (dosync (or-else (take-one tea) (after 10 :late)))    ;=> :late
            """,
        ["dosync-async"] = """
            (def total (tref 0))
            (await (dosync-async (swap! total inc)))   ;=> 1
            (def sale (dosync-async (when (< @total 3) (retry)) (swap! total - 3)))
            (dosync (reset! total 5))
            (await sale)                               ;=> 2
            """,
        ["after-commit"] = """
            (def seats (tref 2))
            (dosync
              (swap! seats dec)
              (after-commit (println "booked")))
            (dosync
              (swap! seats dec)
              (after-commit
                (println "booked")
                (println "sent")))
            """,
        ["tref"] = """
            (deref (tref 1))                  ;=> 1
            (deref (tref 1 :validator pos?))  ;=> 1
            """,
        ["flow/->mermaid"] = """
            (def g (flow/graph "shop"))
            (flow/->mermaid g)
            (flow/->mermaid g :key false)  ; no key under a snapshot
            """,
        ["flow/->dot"] = """
            (def g (flow/graph "shop"))
            (flow/->dot g)
            (flow/->dot g :key false)  ; no key under a snapshot
            """,
        ["flow/->svg"] = """
            (def g (flow/graph "shop"))
            (flow/->svg g)
            (flow/->svg g :theme :dark :key false)
            """,
        ["flow/graph"] = """
            (flow/graph "shop")
            (flow/graph "shop" :doc "Takes orders")
            """,
        ["flow/add-policy"] = """
            (def g (flow/graph "shop"))
            (flow/add-policy g :all :retry 3)
            (flow/add-policy g :all :retry 3 :backoff 100)
            """,
        ["flow/remove-node"] = """
            (flow chain (xs (flow/source (list 1 2))) (a (flow/map inc) :in xs) (zs (flow/sink identity) :in a) (log (flow/sink identity) :in a))
            (flow/remove-node chain 'log)
            (flow/remove-node chain 'a :splice true)
            """,
        ["flow/start"] = """
            (flow chain (xs (flow/source (list 1 2))) (a (flow/map inc) :in xs) (zs (flow/sink identity) :in a))
            (flow/start chain)
            (flow/start chain :name "nightly")
            """,
        ["flow/run"] = """
            (flow chain (xs (flow/source (list 1 2))) (a (flow/map inc) :in xs) (zs (flow/sink identity) :in a))
            (flow/run chain)
            (flow/run chain :name "nightly")
            """,
        ["flow/subscribe"] = """
            (flow chain (xs (flow/source (list 1 2))) (a (flow/map inc) :in xs) (zs (flow/sink identity) :in a))
            (def running (flow/start chain))
            (flow/subscribe running identity)
            (flow/subscribe running identity :every 100)
            """,
        ["watch"] = """
            (flow chain (xs (flow/source (list 1 2))) (a (flow/map inc) :in xs) (zs (flow/sink identity) :in a))
            (def running (flow/start chain))
            (watch running)
            (watch running :every 100)
            """,
        ["forward"] = """
            (def pid (spawn worker))
            (forward ch pid)
            (forward ch pid :tell true :on-close true)
            """,
        ["supervisor"] = """
            (spawn supervisor :one-for-one (list))
            (spawn supervisor :one-for-one (list) :max-restarts 5 :per 1000)
            """,
        ["show-frame"] = """
            (require lispish.frames :as f)
            (def stock (f/columns :n [1 2 3]))
            (show-frame stock)
            (show-frame stock :limit 2)
            """,
        ["from-async-seq"] = """
            (from-async-seq sequence)     ; no buffer
            (from-async-seq sequence 10)  ; reads up to 10 ahead
            """,
    };
}
