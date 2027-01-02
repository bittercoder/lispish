(needs processes errors assume)

; (child id function argument...) says how a supervisor starts a child, and by what name it knows it. A child is restarted
; when it ends, whatever the reason, unless it is made (transient child), which is restarted only when it ends in a
; crash, or (temporary child), which never is.
(defn child
  "Says how a supervisor starts a child, and by what name it knows it. It is restarted whenever it ends, unless it is made transient or temporary."
  [id function & args] :returns List
  (check-arg function (%function? function) "a child's function")
  (list :child id function args :permanent))

(defn %child-spec? [spec] :returns Boolean
  (%assume Boolean (and (list? spec) (= (count spec) 5) (equals (first spec) :child) (%function? (nth 2 spec)))))

(defn %child-with-restart [spec restart] (list :child (nth 1 spec) (nth 2 spec) (nth 3 spec) restart))

(defn permanent
  "Gives the child spec, made to be restarted whenever it ends."
  [spec]
  (check-arg spec (%child-spec? spec) "a child spec, from child")
  (%child-with-restart spec :permanent))

(defn transient
  "Gives the child spec, made to be restarted only when it ends in a crash."
  [spec]
  (check-arg spec (%child-spec? spec) "a child spec, from child")
  (%child-with-restart spec :transient))

(defn temporary
  "Gives the child spec, made never to be restarted."
  [spec]
  (check-arg spec (%child-spec? spec) "a child spec, from child")
  (%child-with-restart spec :temporary))

; What a supervisor knows of each child that it has: (spec pid), in the order they were started.
(defn %child-start [(spec :type List)]
  (list spec (apply spawn-link (concat (list (nth 2 spec)) (%assume Seq (nth 3 spec))))))

(defn %children-start [specs] :returns Seq
  (if (empty? (%assume Seq specs))
      (list)
      (let [entry (%child-start (%assume List (first (%assume Seq specs))))]
        (concat (list entry) (%children-start (rest (%assume Seq specs)))))))

; What an option's value is wrong for, or nil. The limits are only compared with, so they need not be whole.
(defn %entry-index [(running :type Seq) pid (at :type Integer)] :returns Integer
  (if (equals (second (%assume List (first running))) pid) at (%entry-index (rest running) pid (+ at 1))))

; Ends a child, asking it to shut down and, if it has not in 5 seconds, killing it. Nothing of it is left in the mailbox.
(defn-async %child-shutdown [(pid :type Pid)] :returns Any
  (unlink pid)
  (let [ref (monitor pid)]
    (exit pid :shutdown)
    (receive
      (list :down r from reason) :when (equals r ref) nil
      (after 5000
        (exit pid :kill)
        (receive (list :down r from reason) :when (equals r ref) nil)))
    (receive
      (list :exit from reason) :when (equals from pid) nil
      (after 0 nil))))

; Ends the children, in the order given, which is the opposite of the order they were started in.
(defn-async %children-shutdown [(entries :type Seq)] :returns Any
  (unless (empty? entries)
    (await (%child-shutdown (%assume Pid (second (%assume List (first entries))))))
    (await (%children-shutdown (rest entries)))))

(defn-async %supervisor-restart
  [strategy (running :type Seq) (entry :type List) reason (restarts :type Seq) (limit :type Number) (period :type Number)]
  :returns Any
  (let [running (%assume (Seq (List Any)) running)
        restart (nth 4 (%assume List (first entry)))
        wanted (cond (equals restart :permanent) true
                     (equals restart :transient) (not (or (equals reason :normal) (equals reason :shutdown)))
                     :else false)
        others (filter (fn [e] (not (equals (second e) (second entry)))) running)]
    (if (not wanted)
        (await (%supervisor-loop strategy others restarts limit period))
        (let [now System.Environment:TickCount64
              recent (concat (filter (fn [at] (< (- (%assume Integer now) (%assume Integer at)) period)) restarts) (list now))]
          (if (> (count recent) limit)
              (do (await (%children-shutdown (reverse running))) (exit :shutdown))
              (let [index (%entry-index running (second entry) 0)
                    from (if (equals strategy :one-for-all) 0 index)
                    to (if (equals strategy :one-for-one) (+ index 1) (count running))
                    segment (%assume (Seq (List Any)) (apply list (take (- to from) (drop from running))))
                    stopping (filter (fn [e] (not (equals (second e) (second entry)))) segment)
                    ; In the order they were started: the one that ended, and the others that are not temporary.
                    starting (filter (fn [e] (or (equals (second e) (second entry))
                                                 (not (equals (nth 4 (first e)) :temporary))))
                                     segment)]
                (do (await (%children-shutdown (reverse stopping)))
                  (await (%supervisor-loop strategy
                                           (concat (take from running)
                                                   (%children-start (apply list (map first (%assume Seq (apply list starting)))))
                                                   (drop to running))
                                           recent limit period)))))))))

(defn-async %supervisor-loop [strategy (running :type Seq) (restarts :type Seq) (limit :type Number) (period :type Number)]
  :returns Any
  (receive
    (list :exit from reason)
    (let [running (%assume (Seq (List Any)) running)
          entry (first (filter (fn [e] (equals (second e) from)) running))]
      (if (nil? entry)
          (do (await (%children-shutdown (reverse running))) (exit reason))
          (await (%supervisor-restart strategy running entry reason restarts limit period))))
    (list :call from ref :which-children)
    (do (send (%assume Pid from) (list :reply ref (apply list (map (fn [e] (list (nth 1 (%assume List (first e))) (second e))) (%assume (Seq (List Any)) running)))))
      (await (%supervisor-loop strategy running restarts limit period)))
    other (await (%supervisor-loop strategy running restarts limit period))))

; (supervisor strategy children option...) is the function of a process that starts the children, linked to it, and
; starts one again when it ends. The strategy is :one-for-one, which restarts the child that ended, :one-for-all, which
; ends the others too and restarts all, or :rest-for-one, which restarts it and those started after it. A supervisor
; that has restarted more than :max-restarts (3) children in :per (5000) milliseconds gives up, and ends them and itself
; with the reason :shutdown. It ends its children when it is told to, as by (exit supervisor :shutdown), or when the
; process that started it ends. (call supervisor :which-children) gives (id pid) of those that are running.
(defn-async supervisor
  "The function of a process that starts the children, linked to it, and starts one again when it ends."
  [(strategy :type (one-of (:one-for-one "restarts the child that ended")
                           (:one-for-all "ends the others too and restarts all")
                           (:rest-for-one "restarts it and those started after it")))
   children
   &key (max-restarts 3 "how many restarts there may be within :per before the supervisor gives up")
   (per 5000 "the time in milliseconds that :max-restarts is counted in")]
  :returns Any
  (unless (and (number? max-restarts) (or (pos? max-restarts) (zero? max-restarts)))
    (raise-error (str "supervisor: :max-restarts is a number, 0 or more, not " (pr-str max-restarts))
                 :title "Bad option" :blame max-restarts :label "this is the wrong value"
                 :hint "Give :max-restarts a number, 0 or more."))
  (unless (and (number? per) (pos? per))
    (raise-error (str "supervisor: :per is a number of milliseconds, more than 0, not " (pr-str per))
                 :title "Bad option" :blame per :label "this is the wrong value"
                 :hint "Give :per a number of milliseconds, more than 0."))
  (check-arg children (%seqable? children) "a list of child specs")
  (doseq [spec children]
    (unless (%child-spec? spec)
      (raise-error (str "supervisor: a child is made with (child id function argument...), not " (pr-str spec))
                   :title "Bad child" :blame children :label "a child here is not a child spec"
                   :hint "Make each child with child, permanent, transient or temporary.")))
  (trap-exit true)
  (let [running (%children-start children)]
    (await (%supervisor-loop strategy running (list) (%assume Number max-restarts) (%assume Number per)))))
