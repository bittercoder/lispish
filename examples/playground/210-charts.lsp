;; title: Charts
;; description: Draw bar and line charts from a frame. Hover to read them.
;; topic: Data
;; icon: charts.svg

(require lispish.frames :as f)

(def stock (f/columns :fruit ["apple" "pear" "fig" "plum"]
                      :units [30 12 5 18]))
(f/bar stock :x :fruit :y :units :title "Fruit in stock" :height 260)

(def weather
  (f/columns :month   [1 2 3 4   1 2 3 4]
             :degrees [23 23 21 18   4 6 9 12]
             :city    ["Auckland" "Auckland" "Auckland" "Auckland"
                       "London" "London" "London" "London"]))
(f/line weather :x :month :y :degrees :series :city :height 260)
