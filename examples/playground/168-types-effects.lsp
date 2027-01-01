;; title: Effects
;; topic: Types
;; description: See what a function does besides returning a result.
;; icon: types.svg

(defn double [(x :type Integer)] (* 2 x))
(defn shout [x] :returns nil (println x))
(defn report [x] :returns nil (shout x))

(println (:effect (effect-of double)))
(println (:because (effect-of report)))

; (declare pure) makes any other effect an error
(defn area [(w :type Integer) (h :type Integer)] (declare pure) (* w h))
(println (area 2 3) (:effect (effect-of area)))
