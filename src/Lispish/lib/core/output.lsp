(needs format-clojure)

(define (print & xs)
  "Writes the arguments to the console with a space between each, and nil as nil."
  (System.Console:Write (%spaced xs)))

;; (doc name) prints the signature of what name is bound to, and what it does if that was written.
(defmacro doc (name)
  "Prints the signature of a name, and what it does if that was written."
  (list 'println (list 'doc-string (list 'quote name))))

(define (println & xs)
  "Writes the arguments to the console with a space between each, and nil as nil, then a new line."
  (System.Console:WriteLine (%spaced xs)))

(define (printf control & args)
  "Writes what cj-format would give to the console."
  (System.Console:Write (apply cj-format control args)))
