(needs control)

; (check-arg parameter test expected option...) raises an error that blames the argument the caller wrote for the
; parameter, unless the test is true. The options are those of raise-error.
(defmacro check-arg (parameter test expected & options)
  "Raises an error that blames the argument the caller wrote for the parameter, unless the test is true. The options are those of raise-error."
  `(unless ,test (raise-error nil :blame ,parameter :expected ,expected ,@options)))
