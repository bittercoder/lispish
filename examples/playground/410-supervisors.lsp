;; title: Let it crash
;; description: A supervisor restarts a process that fails.
;; topic: Concurrency
;; icon: supervisors.svg

(defserver counter
  (init [start] start)
  (call :add n (reply (+ (expect Integer n) 1) (+ (expect Integer n) 1)))
  (tell :break n (throw (new System.Exception "broken"))))

(def boss (spawn supervisor :one-for-one (list (child :c counter 0))))
(defn-async current [] :returns Pid
  (expect Pid (second (first (expect (Seq (List Any)) (await (call boss :which-children)))))))

(await (call (expect Pid (await (current))) :add))
(def old (expect Pid (await (current))))
(tell old :break)
(while (= old (await (current))) (<! (timeout 10))) ; until it is replaced
(await (call (expect Pid (await (current))) :add))
