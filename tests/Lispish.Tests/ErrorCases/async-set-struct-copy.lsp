(define-async (f box)
  (set! (.X (.Location box)) (await (go 5))))
(await (f (new System.Drawing.Rectangle 0 0 1 1)))
