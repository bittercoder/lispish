(require lispish.frames :as f)
(require lispish.duck :as duck)

(System.IO.File:WriteAllText "text.arrow" "units\n3\n")
(duck/read-arrow "text.arrow")
