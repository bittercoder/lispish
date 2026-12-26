(require lispish.frames :as f)
(require lispish.duck :as duck)

(def sales (f/columns :units [3 5]))
(duck/sql "select unit from sales" {"sales" sales})
