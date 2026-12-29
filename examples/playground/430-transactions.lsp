;; title: Transactions
;; description: Change several values together, or not at all.
;; topic: Concurrency
;; icon: transactions.svg

(def checking (tref 100 :validator (fn [n] (>= n 0))))
(def savings (tref 0))

(defn transfer [amount]
  (dosync
    (swap! savings + amount)
    (swap! checking - amount)))

(transfer 30)
; Not enough money, so neither value changes
(try (transfer 500)
  (catch System.Exception e (println "refused:" (.Message e))))
(list @checking @savings)
