(require lispish.frames :as f)
(def row "<tr><td colspan=1000>1")
(f/parse-html (str "<table>" (apply str (map (fn [i] row) (range 10001))) "</table>"))
