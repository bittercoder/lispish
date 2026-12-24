(require lispish.frames :as f)
(require lispish.duck :as duck)

(System.IO.File:WriteAllText "damaged.arrow" "ARROW1 and then nothing of use ARROW1")
(duck/read-arrow "damaged.arrow")
