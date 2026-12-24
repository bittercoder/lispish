(require lispish.frames :as f)
(define path (System.IO.Path:Combine (System.IO.Path:GetTempPath) "lispish-sink-types.csv"))
(define out (System.IO.Path:Combine (System.IO.Path:GetTempPath) "lispish-sink-types-out.csv"))
(f/write (f/columns :qty #(1 2 3 4)) path)
(f/sink (-> (f/scan path)
            (f/with :half (if (> :qty 2) 0.5 0))
            (f/with :double (* :half 2)))
        out
        :batch 2)
