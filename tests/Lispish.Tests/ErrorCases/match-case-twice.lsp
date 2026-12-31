(defunion shape (circle r) (dot))
(match (dot)
  (circle a) 1
  (circle b) 2
  (dot) 3)
