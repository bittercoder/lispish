(needs async match errors)

; A server, which is what call and tell are given.
(defn %server? [x] :returns Boolean (or (pid? x) (keyword? x)))

; The clauses of a receive as a match that says whether a message fits one: each result is true, and nothing else is false.
(defn %receive-accepting [(parsed :type (or Seq nil))] :returns (or Seq nil)
  (concat (expect (or Seq nil) (apply concat (map (fn [(clause :type (or Seq nil))]
                                                    (concat (list (first clause))
                                                            (let [guard (expect (or Seq nil) (nth 2 clause))]
                                                              (if (empty? guard) (list) (list :when (first guard))))
                                                            (list `(fn-async [] "%helper" ~(second clause)))))
                                                  parsed)))
          (if (any? %match-else? parsed) (list) (list :else false))))

; (receive pattern result... [(after milliseconds body...)]) waits, in a process, for the first message that a pattern
; fits, and gives the value of its result. The patterns are those of match, and a guard may follow a pattern, as in
; match. A message that no pattern fits is left in the mailbox for a later receive, in the order it arrived. If there is
; an after, and no message that fits comes in that many milliseconds, it is the body of the after that is run. After 0
; takes a message if one is there, and does not wait if none is. It can be used where await can.
; A timeout written any other way would be read as a pattern, and the receive would wait for ever. The clauses are
; walked as they are read, a pattern, perhaps a guard, and a result, since :after is a message like any other when it is
; a pattern. It is taken for a timeout when the time and perhaps what to do are all that is left.
(defn %receive-check-timeout [(clauses :type (or Seq nil))] :returns nil
  (unless (empty? clauses)
    (let [form (first clauses)
          following (rest clauses)
          keyword? (and (equals form :after) (not (empty? following))
                        (or (number? (first following)) (instance? (typeof System.String) (first following)))
                        (<= (count following) 2))
          misplaced? (and (list? form) (not (empty? form)) (equals (str (first form)) "after")
                          (not (empty? (rest form))) (number? (second form))
                          (not (empty? following)))]
      (when (or keyword? misplaced?)
        (%syntax-error form "Misplaced timeout" "receive: write (after milliseconds body...) as the last clause"
                       (if keyword? "this is read as a pattern" "this is not the last clause")
                       "Write (after milliseconds body...) as the last clause."))
      (unless (empty? following)
        (%receive-check-timeout
         (if (and (equals (first following) :when) (not (empty? (rest following))))
             (rest (rest (rest following)))
             (rest following)))))))

(defmacro receive [& clauses]
  "Waits, in a process, for the first message that a pattern fits, and gives the value of its result. A message that no pattern fits is left in the mailbox. An (after milliseconds body...) is run if none comes in time."
  (%receive-check-timeout clauses)
  (let [final (if (empty? clauses) nil (last clauses))
        timed? (and (list? final) (not (empty? final)) (symbol? (first final)) (equals (str (first final)) "after")
                    (odd? (count clauses)))
        arms (if timed? (take (- (count clauses) 1) clauses) clauses)
        milliseconds (if timed? (second (expect (or Seq nil) final)) nil)
        after-body (if timed? (rest (rest (expect (or Seq nil) final))) '())
        message (gensym "message")
        each (gensym "each")]
    (when (any? (fn [(clause :type (or Seq nil))]
                  (let [guard (expect (or Seq nil) (nth 2 clause))]
                    (and (not (empty? guard)) (awaits? (first guard)))))
                (expect (or Seq nil) (%match-clauses arms "receive")))
      (%union-fail "receive" "a guard cannot await, as it is run for each message that comes in"))
    (when (and timed? (< (count (expect (or Seq nil) final)) 2)) (raise-error "receive: after expects (after milliseconds body...)"
                                                                              :title "Missing timeout" :label "this after says nothing of how long to wait"
                                                                              :hint "Give the milliseconds and what to do then, as in (receive x x (after 1000 :nothing))."))
    (when (and (not timed?) (empty? arms)) (raise-error "receive: needs a pattern to wait for, or an after"
                                                        :title "Nothing to receive" :label "there is nothing to wait for"
                                                        :hint "Give a pattern and its result, as in (receive (list :done x) x)."))
    (if (empty? arms)
        `(do (await (receive-message (fn [~each] false) ~milliseconds)) ~@after-body)
        (let [parsed (expect (or Seq nil) (%match-clauses arms "receive"))
              accept `(fn [~each] "%helper" (match ~each ~@(%receive-accepting parsed)))
              ; What is accepted is the result of the clause that fits, as a function: the patterns and guards have been run
              ; once, for the message, and what is left is to run it.
              chosen `(await (~message))]
          `(let [~message (await (receive-message ~accept ~milliseconds))]
             ~(if timed?
                  `(if (receive-timeout? ~message) (do ~@after-body) ~chosen)
                  chosen))))))

; What a clause of a server gives: (reply value state) answers a call, (noreply state) does not, and (stop-server reason
; state) ends the server, or (stop-server reason value state) answers a call first.
(defn reply
  "What a call clause of a server gives to answer the call with the value, and go on with the state."
  [value state]
  (list :reply value state))

(defn noreply
  "What a server clause gives to go on with the state, without answering."
  [state]
  (list :noreply state))

(defn stop-server
  "What a server clause gives to end the server with the reason: (stop-server reason state), or (stop-server reason value state) to answer a call first."
  [reason value & more]
  (unless (or (empty? more) (empty? (rest more)))
    (%too-many "stop-server" "(stop-server reason state) or (stop-server reason value state)"))
  (if (empty? more) (list :stop reason value) (list :stop-reply reason value (first more))))

; (call server request [milliseconds]) asks a server and waits for its answer, 5 seconds unless told. The server is a pid
; or a name. It is an error if the server ends before it answers, or does not in time. Waiting for an answer takes a
; process, so from outside one, as at the top level, a process is started to ask and to pass the answer back.
; The arguments are checked before anything waits, so that a wrong one is raised at the call, awaited or not.
(defn call
  "Asks a server, which is a pid or a registered name, and waits for its answer: 5 seconds unless told. It is an error if the server ends before it answers, or does not in time."
  [server request &optional (timeout 5000)] :returns Any
  (check-arg server (%server? server) "a pid or a registered name")
  (check-arg timeout (or (nil? timeout) (and (integer? timeout) (not (neg? timeout))))
             "a number of milliseconds, 0 or more, or nil for no limit")
  (%outside-transaction-wait "call")
  (%ask (expect (or Pid Keyword) server) request timeout))

(defn-async %ask [(server :type (or Pid Keyword)) request timeout] :returns Any
  (if (%in-process?)
      (%call-answer (expect (or Seq nil) (await (%call server request timeout))))
      (let [answer (promise-chan)]
        (spawn (fn-async []
                 (try (let [said (await (%call server request timeout))]
                        (>! answer (vector true said)))
                   (catch System.Exception e (>! answer (vector false e))))))
        (let [outcome (<! answer)]
          (if (nth 0 outcome) (%call-answer (expect (or Seq nil) (nth 1 outcome))) (%call-failed (nth 1 outcome)))))))

; What stopped the process that was asking for a caller outside one, raised again for that caller.
(defn %call-failed [e] :returns Any
  (raise-error (.Message e) :title "Call failed" :label "this call failed"
               :hint "Check that the server is running and that the pid or name is its own."
               :exception e))

; What %call gives: the server's answer, or why it ended without one. The error is raised here, by whoever asked, so that
; it is shown the same from inside a process and outside one. The reason a server crashed ends in where it did, which the
; report of the crash shows, so it is left out.
(defn %call-answer [(outcome :type (or Seq nil))] :returns Any
  (if (nth 0 outcome)
      (nth 1 outcome)
      (let [message (str "call: the server ended before it answered: "
                         (System.Text.RegularExpressions.Regex:Replace (pr-str (nth 1 outcome)) " \\([^()]*line \\d+, column \\d+\\)" ""))]
        (raise-error message
                     :title "Server ended" :label "this call was not answered"
                     :hint "The server crashed or stopped before it replied. A crash is reported where it happens."
                     :exception (new System.InvalidOperationException message)))))

(defn-async %call [(server :type (or Pid Keyword)) request timeout] :returns Any
  (let [pid (if (pid? server) server (?? (whereis server) (throw (new System.InvalidOperationException (str "call: no server is registered as " (pr-str server))))))
        ref (monitor pid)]
    (send pid (list :call (self) ref request))
    (receive (list :reply r value) :when (equals r ref) (do (demonitor ref) (vector true value))
      (list :down r from reason) :when (equals r ref) (vector false reason)
      (after timeout
        (demonitor ref)
        (throw (new System.TimeoutException (str "call: no answer in " timeout " milliseconds")))))))

; (tell server message) tells a server something and does not wait. The server is a pid or a name.
(defn tell
  "Tells a server, which is a pid or a registered name, something, and does not wait."
  [server message]
  (check-arg server (%server? server) "a pid or a registered name")
  (send (expect (or Pid Keyword) server) (list :tell message))
  :ok)
