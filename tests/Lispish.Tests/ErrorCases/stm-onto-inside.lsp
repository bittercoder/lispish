(def results (chan 1))
(dosync (onto-chan! results [1]))
