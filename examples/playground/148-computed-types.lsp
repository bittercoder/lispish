;; title: Computed types
;; description: Work out a type from another, and a result from an argument.
;; topic: The language
;; icon: types.svg

(deftype Order {:id Int32 :total Decimal})
(defn change [(to :type (Partial (Omit Order :id)))] (keys to))
(println (change {:total 2.5M}))

(defn totals [(as :type (one-of :n :list))]
  :returns (match-arg as :n Int32 :list (List Int32))
  (if (= as :n) 2 (list 2)))
(println (totals :list))
