(defunion shape (circle r) (dot))
(match (dot)
  (circle r) 1
  nil 2)
