(require lispish.frames :as f)
(define row "<tr><td colspan=1000>1")
(f/parse-html (str "<table>" (apply str (map (lambda (i) row) (range 10001))) "</table>"))
