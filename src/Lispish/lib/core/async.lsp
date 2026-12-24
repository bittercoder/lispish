; (define-async (name parameter...) body...) defines a function that can await, and gives a task when called.
(defmacro define-async ((name & parameters) & body)
  "Defines a function that can await, and gives a task when called."
  (when (empty? body)
    (%syntax-error name "Missing body" (str "define-async: " name " has no body") "this function has no body"
                   (str "Write what it does after the parameters, as in (define-async (" name ") (delay-async 100)).")))
  `(define ,name (async-lambda ,parameters ,@body)))

; (delay-async ms) waits ms milliseconds without blocking the thread. It awaits, so it is used where await is.
(defmacro delay-async (ms)
  "Waits ms milliseconds without blocking the thread. It awaits, so it is used where await is."
  `(await (System.Threading.Tasks.Task:Delay (%delay ,ms))))
