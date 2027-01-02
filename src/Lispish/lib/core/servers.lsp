(needs processes assume)

; Runs the server: takes a message, has the handler answer it, and goes on with the state that gives. The terminate
; function is nil unless the server has one, and then it runs as the server ends, however it does.
; What a clause gave, which is an error unless it is (reply value state), (noreply state) or one of stop-server.
(defn %server-check [result] :returns List
  (%assume List
           (if (and (list? result)
                    (any? (fn [tag] (equals (first result) tag)) (list :reply :noreply :stop :stop-reply)))
               result
               (%union-fail "defserver"
                            (str "a clause must give (reply value state), (noreply state) or (stop-server reason state), not "
                                 (pr-str result))))))

(defn-async %server-handle [handler terminate kind message state] :returns List
  (if (nil? terminate)
      (%server-check (await (handler kind message state)))
      (try (%server-check (await (handler kind message state)))
        (catch System.Exception e
          (await (terminate (list :error (.Message e)) state))
          (throw e)))))

(defn-async %server-end [terminate reason state] :returns Any
  (unless (nil? terminate) (await (terminate reason state)))
  (exit reason))

(defn-async %server-loop [handler terminate state] :returns Any
  (receive
    (list :call from ref request)
    (await (%server-answer handler terminate (await (%server-handle handler terminate :call request state)) from ref))
    (list :tell message)
    (await (%server-answer handler terminate (await (%server-handle handler terminate :tell message state)) nil nil))
    ; What ends a server that has a terminate is its parent ending, as it does not end by itself.
    (list :exit from reason) :when (and (not (nil? terminate)) (equals from (parent)))
    (await (%server-end terminate reason state))
    message
    (await (%server-answer handler terminate (await (%server-handle handler terminate :info message state)) nil nil))))

(defn-async %server-answer [handler terminate (result :type List) from ref] :returns Any
  (let [tag (if (list? result) (first result) nil)]
    (cond (equals tag :reply) (do (send (%assume Pid from) (list :reply ref (second result)))
                                (await (%server-loop handler terminate (nth 2 result))))
          (equals tag :noreply) (await (%server-loop handler terminate (second result)))
          (equals tag :stop) (await (%server-end terminate (second result) (nth 2 result)))
          (equals tag :stop-reply) (do (send (%assume Pid from) (list :reply ref (nth 2 result)))
                                     (await (%server-end terminate (second result) (nth 3 result)))))))

; (defserver name (init [params] body...) (call pattern state body...) (tell pattern state body...) (info pattern state
; body...) (terminate reason state body...)) defines name as the function of a process, which is started with (spawn name
; argument...). The arguments are those of init, which gives the first state. A call is answered by (reply value state),
; a tell and any other message by (noreply state), and the state is passed on to the next. A call that no clause fits
; crashes the server, as does an error in one. The clauses are those of match, may await, and a message of no other kind
; is info. A guard, :when test after the state name, lets a clause be passed over, and cannot await. A terminate clause runs as the server ends, with the reason and the last state: when it stops itself, when
; its parent, the process that started it, ends, as a supervisor does to shut it down, and when a clause throws, which it
; does not stop. Such a server takes exit signals as messages, and those of processes other than its parent are info.
; A call, tell or info clause is (kind pattern state body...), or (kind pattern state :when test body...). A call clause
; may say what it replies with, as :returns type after the state. Both the test and the body see the names of the pattern
; and, over them, the state.
(defn %server-typed? [(clause :type List)] :returns Boolean
  (and (equals (str (first clause)) "call") (> (count clause) 3) (equals (nth 3 clause) :returns)))

; What follows the state and the type.
(defn %server-tail [(clause :type List)] :returns Seq
  (drop (if (%server-typed? clause) 5 3) clause))

(defn %server-guarded? [(clause :type List)] :returns Boolean
  (equals (first (%server-tail clause)) :when))

; The value that a clause replies with, in a list, or nil where it replies with none.
(defn %server-reply-of [result] :returns (or Seq nil)
  (when (and (list? result) (not (empty? result)))
    (cond (equals (first result) :reply) (list (second result))
          (equals (first result) :stop-reply) (list (nth 2 result)))))

; The body of a call clause that says what it replies with, which is checked before the reply is sent.
(defn %server-typed-body [name (clause :type List) (body :type Seq)] :returns List
  (%assume List
           (let [type (nth 4 clause)
                 written (first (reverse body))]
             `(let [result# (do ~@body)
                    replied# (%server-reply-of result#)]
                (if (or (nil? replied#) (matches? ~type (first replied#)))
                    result#
                    (%syntax-error (quote ~written) "Wrong reply"
                                   (str ~(str "defserver: " name " replies with " (pr-str type) " to " (pr-str (second clause))
                                              ", but the reply is ")
                                        (pr-str (first replied#)))
                                   (str "this replies " (pr-str (first replied#)))
                                   ~(str "Reply with a value of the type " (pr-str type) ", or change the clause's :returns.")
                                   (quote ~type) "the clause says it replies with this"))))))

(defn %server-arm [name (clause :type List) state] :returns Seq
  (let [named (fn [code] `(let [~(nth 2 clause) ~state] ~@code))
        guarded (%server-guarded? clause)
        tail (%server-tail clause)
        body (if guarded (drop 2 tail) tail)]
    (append (list (second clause))
            (append (if guarded (list :when (named (list (second tail)))) '())
                    (list (named (if (%server-typed? clause) (list (%server-typed-body name clause body)) body)))))))

(def %server-kinds '("init" "call" "tell" "info" "terminate"))

(defn %server-fail [part title message hint] :returns Nothing
  (%assume Nothing (%syntax-error part title (str "defserver: " message) message hint)))

(defn %server-article [kind]
  (if (any? (fn [k] (equals k kind)) '("init" "info")) "an" "a"))

; The shape of each kind of clause, to show one that doesn't have it.
(defn %server-shape [kind]
  (cond (equals kind "init") "(init [parameter...] body...)"
        (equals kind "terminate") "(terminate reason state body...)"
        :else (str "(" kind " pattern state body...)")))

(defn %server-misshapen [clause kind] :returns Nothing
  (%server-fail clause "Bad clause"
                (str (%server-article kind) " " kind " clause is " (%server-shape kind))
                (str "Write it as " (%server-shape kind) ".")))

; Whether code is a reply, which only a call clause can give.
(defn %server-replies? [code]
  (and (list? code) (not (empty? code))
       (or (equals (str (first code)) "reply")
           (and (equals (str (first code)) "stop-server") (= (count code) 4)))))

; What a handler does with a message that no call or tell clause fits: it says what the clauses do take, and the nearest
; of them. It is put into the handler, not called by it, so that no helper is shown among the calls.
(defn %server-unfit [name kind message (clauses :type Seq)] :returns List
  (%assume List
           (let [patterns (%assume (Seq String)
                                   (apply list (map (fn [clause] (pr-str (second (%assume List clause)))) clauses)))
                 taken (join " " patterns)]
             `(%unknown-pattern (quote ~name) "No clause fits"
                                (str ~(str "defserver: no " kind " clause fits ") (pr-str ~message))
                                ~(str name " has no " kind " clause for this")
                                (pr-str ~message) (quote ~patterns)
                                ~(if (empty? patterns)
                                     (str "It has no " kind " clauses.")
                                     (str "The " kind " clauses take " taken "."))))))

; A tell, or any other message, has nobody waiting for an answer.
(defn %server-unanswered [name kind code] :returns List
  `(let [result# ~code]
     (if (and (list? result#) (any? (fn [tag#] (equals (first result#) tag#)) (list :reply :stop-reply)))
         (%syntax-error (quote ~name) "Reply with no caller"
                        (str ~(str "defserver: a " kind " clause has no caller to reply to, but it gave ") (pr-str result#))
                        ~(str "a " kind " clause of " name " replied")
                        "Give (noreply state), or (stop-server reason state).")
         result#)))

; Only a call, tell or info clause takes a guard, after the state.
(defn %server-check-clause [clause] :returns Any
  (unless (and (list? clause) (not (empty? clause)) (symbol? (first clause)))
    (%server-fail clause "Bad clause"
                  (str "a clause is a list that starts with init, call, tell, info or terminate, not " (pr-str clause))
                  "Write (init [parameter...] body...), or (call pattern state body...)."))
  (let [clause (%assume List clause)
        kind (str (first clause))
        fail (fn [message hint] (%server-fail clause "Bad clause" message hint))
        state-name (fn []
                     (unless (symbol? (nth 2 clause))
                       (fail (str (%server-article kind) " " kind " clause takes a name for the state, not "
                                  (pr-str (nth 2 clause)))
                             (str "Write it as " (%server-shape kind) "."))))]
    (unless (any? (fn [k] (equals k kind)) %server-kinds)
      (%unknown-word (first clause) "Unknown clause" (str "defserver: unknown clause " kind)
                     (str "defserver has no " kind " clause") %server-kinds "clauses"))
    (cond (equals kind "init")
          (unless (and (> (count clause) 1) (list? (%binding-list (second clause) "defserver"))) (%server-misshapen clause kind))
          (and (not (equals kind "call")) (equals (first (drop 3 clause)) :returns))
          (%server-fail (nth 3 clause) "Bad clause"
                        (str "only a call clause replies, so " (%server-article kind) " " kind " clause takes no :returns")
                        "Take out :returns and its type.")
          (equals kind "terminate")
          (do (when (any? (fn [form] (equals form :when)) (take 2 (drop 2 clause)))
                (fail "a terminate clause cannot have a :when guard. Test the value with when or cond in its body"
                      "Take out :when and its test."))
            (when (< (count clause) 3) (%server-misshapen clause kind))
            (state-name))
          (equals (first (drop 2 clause)) :returns)
          (fail (str "write :returns after the state name: (call pattern state :returns type body...)")
                "Move :returns and its type so that they follow the name of the state.")
          (any? (fn [form] (equals form :when)) (take 1 (drop 2 clause)))
          (fail (str "write :when after the state name: (" kind " pattern state :when test body...)")
                "Move :when and its test so that they follow the name of the state.")
          (and (not (equals kind "call")) (%server-replies? (first (reverse clause))))
          (%server-fail (first (reverse clause)) "Reply with no caller"
                        (str "a " kind " clause has no caller to reply to")
                        "Give (noreply state), or (stop-server reason state).")
          (and (%server-typed? clause) (< (count clause) 6))
          (fail "a call clause with :returns needs a type and a body" "Write (call pattern state :returns type body...).")
          (and (%server-typed? clause) (equals (first (drop 5 clause)) :when) (< (count clause) 8))
          (fail "a call clause with :when needs a test and a body"
                "Write (call pattern state :returns type :when test body...).")
          (and (%server-guarded? clause) (equals (first (drop 5 clause)) :returns))
          (fail "write :returns before :when: (call pattern state :returns type :when test body...)"
                "Move :returns and its type in front of :when.")
          (%server-guarded? clause)
          (do (cond (< (count (%server-tail clause)) 3) (fail (str "a " kind " clause with :when needs a test and a body")
                                                              (str "Write (" kind " pattern state :when test body...)."))
                    (awaits? (second (%server-tail clause)))
                    (fail (str "a " kind " clause's guard cannot await. Await in the body instead")
                          "Move the await into the body."))
            (state-name))
          (< (count clause) 4) (%server-misshapen clause kind)
          :else (state-name))))

; There is one init and at most one terminate, as only the first would be used.
(defn %server-check-once [(clauses :type Seq) kind] :returns Any
  (let [found (%assume (Seq Any)
                       (apply list (filter (fn [clause] (equals (str (first (%assume List clause))) kind)) clauses)))]
    (when (> (count found) 1)
      (%syntax-error (second found) "Clause written twice" (str "defserver: there is more than one " kind " clause")
                     (str "a second " kind " clause") (str "Keep one " kind " clause.")
                     (first found) "the first one"))))

(defn %server-clauses [(clauses :type Seq) kind] :returns Seq
  (filter (fn [clause] (equals (str (first (%assume List clause))) kind)) clauses))

(defmacro defserver [name & clauses]
  "Defines name as the function of a process, which is started with (spawn name argument...). Its clauses are init, which gives the first state, and call, tell, info and terminate, whose patterns are those of match. A call clause may say what it replies with, as :returns type after its state name. A call, tell or info clause may then have :when test."
  (let [_ (doseq [clause clauses] (%server-check-clause clause))
        _ (doseq [kind '("init" "terminate")] (%server-check-once clauses kind))
        init (first (%server-clauses clauses "init"))
        terminate (first (%server-clauses clauses "terminate"))
        handler (gensym "handler")
        kind (gensym "kind")
        message (gensym "message")
        state (gensym "state")
        args (gensym "args")
        server (%server-definition (str name) (cons 'defserver (cons name clauses)))
        types (map (fn [clause] (nth 4 (%assume List clause)))
                   (filter (fn [clause] (%server-typed? (%assume List clause))) clauses))
        arms (fn [of]
               (apply concat (map (fn [clause] (%server-arm name (%assume List clause) state)) (%server-clauses clauses of))))
        otherwise (fn [of]
                    (if (equals of "info")
                        `(:else (noreply ~state))
                        `(:else ~(%server-unfit name of message (%server-clauses clauses of)))))]
    (when (nil? init) (%union-fail "defserver" "needs an (init [params] body...) clause"))
    `(do
       (defn-async ~name [& ~args]
         (%server-enter ~server)
         (let [~handler (fn-async [~kind ~message ~state]
                          (cond (equals ~kind :call) (match ~message ~@(arms "call") ~@(otherwise "call"))
                                (equals ~kind :tell)
                                ~(%server-unanswered name "tell" `(match ~message ~@(arms "tell") ~@(otherwise "tell")))
                                :else ~(%server-unanswered name "info" `(match ~message ~@(arms "info") ~@(otherwise "info")))))
               ~state (await (apply (fn-async ~(second init) ~@(rest (rest init))) ~args))]
           ~@(if (nil? terminate) '() '((trap-exit true)))
           (await (%server-loop ~handler
                                ~(if (nil? terminate)
                                     nil
                                     `(fn-async [~(second (%assume List terminate)) ~(nth 2 (%assume List terminate))]
                                        ~@(rest (rest (rest (%assume List terminate))))))
                                ~state))))
       (%server-mark ~name ~server)
       ; A type that cannot be read is reported where the server is defined, and not at the first reply.
       ~@(map (fn [type] `(matches? ~type nil)) types)
       ~name)))

; The words of defendpoints, which is a form of the web host. They are here so that lispish check, which does not load
; the host, can tell a clause that it does not have.
(def %endpoint-verbs '("get" "post" "put" "delete" "patch" "head" "options"))
(def %endpoint-options '(":prefix" ":meta" ":assembly-load-context"))
(def %endpoint-shape
  "An endpoint is (verb route [parameter...] body...), as in (get \"/todos\" [] string \"x\").")

(defn %endpoint-fail [part message label hint] :returns Nothing
  (%assume Nothing (%syntax-error part "Bad endpoint" (System.String:Concat "defendpoints: " message) label hint)))

(defn %endpoint-one-of? [x (xs :type Seq)] :returns Boolean (any? (fn [y] (equals x y)) xs))

; What can be told of a clause from its words alone, which lispish check also does.
(defn %check-endpoint-words [clause] :returns Any
  (unless (and (list? clause) (not (empty? clause)))
    (%endpoint-fail clause "expected (verb route [parameter...] body...)" "this is not an endpoint" %endpoint-shape))
  (let [clause (%assume List clause)
        verb (first clause)]
    (cond
     (keyword? verb)
     (do
       (%old-option clause "defendpoints")
       (unless (%endpoint-one-of? (pr-str verb) %endpoint-options)
         (%unknown-word verb "Unknown option" (System.String:Concat "defendpoints: unknown option " (pr-str verb))
                        "defendpoints has no such option" %endpoint-options "options")))
     (not (%endpoint-one-of? (pr-str verb) %endpoint-verbs))
     (%unknown-word verb "Unknown verb" (System.String:Concat "defendpoints: unknown verb " (pr-str verb) ", expected get, post, put, delete, patch, head or options")
                    "this is not a verb" %endpoint-verbs "verbs")
     :else
     ; The body follows the route, the parameters and a return type, if one is written.
     (let [after (rest (rest (rest clause)))]
       (%old-attributes (if (and (not (empty? after)) (symbol? (first after))) (rest after) after) "defendpoints")))))
