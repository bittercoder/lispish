; Whether a value is a number of any kind, or a whole one.
(defgeneric number? (x))

(defmethod number? (x) false)

(defmethod number? ((x byte)) true)

(defmethod number? ((x int)) true)

(defmethod number? ((x bigint)) true)

(defmethod number? ((x decimal)) true)

(defmethod number? ((x ratio)) true)

(defmethod number? ((x float)) true)

(defmethod number? ((x double)) true)

(defgeneric integer? (x))

(defmethod integer? (x) false)

(defmethod integer? ((x byte)) true)

(defmethod integer? ((x int)) true)

(defmethod integer? ((x bigint)) true)

;   ($ "{name} has {(+ n 1)} new")
;   ($ (name "sam") (total 1234.5) "{name} owes {total,10:N2}")
;   ($ :culture culture "{total:N2}")
; The bindings are made in order, as by let. The template has to be written out, as the expressions in it are read
; when the code is expanded. A name followed by a colon is a name and a format, so write (do Math:PI) for a member.
(defgeneric string? (x))

(defmethod string? (x) false)

(defmethod string? ((x string)) true)

(defgeneric symbol? (x))

(defmethod symbol? (x) false)

(defmethod symbol? ((x symbol)) true)

; (fstr part...) puts its parts together as str does. A list that starts with a keyword is a directive:
;   (:fmt "N2" x)             x with a .NET format string
;   (:pr x)                   x as it would be written
;   (:left 8 part...)         the parts padded to a width; also :right and :center
;   (:when test part...)      the parts, if test is true
;   (:if test then else)      one part or the other
;   (:each (x coll) part...)  the parts for each item; (x coll :sep ", ") puts something between
;   (:lines part...)          the parts, each on its own line
; Anything else is an expression, and its value is shown.
(defgeneric keyword? (x))

(defmethod keyword? (x) false)

(defmethod keyword? ((x keyword)) true)
