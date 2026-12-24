(require lispish.frames :as f)
(require lispish.duck :as duck)

(duck/sql "select $low, $high" :params {:low 1})
