(module shapes (export area))
(define (area side)
  (check-arg side (number? side) "a number" :hint "Pass the length of a side, as in (area 3).")
  (* side side))
