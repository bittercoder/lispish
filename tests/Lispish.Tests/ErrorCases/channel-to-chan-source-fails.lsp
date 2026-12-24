; The sequence that a channel is fed from fails part way, so the taker is told.
(define (check n) (if (= n 3) (+ n "three") n))
(await (ch/into #() (to-chan (map check (range 6)))))
