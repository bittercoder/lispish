(defn year [(when :type System.DateTimeOffset)] :returns Integer when.Year)
(year (System.TimeSpan:FromDays 1.0))
