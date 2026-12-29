;; title: Data frames
;; description: Filter, sort, group and summarise tabular data.
;; topic: Data
;; icon: frames.svg

(require lispish.frames :as f)
(def sales (f/columns :region ["north" "south" "north" "south"]
                      :fruit  ["apple" "apple" "pear" "pear"]
                      :units  [30 12 8 21]
                      :price  [0.50M 0.50M 0.75M 0.75M]))

(-> sales
    (f/with :revenue (* :units :price))
    (f/where (> :units 10))
    (f/sort-by (desc :revenue)))

(-> (f/group-by sales :region)
    (f/agg :orders (count) :units (sum :units)))
