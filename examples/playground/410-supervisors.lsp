;; title: Let it crash
;; description: A supervisor restarts a process that fails.
;; topic: Concurrency
;; icon: supervisors.svg

(defserver counter
  (init [start] start)
  (call :add n (reply (+ n 1) (+ n 1)))
  (tell :break n (throw (new System.Exception "broken"))))

(def boss (spawn supervisor :one-for-one (list (child :c counter 0))))
(defn-async current [] (second (first (await (call boss :which-children)))))

(await (call (await (current)) :add))
(def old (await (current)))
(tell old :break)
; Wait until a fresh counter has taken its place
(while (= old (await (current))) (<! (timeout 10)))
(await (call (await (current)) :add))
