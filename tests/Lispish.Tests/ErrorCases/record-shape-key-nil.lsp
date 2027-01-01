(defrecord Tally [(count :type {:n (where Integer (fn [n] (> n 0)) "a number above zero")})])
(def nothing nil)
(Tally {:n nothing})
