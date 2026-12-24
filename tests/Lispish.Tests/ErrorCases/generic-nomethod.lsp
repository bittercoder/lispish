(defgeneric area (shape))
(defmethod area ((s string)) 1)
(area 5)
