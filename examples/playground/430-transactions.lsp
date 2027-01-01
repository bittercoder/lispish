;; title: Transactions
;; description: Change several values together, or not at all.
;; topic: Concurrency
;; icon: transactions.svg

(def checking (tref 100 :validator (fn [(n :type Integer)] (>= n 0))))
(def savings (tref 0))
(defn fee [(amount :type Integer)] (declare pure) (quot amount 10))
(println (:effect (effect-of fee)))
(defn transfer [(amount :type Integer)] :returns Integer
  (dosync
    (swap! savings + amount)
    (swap! checking - amount (fee amount))))

(transfer 30)
; Too little money, so nothing changes
(try (transfer 500)
  (catch System.Exception e (println "refused:" (.Message e))))
(list @checking @savings)
