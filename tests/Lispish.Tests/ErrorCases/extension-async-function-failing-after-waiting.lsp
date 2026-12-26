(define-async (welcome)
  (await (greet-eventually 5)))
(await (welcome))
