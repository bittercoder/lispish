;; title: Actors
;; description: Keep state in a process, and talk to it with messages.
;; topic: Concurrency
;; icon: actors.svg

; A server owns its state. :returns is the type of what a call replies
(defserver account
  (init [balance] balance)
  (call :balance n :returns Integer (reply n n))
  (call (list :withdraw x) n :returns Keyword :when (> x n) (reply :refused n))
  (call (list :withdraw x) n :returns Keyword (reply :ok (- n x)))
  (tell (list :deposit x) n (noreply (+ n x))))

(def bank (spawn account 100))   ; a (Pid account)
(tell bank (list :deposit 50))
(await (call bank (list :withdraw 500)))
(await (call bank (list :withdraw 20)))
(await (call bank :balance))
