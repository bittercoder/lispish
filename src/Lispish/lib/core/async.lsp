; (define-async (name parameter...) body...) defines a function that can await, and gives a task when called.
(defmacro define-async ((name & parameters) & body)
  "Defines a function that can await, and gives a task when called."
  `(define ,name (async-lambda ,parameters ,@body)))

; (delay-async ms) waits ms milliseconds without blocking the thread. It awaits, so it is used in an async function.
(defmacro delay-async (ms)
  "Waits ms milliseconds without blocking the thread. It awaits, so it is used in an async function."
  `(await (System.Threading.Tasks.Task:Delay ,ms)))
