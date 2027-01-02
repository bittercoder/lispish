(def a (atom [1]))
(defn f [(x :type (Atom (Vector Integer)))] x)
(f a)
(reset! a [1 "x"])
