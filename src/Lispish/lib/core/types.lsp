; Whether a value is a number of any kind, or a whole one.
(defgeneric number? (x)
  "True if x is a number of any kind.")

(defmethod number? (x) false)

(defmethod number? ((x byte)) true)

(defmethod number? ((x int)) true)

(defmethod number? ((x bigint)) true)

(defmethod number? ((x decimal)) true)

(defmethod number? ((x ratio)) true)

(defmethod number? ((x float)) true)

(defmethod number? ((x double)) true)

(defgeneric integer? (x)
  "True if x is a whole number.")

(defmethod integer? (x) false)

(defmethod integer? ((x byte)) true)

(defmethod integer? ((x int)) true)

(defmethod integer? ((x bigint)) true)

(defgeneric string? (x)
  "True if x is a string.")

(defmethod string? (x) false)

(defmethod string? ((x string)) true)

(defgeneric symbol? (x)
  "True if x is a symbol.")

(defmethod symbol? (x) false)

(defmethod symbol? ((x symbol)) true)

(defgeneric keyword? (x)
  "True if x is a keyword.")

(defmethod keyword? (x) false)

(defmethod keyword? ((x keyword)) true)
