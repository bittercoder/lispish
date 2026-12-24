(require lispish.frames :as f)
(require lispish.duck :as duck)

(define sales (f/columns :units #(3 5)))
(duck/write-arrow sales "no-such-folder/sales.arrow")
