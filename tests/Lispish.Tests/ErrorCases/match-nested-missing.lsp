(defunion expr (lit n) (add x y))
(match (lit 1)
  (lit n) n
  (add (lit a) (lit b)) (+ a b))
