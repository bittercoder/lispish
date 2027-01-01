(defn bump [(version :type System.Version)]
  (set! (.Major version) 2))
(bump (new System.Version "1.0"))
