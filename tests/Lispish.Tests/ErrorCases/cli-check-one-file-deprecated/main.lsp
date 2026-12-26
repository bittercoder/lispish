(defn surface [x] (* x x))
(defn area [x] (surface x))
(deprecate area :since "1.4" :use surface)
(area 3)
