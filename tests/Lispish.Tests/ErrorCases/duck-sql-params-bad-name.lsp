(require lispish.frames :as f)
(require lispish.duck :as duck)

(duck/sql "select $min" :params {1 2})
