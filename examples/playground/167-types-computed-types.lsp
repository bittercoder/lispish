;; title: Computed types
;; description: Work out a type from another, or a result from an argument.
;; topic: Types
;; icon: types.svg

(deftype Order {:id Int32 :total Decimal})
(defn change [(to :type (Partial (Omit Order :id)))] (keys to))
(println (change {:total 2.5M}))
(deftype Item<T> (match-type T [E] (List E) E _ T))
(defn head [(xs :type (List Int32))] :returns (Item (List Int32)) (?? (first xs) 0))
(defn totals [(as :type (one-of :n :list))]
  :returns (match-arg as :n Int32 :list (List Int32))
  (if (= as :n) 2 (list 2)))
(println (totals :list) (head (list 1)))
