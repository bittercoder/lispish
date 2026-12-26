(def in (chan))
(select (<! in) x x)
