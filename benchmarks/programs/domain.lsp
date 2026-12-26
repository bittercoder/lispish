; A record, a union and match, as used by a program that models a domain.
(defunion shape
  (circle radius)
  (rect width height)
  (dot))

(defn area [s]
  (match s
    (circle r) (* 3 r r)
    (rect w h) (* w h)
    (dot) 0))

(defrecord item [name shape])

(defn run [n]
  (let [sum 0]
    (dotimes [i n]
      (let [it (item "x" (if (= 0 (mod i 2)) (circle 2) (rect 3 4)))]
        (set! sum (+ sum (area (item-shape it))))))
    sum))

(defn main [] (run 10000))
