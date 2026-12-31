;; title: Effects
;; topic: Types
;; description: See what a function does besides returning a result.
;; icon: types.svg

(defn double [x] (* 2 x))
(defn shout [x] (println x))
(defn report [x] (shout x))

(println (:effect (effect-of double)))
(println (:because (effect-of report)))

; (declare pure) makes any other effect an error
(defn area [w h] (declare pure) (* w h))
(println (area 2 3) (:effect (effect-of area)))
