;; title: Endless sequences
;; description: Work with lists that never end, computed as you read them.
;; topic: The language
;; icon: lazy.svg

(defn numbers-from [n]
  (lazy-seq (cons n (numbers-from (+ n 1)))))

(take 5 (numbers-from 100))

(defn prime? [n]
  (not (any? (fn [d] (= 0 (rem n d)))
             (take-while (fn [d] (<= (* d d) n)) (numbers-from 2)))))

; Only as much is worked out as you take
(take 15 (filter prime? (numbers-from 2)))
