(defrecord book [title])
(let [{:strs [title]} (book "Dune")]
  title)
