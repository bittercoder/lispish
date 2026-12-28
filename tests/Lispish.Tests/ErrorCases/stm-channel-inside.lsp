(def results (chan 1))
(dosync (>!! results 1))
