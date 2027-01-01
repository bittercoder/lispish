;; title: Busy data
;; description: Keep transactions from getting in each other's way.
;; topic: Concurrency
;; icon: busy.svg

(def tea (tref 50))
(def sold (tref 0))
; Every sale adds to sold, and commute! lets them all do it at once
(defn sell [(n :type Integer)] :returns nil
  (dosync
    (swap! tea - n)
    (commute! sold + n)))
(sell 3)
; A snapshot reads it all as of one moment, while others write
(println "cups:" (dosync :isolation :snapshot (+ (expect Integer @tea) (expect Integer @sold))))
(println "conflicts:" (tref-conflicts sold))
