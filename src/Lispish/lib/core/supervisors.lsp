(needs processes errors)

; (child id function argument...) says how a supervisor starts a child, and by what name it knows it. A child is restarted
; when it ends, whatever the reason, unless it is made (transient child), which is restarted only when it ends in a
; crash, or (temporary child), which never is.
(define (child id function & args)
  "Says how a supervisor starts a child, and by what name it knows it. It is restarted whenever it ends, unless it is made transient or temporary."
  (check-arg function (%function? function) "a child's function")
  (list :child id function args :permanent))

(define (%child-spec? spec)
  (and (list? spec) (= (count spec) 5) (equals (first spec) :child) (%function? (nth 2 spec))))

(define (%child-with-restart spec restart) (list :child (nth 1 spec) (nth 2 spec) (nth 3 spec) restart))

(define (permanent spec)
  "Gives the child spec, made to be restarted whenever it ends."
  (check-arg spec (%child-spec? spec) "a child spec, from child")
  (%child-with-restart spec :permanent))

(define (transient spec)
  "Gives the child spec, made to be restarted only when it ends in a crash."
  (check-arg spec (%child-spec? spec) "a child spec, from child")
  (%child-with-restart spec :transient))

(define (temporary spec)
  "Gives the child spec, made never to be restarted."
  (check-arg spec (%child-spec? spec) "a child spec, from child")
  (%child-with-restart spec :temporary))

; What a supervisor knows of each child that it has: (spec pid), in the order they were started.
(define (%child-start spec)
  (list spec (apply spawn-link (concat (list (nth 2 spec)) (nth 3 spec)))))

(define (%children-start specs)
  (if (empty? specs)
      (list)
      (let (entry (%child-start (first specs)))
        (concat (list entry) (%children-start (rest specs))))))

; What an option's value is wrong for, or nil. The limits are only compared with, so they need not be whole.
(define (%supervisor-wrong key value)
  (cond (equals key :max-restarts)
        (unless (and (number? value) (or (pos? value) (zero? value))) "a number, 0 or more")
        :else (unless (and (number? value) (pos? value)) "a number of milliseconds, more than 0")))

(define (%supervisor-option options key default)
  (cond (empty? options) default
        (equals (first options) key) (second options)
        :else (%supervisor-option (rest (rest options)) key default)))

(define (%entry-index running pid at)
  (if (equals (second (first running)) pid) at (%entry-index (rest running) pid (+ at 1))))

; Ends a child, asking it to shut down and, if it has not in 5 seconds, killing it. Nothing of it is left in the mailbox.
(define-async (%child-shutdown pid)
  (unlink pid)
  (let (ref (monitor pid))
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
(define-async (%children-shutdown entries)
  (unless (empty? entries)
    (await (%child-shutdown (second (first entries))))
    (await (%children-shutdown (rest entries)))))

(define-async (%supervisor-restart strategy running entry reason restarts limit period)
  (let (restart (nth 4 (first entry))
        wanted (cond (equals restart :permanent) true
                     (equals restart :transient) (not (or (equals reason :normal) (equals reason :shutdown)))
                     :else false)
        others (filter (lambda (e) (not (equals (second e) (second entry)))) running))
    (if (not wanted)
        (await (%supervisor-loop strategy others restarts limit period))
        (let (now System.Environment:TickCount64
              recent (concat (filter (lambda (at) (< (- now at) period)) restarts) (list now)))
          (if (> (count recent) limit)
              (do (await (%children-shutdown (reverse running))) (exit :shutdown))
              (let (index (%entry-index running (second entry) 0)
                    from (if (equals strategy :one-for-all) 0 index)
                    to (if (equals strategy :one-for-one) (+ index 1) (count running))
                    segment (apply list (take (- to from) (drop from running)))
                    stopping (filter (lambda (e) (not (equals (second e) (second entry)))) segment)
                    ; In the order they were started: the one that ended, and the others that are not temporary.
                    starting (filter (lambda (e) (or (equals (second e) (second entry))
                                                     (not (equals (nth 4 (first e)) :temporary))))
                                     segment))
                (do (await (%children-shutdown (reverse stopping)))
                  (await (%supervisor-loop strategy
                                           (concat (take from running)
                                                   (%children-start (apply list (map first (apply list starting))))
                                                   (drop to running))
                                           recent limit period)))))))))

(define-async (%supervisor-loop strategy running restarts limit period)
  (receive
    (list :exit from reason)
    (let (entry (first (filter (lambda (e) (equals (second e) from)) running)))
      (if (nil? entry)
          (do (await (%children-shutdown (reverse running))) (exit reason))
          (await (%supervisor-restart strategy running entry reason restarts limit period))))
    (list :call from ref :which-children)
    (do (send from (list :reply ref (apply list (map (lambda (e) (list (nth 1 (first e)) (second e))) running))))
      (await (%supervisor-loop strategy running restarts limit period)))
    other (await (%supervisor-loop strategy running restarts limit period))))

; (supervisor strategy children option...) is the function of a process that starts the children, linked to it, and
; starts one again when it ends. The strategy is :one-for-one, which restarts the child that ended, :one-for-all, which
; ends the others too and restarts all, or :rest-for-one, which restarts it and those started after it. A supervisor
; that has restarted more than :max-restarts (3) children in :per (5000) milliseconds gives up, and ends them and itself
; with the reason :shutdown. It ends its children when it is told to, as by (exit supervisor :shutdown), or when the
; process that started it ends. (call supervisor :which-children) gives (id pid) of those that are running.
(define-async (supervisor strategy children & options)
  "The function of a process that starts the children, linked to it, and starts one again when it ends. The strategy is :one-for-one, :one-for-all or :rest-for-one."
  (unless (some (lambda (s) (equals strategy s)) (list :one-for-one :one-for-all :rest-for-one))
    (raise-error (str "supervisor: the strategy is :one-for-one, :one-for-all or :rest-for-one, not " (pr-str strategy))
                 :title "Unknown strategy" :blame strategy :label "supervisor has no such strategy"
                 :hint "Use :one-for-one, :one-for-all or :rest-for-one."
                 :exception (new System.ArgumentException (str "supervisor: unknown strategy " (pr-str strategy)))))
  (let (check (lambda (left i)
                (unless (empty? left)
                  (let (key (first left))
                    (unless (some (lambda (k) (equals k key)) '(:max-restarts :per))
                      (raise-error (str "supervisor: unknown option " (pr-str key))
                                   :title "Unknown option" :blame options :item i :label "supervisor has no such option"
                                   :fix (if (equals key :max-restart) ":max-restarts")
                                   :hint (str (if (equals key :max-restart) "Did you mean :max-restarts? " "")
                                              "The options are :max-restarts and :per.")))
                    (when (empty? (rest left))
                      (raise-error (str "supervisor: " (pr-str key) " has no value")
                                   :title "Missing value" :blame options :item i :label "this option has no value"
                                   :hint (str "Write a value after " (pr-str key) ".")))
                    (when-let (wanted (%supervisor-wrong key (second left)))
                      (raise-error (str "supervisor: " (pr-str key) " is " wanted ", not " (pr-str (second left)))
                                   :title "Bad option" :blame options :item (+ i 1) :label "this is the wrong value"
                                   :hint (str "Give " (pr-str key) " " wanted ".")))
                    (check (rest (rest left)) (+ i 2))))))
    (check options 0))
  (check-arg children (%seqable? children) "a list of child specs")
  (doseq (spec children)
    (unless (%child-spec? spec)
      (raise-error (str "supervisor: a child is made with (child id function argument...), not " (pr-str spec))
                   :title "Bad child" :blame children :label "a child here is not a child spec"
                   :hint "Make each child with child, permanent, transient or temporary.")))
  (trap-exit true)
  (let (running (%children-start children))
    (await (%supervisor-loop strategy running (list)
                             (%supervisor-option options :max-restarts 3)
                             (%supervisor-option options :per 5000)))))
