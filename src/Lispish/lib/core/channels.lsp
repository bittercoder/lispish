(needs async binding control collections)

; (<! ch) waits for the next value of a channel, which is nil once it is closed and drained. It awaits, so it is used in
; an async function, a go block or a process.
(defmacro <! (ch)
  "Waits for the next value of the channel: (await (chan-take ch))."
  `(await (chan-take ,ch)))

; (>! ch value) waits until a channel accepts a value, and is true, or false if the channel is closed.
(defmacro >! (ch value)
  "Waits until the channel accepts the value: (await (chan-put ch value))."
  `(await (chan-put ,ch ,value)))

; (go body...) starts the body as an async function, and gives its task. The body can await.
(defmacro go (& body)
  "Starts the body as an async function and gives its task. The body can use await, <! and >!."
  `((async-lambda () ,@body)))

; (onto-chan! ch coll [:keep-open]) puts each item of coll on the channel, waiting for room, and closes it when done unless
; :keep-open is given. It gives a task, which is true once the items have all been put, and false if the channel was closed.
(define-async (onto-chan! ch coll & options)
  "Puts each item of coll on the channel, and closes it when done unless :keep-open is given. Gives a task for whether every item was accepted."
  (let (keep-open? (some (lambda (o) (equals o :keep-open)) options)
        accepted (atom true))
    (try
      (doseq (x coll)
        (when (deref accepted)
          (reset! accepted (await (chan-put ch x)))))
      (finally
        (unless keep-open? (close! ch))))
    (deref accepted)))

; (to-chan coll) makes a channel that gives the items of coll, and then closes.
(define (to-chan coll)
  "Makes a channel that gives the items of coll in turn and then closes."
  (let (ch (chan 1))
    (onto-chan! ch coll)
    ch))

; (doseq-chan (x ch) body...) evaluates the body for each value taken from ch, until it is closed. It awaits.
(defmacro doseq-chan ((x ch) & body)
  "Evaluates the body for each value taken from the channel, with x bound to it, until the channel is closed. It awaits."
  `(let (source# ,ch
         loop# (async-lambda ()
                 (let (,x (<! source#))
                   (unless (nil? ,x)
                     ,@body
                     (await (loop#))))))
     (await (loop#))))
