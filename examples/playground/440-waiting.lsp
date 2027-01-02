;; title: Waiting
;; description: Wait inside a transaction until the data is ready.
;; topic: Concurrency
;; icon: waiting.svg

(require lispish.stm :as stm)
(def stock (tref 0))
(def jobs (stm/queue-of String))   ; only strings can be put
(def permits (stm/semaphore 2))

; retry waits until a tref it has read changes
(def sale (dosync-async (if (= @stock 0) (retry) (swap! stock dec))))
(dosync (reset! stock 5))
(println "stock left:" (await sale))

; Take a job, or give up after a while
(println (await (dosync-async (or-else (stm/take! jobs) (after 100 "idle")))))
(stm/with-permit permits (println "permits free:" (stm/available permits)))
