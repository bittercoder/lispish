(define-async (f)
  (require "lib.lsp" :refr (await (go (list (quote x))))))
(await (f))
