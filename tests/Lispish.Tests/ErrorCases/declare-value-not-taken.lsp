(defn f [&key (mode :fast "d" :type (one-of :fast :safe)) (sep "," "d")]
  (declare (only sep :when mode :fsat))
  1)
