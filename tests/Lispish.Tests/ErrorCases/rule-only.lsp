(defn emit [&key (format :csv) shape]
  (declare (only shape :when format :json))
  [format shape])
(emit :shape :deep)
