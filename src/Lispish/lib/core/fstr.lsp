(needs format-clojure)

(defn %fstr-parts [(parts :type (Seq Any))] (map %fstr-part parts))

(defn %fstr-part [(part :type Any)] :returns Any
  (if (and (list? part) (not (empty? part)) (keyword? (first part)))
      (let [arguments (rest part)]
        (case (first part)
          :fmt (if (= (count arguments) 2)
                   `(net-format ~(first arguments) ~(second arguments))
                   (%fmt-directive))
          :pr `(pr-str ~(first arguments))
          :left `(pad-right (%width "fstr :left" ~(first arguments)) (str ~@(%fstr-parts (rest arguments))))
          :right `(pad-left (%width "fstr :right" ~(first arguments)) (str ~@(%fstr-parts (rest arguments))))
          :center `(center (%width "fstr :center" ~(first arguments)) (str ~@(%fstr-parts (rest arguments))))
          :if `(if ~(first arguments)
                   ~(%fstr-part (second arguments))
                   ~(%fstr-part (nth 2 arguments)))
          :each (%fstr-each (first arguments) (rest arguments))
          :when `(if ~(first arguments) (str ~@(%fstr-parts (rest arguments))) "")
          :lines `(join "\n" (list ~@(%fstr-parts arguments)))
          (%format-fail "fstr: unknown directive " (first part))))
      part))

(defn %fstr-each [written (parts :type (Seq Any))] :returns Any
  (let [binding (expect (Seq Any) (%binding-list written "fstr :each"))
        name (first binding)
        coll (second binding)
        options (rest (rest binding))
        separator (if (empty? options) "" (second options))]
    `(join ~separator (map (fn [~name] (str ~@(%fstr-parts parts))) (cached-seq ~coll)))))

; (fstr part...) puts its parts together as str does. A list that starts with a keyword is a directive:
;   (:fmt "N2" x)             x with a .NET format string
;   (:pr x)                   x as it would be written
;   (:left 8 part...)         the parts padded to a width; also :right and :center
;   (:when test part...)      the parts, if test is true
;   (:if test then else)      one part or the other
;   (:each [x coll] part...)  the parts for each item; [x coll :sep ", "] puts something between
;   (:lines part...)          the parts, each on its own line
; Anything else is an expression, and its value is shown.
(defmacro fstr [& parts]
  "Makes a string like str, with directives, which are lists that start with a keyword, such as (:fmt \"N2\" x) and (:each [x coll :sep \", \"] part...)."
  `(str ~@(%fstr-parts parts)))
