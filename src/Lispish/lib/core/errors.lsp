(needs control)

; (check-arg parameter test expected option...) raises an error that blames the argument the caller wrote for the
; parameter, unless the test is true. The options are those of raise-error.
(defmacro check-arg (parameter test expected & options)
  "Raises an error that blames the argument the caller wrote for the parameter, unless the test is true. The options are those of raise-error."
  `(unless ,test (raise-error nil :blame ,parameter :expected ,expected ,@options)))

; The same check of each argument that a rest parameter took, with item bound to it, so that the one at fault is blamed.
(defmacro %check-each (parameter item test expected & options)
  `(let (loop# (lambda (left# i#)
                 (unless (empty? left#)
                   (let (,item (first left#))
                     (check-arg ,parameter ,test ,expected :item i# ,@options))
                   (loop# (rest left#) (+ i# 1)))))
     (loop# ,parameter 0)))
