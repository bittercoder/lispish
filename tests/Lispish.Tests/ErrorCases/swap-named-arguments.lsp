(def c (atom 0))
(swap! atom-or-tref c f + 1)
