(module shapes (export area side))
(defn area [(r :type Integer)] :returns Integer (* r r))
(defn side [] :returns Integer 2)
