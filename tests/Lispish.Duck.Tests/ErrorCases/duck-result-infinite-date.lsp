(require lispish.frames :as f)
(require lispish.duck :as duck)

(duck/sql "select 'infinity'::date as until")
