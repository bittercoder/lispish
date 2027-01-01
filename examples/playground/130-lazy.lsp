;; title: Endless sequences
;; description: Work with lists that never end, computed as you read them.
;; topic: The language
;; icon: lazy.svg

(defn numbers-from [(n :type Integer)] :returns (LazySeq Integer)
  (lazy-seq (cons n (numbers-from (+ n 1)))))

(take 5 (numbers-from 100))

(defn prime? [(n :type Integer)] :returns Boolean
  (not (any? (fn [(d :type Integer)] (= 0 (rem n d)))
             (take-while (fn [(d :type Integer)] (<= (* d d) n)) (numbers-from 2)))))

; Only as much is worked out as you take
(take 15 (filter prime? (numbers-from 2)))
