(require lispish.frames :as f)
(require lispish.duck :as duck)
(defn size [i] (if (> i 19999) "big" 1))
(def rows (-> (f/from (map (fn [i] {:i i}) (range 30000)))
              f/lazy
              (f/with :size (size :i))))
(duck/sql "select * from rows" {"rows" rows})
