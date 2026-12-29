;; title: Actors
;; description: Keep state in a process, and talk to it with messages.
;; topic: Concurrency
;; icon: actors.svg

; A server owns its state, and handles one message at a time
(defserver account
  (init [balance] balance)
  (call :balance n (reply n n))
  (call (list :withdraw x) n :when (> x n) (reply :refused n))
  (call (list :withdraw x) n (reply :ok (- n x)))
  (tell (list :deposit x) n (noreply (+ n x))))

(def bank (spawn account 100))
(tell bank (list :deposit 50))
(await (call bank (list :withdraw 500)))
(await (call bank (list :withdraw 20)))
(await (call bank :balance))
