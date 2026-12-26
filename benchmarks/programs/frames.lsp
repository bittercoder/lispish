; A small report over a data frame: derive a column, filter, group and total.
(require lispish.frames :as f)

(def orders
  (f/columns :fruit (apply vector (map (fn [i] (nth (mod i 3) ["apple" "pear" "fig"])) (range 3000)))
             :units (apply vector (map (fn [i] (mod i 17)) (range 3000)))))

(defn report []
  (f/agg (f/group-by (f/where (f/with orders :cost (* :units 2)) (> :units 3)) :fruit)
         :cost (sum :cost)))

(defn main []
  (let [result nil]
    (dotimes [i 20] (set! result (report)))
    (f/shape result)))
