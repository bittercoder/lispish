; (%assume type expression) is what the expression gives, which strict mode takes to be of the type. Nothing is checked
; when it runs, so it is only for what is handed on to something that checks it, with its own message.
(defmacro %assume [type expression]
  expression)
