(def stock (tref 0))
(when (= @stock 0) (retry))
