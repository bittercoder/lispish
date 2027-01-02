; A record, a union and match, as used by a program that models a domain.
(defunion shape
  (circle (radius :type Integer))
  (rect (width :type Integer) (height :type Integer))
  (dot))

(defn area [(s :type shape)] :returns Integer
  (match s
    (circle r) (* 3 r r)
    (rect w h) (* w h)
    (dot) 0))

(defrecord item [(name :type String) (shape :type shape)])

(defn run [(n :type Integer)] :returns Integer
  (let [sum 0]
    (dotimes [i n]
      (let [it (item "x" (if (= 0 (mod i 2)) (circle 2) (rect 3 4)))]
        (set! sum (+ sum (area (:shape it))))))
    (expect Integer sum)))

(defn main [] :returns Integer (run 10000))
