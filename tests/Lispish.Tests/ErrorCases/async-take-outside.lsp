(def ch (chan))
(def f (fn [] (<! ch)))
(f)
