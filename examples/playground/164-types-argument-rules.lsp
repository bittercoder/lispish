;; title: Argument rules
;; description: Say which arguments go together, and have wrong calls reported.
;; topic: Types
;; icon: types.svg

(defn fetch [&key (source :net) path url] :returns String
  (declare (require path :when source :file)
           (at-most-one path url))
  (expect String (?? path url "nowhere")))

(println (fetch :url "example.com"))
(println (fetch :source :file :path "notes.txt"))

; The same message is given as it runs and by check
(println (:message (expect {:message String} (first (expect (Seq Any) (check (fetch :source :file)))))))
