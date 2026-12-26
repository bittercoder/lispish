(def pair (list 1 2))
(match pair
  (list a (f [b & more] c)) a
  :else 0)
