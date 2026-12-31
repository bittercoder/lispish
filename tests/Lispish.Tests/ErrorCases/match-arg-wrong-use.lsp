(defn f [(as :type (one-of :list :map))]
  :returns (match-arg as :list (List Int32) :map (Map Keyword Int32))
  (if (= as :list) (list 1) {:a 1}))
(defn total [(xs :type (List Int32))] xs)
(total (f :map))
