;; title: Argument rules
;; description: Say which arguments go together, and have wrong calls reported.
;; topic: The language
;; icon: types.svg

(defn fetch [&key (source :net) path url]
  (declare (require path :when source :file)
           (at-most-one path url))
  (?? path url "nowhere"))

(println (fetch :url "example.com"))
(println (fetch :source :file :path "notes.txt"))

; The same message is given as it runs and by check
(println (:message (first (check (fetch :source :file)))))
