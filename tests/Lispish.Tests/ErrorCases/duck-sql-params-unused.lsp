(require lispish.frames :as f)
(require lispish.duck :as duck)

(duck/sql "select $min" :params {:min 1 :mn 2})
