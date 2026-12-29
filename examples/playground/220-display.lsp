;; title: Draw your own values
;; description: Show a record as HTML, or a diagram as a picture.
;; topic: Data
;; icon: display.svg

(defrecord badge [name colour])

(extend badge Displayable
  (display-bundle [b]
    {"text/plain" (badge-name b)
     "text/html" (str "<b style='color:" (badge-colour b) "'>"
                      (badge-name b) "</b>")}))

(badge "Coral" "#e8604c")
(badge "Teal" "#0f8b8d")

(show-mermaid "graph LR; read --> eval --> print --> read")
