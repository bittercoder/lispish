; Data frames: (require lispish.frames :as f). A frame is a table of named, typed columns that never changes, and a
; sequence of its rows as maps. The loops over its cells are in .NET.
(module lispish.frames
  (export frame? grouped? group-by agg describe join append pivot-longer pivot-wider columns rows from column row cell column-names shape schema
          parse-csv to-csv parse-markdown to-markdown
          parse-html to-html
          parse-json to-json
          read write sink batch from-chan scan lazy collect explain
          where with select drop rename sort-by head tail distinct drop-missing fill-missing
          bar line scatter histogram))

(defn frame?
  "True if x is a data frame."
  [x] :returns Boolean
  (%assume Boolean (%frame? x)))

(defn columns
  "A frame from column names, each followed by its values: (f/columns :name [\"ann\" \"bob\"] :n [1 22]). A name is a keyword or a string, and the values are any sequence, all of one length. nil is a missing value."
  [& names-and-values] :returns Frame
  (%assume Frame (%frame-columns names-and-values)))

(defn rows
  "A frame from column names and rows, each a sequence of values in the order of the names: (f/rows [:name :n] [[\"ann\" 1] [\"bob\" 22]])."
  [names data] :returns Frame
  (%assume Frame (%frame-rows names data)))

(defn from
  "A frame with a row for each item of a sequence of records, maps or .NET objects, or the frame itself if given one. The columns are the fields or properties in their order, but the keys of maps sorted."
  [items] :returns Frame
  (%assume Frame (%frame-from items)))

(defn column
  "The values of the column of that name, as a vector. The name is a keyword or a string."
  [frame name] :returns Vector
  (%assume Vector (%frame-column frame name)))

(defn row
  "The row at the index, counting from 0, as a map keyed by keyword, or nil if there is none."
  [frame index] :returns (or Map nil)
  (%assume (or Map nil) (%frame-row frame index)))

(defn cell
  "The value in the row at the index and the column of that name, or nil if there is no such row."
  [frame index name] :returns Any
  (%frame-cell frame index name))

(defn column-names
  "The names of the columns, as a vector of keywords, in order."
  [frame] :returns (Vector Keyword)
  (%assume (Vector Keyword) (%frame-column-names frame)))

(defn shape
  "A vector of the number of rows and the number of columns."
  [frame] :returns (Vector Integer)
  (%assume (Vector Integer) (%frame-shape frame)))

(defn schema
  "A frame with a row for each column of the frame: its name under :column, and under :type one of :int, :double, :decimal, :string, :bool, :date and :any."
  [frame] :returns Frame
  (%assume Frame (%frame-schema frame)))

(defn parse-csv
  "A frame from text of separated values, whose first line names the columns. Each column's type is inferred."
  [text & options
   &key (separator "," "the character between fields, a comma unless given, such as \"\\t\" for TSV")
        (types nil "the types of some columns, such as {:name :string}, in place of what is inferred")
        (infer true "false keeps every column that :types does not name as text")
        (max-record 1000000 "the most characters a record may be")
        (short-rows nil "what to do with a row with fewer values than the header"
          :type (suggest (:error "raises an error, as without this") (:fill "reads them as nil") (:skip "leaves the row out")))
        (long-rows nil "what to do with a row with more values than the header"
          :type (suggest (:error "raises an error, as without this") (:truncate "drops them") (:skip "leaves the row out")))] :returns Frame
  (%assume Frame (%frame-parse-csv text options)))

(defn to-csv
  "The frame as CSV text, with a line of column names."
  [frame & options
   &key (separator "," "the character between fields, a comma unless given")] :returns String
  (%assume String (%frame-to-csv frame options)))

(defn parse-markdown
  "A frame from a pipe table in Markdown text, the first one unless :table says."
  [text & options
   &key (table 0 "which table, counting from 0")
        (types nil "the types of some columns, such as {:name :string}, in place of what is inferred")
        (infer true "false keeps every column that :types does not name as text")] :returns Frame
  (%assume Frame (%frame-parse-markdown text options)))

(defn to-markdown
  "The frame as a Markdown pipe table, with its numbers aligned to the right."
  [frame] :returns String
  (%assume String (%frame-to-markdown frame)))

(defn parse-html
  "A frame from a table element in HTML, the first one unless :table says. The header is the rows of thead, or of th at the top, or else the first row. A cell that spans rows or columns is repeated in each. Rows of tfoot are left out."
  [text & options
   &key (table 0 "which table, by its number counting from 0, or by its id or caption")
        (types nil "the types of some columns, such as {:name :string}, in place of what is inferred")
        (infer true "false keeps every column that :types does not name as text")] :returns Frame
  (%assume Frame (%frame-parse-html text options)))

(defn to-html
  "The frame as an HTML table element, with its text escaped."
  [frame] :returns String
  (%assume String (%frame-to-html frame)))

(defn parse-json
  "A frame from JSON text, or from maps and vectors of the same shapes: an array of objects, an array of arrays whose first is the column names, an object with \"columns\" and \"rows\", or an object of each column's values by its name. Types are those of the JSON, so a string stays a string unless :types {:day :date} says otherwise."
  [source & options
   &key (types nil "the types of some columns, such as {:day :date}, in place of those of the JSON")] :returns Frame
  (%assume Frame (%frame-parse-json source options)))

(defn to-json
  "The frame as JSON text. NaN and the infinities are written as null."
  [frame & options
   &key (shape :records "the shape of the text" :type (suggest (:records "an array of an object for each row")
                                                       (:rows "arrays with the names first")
                                                       (:split "an object of \"columns\" and \"rows\"")
                                                       (:columns "an object of each column's values")))] :returns String
  (%assume String (%frame-to-json frame options)))

(defn read
  "A frame from a file, whose format is told by the end of its name: .csv, .tsv or .tab, .md or .markdown, .html or .htm, and .json. The options are those of the parser for the format. A relative path is from the current folder."
  [path & options
   &key (format nil "the format, or a media type such as \"text/csv\", where the end of the name does not say" :type (suggest :csv :tsv :markdown :html :json))
        (separator nil "the character between fields, a comma unless given, such as \"\\t\" for TSV")
        (types nil "the types of some columns, such as {:name :string}, in place of what is inferred")
        (infer nil "false keeps every column that :types does not name as text")
        (max-record nil "the most characters a record may be")
        (short-rows nil "what to do with a row with fewer values than the header"
          :type (suggest (:error "raises an error, as without this") (:fill "reads them as nil") (:skip "leaves the row out")))
        (long-rows nil "what to do with a row with more values than the header"
          :type (suggest (:error "raises an error, as without this") (:truncate "drops them") (:skip "leaves the row out")))
        (table nil "which table of a Markdown or HTML file, counting from 0")] :returns Frame
  (%assume Frame (%frame-read path options)))

(defn write
  "Writes the frame to a file, in the format that the end of its name says, as for read, and returns nil. A file that is there is replaced."
  [frame path & options
   &key (format nil "the format, or a media type such as \"text/csv\", where the end of the name does not say" :type (suggest :csv :tsv :markdown :html :json))
        (separator nil "the character between fields of CSV or TSV")
        (shape nil "the shape of JSON, as for to-json" :type (suggest :records :rows :split :columns))] :returns nil
  (%assume nil (%frame-write frame path options)))

; The verbs that take expressions are macros: a keyword in an expression is a column, and the rest is the program's own
; code. %frame-expression reads what was written, when the call is expanded.

(defmacro where [frame test]
  "The rows of the frame where the test is true, as a frame. In the test a keyword is a column, such as (> :age 30), and a symbol is an ordinary variable; (col \"Unit Price\") names any column and (lit :x) is the keyword itself. A function of a row can be given instead."
  `(%frame-where ~frame ~(%frame-expression test)))

(defmacro with [frame & names-and-expressions]
  "The frame with a column for each name and expression, in pairs, as (f/with df :total (* :units :price)). A name that is there is replaced, and each expression can use the columns named before it. Expressions are as for where."
  `(%frame-with ~frame ~@(%frame-named-expressions names-and-expressions)))

(defmacro sort-by [frame & keys]
  "The frame with its rows in order, smallest first, by each key in turn: a column, an expression as for where, or (desc key) for largest first. Rows that tie stay as they were, and missing values go last either way."
  `(%frame-sort ~frame ~@(%frame-sort-keys keys)))

(defn grouped?
  "True if x is a grouped frame, which f/group-by gives."
  [x] :returns Boolean
  (%assume Boolean (%grouped-frame? x)))

(defmacro group-by [frame & keys]
  "The rows of the frame in groups that have the same values in the keys, for f/agg to summarise. A key is a column, or a name and an expression as (:year (.Year :day)), where the expression is as for where. Groups come in the order they first appear, and missing values make a group of their own."
  `(%frame-group ~frame ~@(%frame-group-keys keys)))

(defmacro agg [frame & names-and-summaries]
  "A frame with a row for each group of a grouped frame, with its keys and then a column for each name and summary, in pairs, as (f/agg g :n (count) :total (sum :units)). A frame that is not grouped is one group. The summaries are (count), (count x), sum, mean, min, max, median, n-distinct, first and last, which skip missing values; any other function given a column gets a vector of the group's values."
  `(%frame-agg ~frame ~@(%frame-summaries names-and-summaries)))

(defn select
  "A frame of the named columns, in the order given."
  [frame & names] :returns (or Frame Plan)
  (%assume (or Frame Plan) (%frame-select frame names)))

(defn drop
  "The frame without the named columns."
  [frame & names] :returns (or Frame Plan)
  (%assume (or Frame Plan) (%frame-drop frame names)))

(defn rename
  "The frame with columns renamed, given as old and new names in pairs: (f/rename df :qty :units)."
  [frame & names] :returns (or Frame Plan)
  (%assume (or Frame Plan) (%frame-rename frame names)))

(defn head
  "The first rows of the frame: as many as the count, or 10."
  [frame & count] :returns (or Frame Plan)
  (%assume (or Frame Plan) (%frame-head frame count)))

(defn tail
  "The last rows of the frame: as many as the count, or 10."
  [frame & count] :returns (or Frame Plan)
  (%assume (or Frame Plan) (%frame-tail frame count)))

(defn distinct
  "The frame without the rows that repeat an earlier one in the named columns, or in every column if none is named."
  [frame & names] :returns (or Frame Plan)
  (%assume (or Frame Plan) (%frame-distinct frame names)))

(defn drop-missing
  "The frame without the rows that have a missing value in the named columns, or in any column if none is named."
  [frame & names] :returns (or Frame Plan)
  (%assume (or Frame Plan) (%frame-drop-missing frame names)))

(defn fill-missing
  "The frame with the missing values of columns filled in, given as names and values in pairs: (f/fill-missing df :units 0)."
  [frame & names-and-values] :returns (or Frame Plan)
  (%assume (or Frame Plan) (%frame-fill-missing frame names-and-values)))

(defn describe
  "A frame with a row for each column of the frame: :column, :type, :count of the values that are there, :missing, :distinct, and then :mean and :median of numbers, and :min and :max of numbers, strings and dates."
  [frame] :returns (or Frame Plan)
  (%assume (or Frame Plan) (%frame-describe frame)))

(defn append
  "The rows of each frame after those of the one before, as a frame. The columns are those of any of them, by name, and a frame without one has nil in its rows. Ints widen to doubles or decimals, and other types that differ make a column of :any."
  [frame & frames] :returns (or Frame Plan)
  (%assume (or Frame Plan) (%frame-append (cons frame frames))))

(defn join
  "The rows of two frames matched where their keys are equal, as (f/join orders people :on :who :how :left). A missing key matches nothing."
  [left right & options
   &key (on nil "the column of the keys: a name, a vector of names, or a map from the left frame's names to the right's")
        (how :inner "which rows are kept"
             :type (suggest (:inner "those with a match") (:left "all of the left") (:right "all of the right") (:full "all of both")
                            (:semi "the left frame's rows that have a match") (:anti "the left frame's rows that have none")))
        (suffix "-right" "the ending of a column of the right that has a name of the left")] :returns (or Frame Plan)
  (%assume (or Frame Plan) (%frame-join left right options)))

(defn pivot-longer
  "The frame with the named columns turned into rows: a row for each of them in each row. The other columns are repeated."
  [frame columns & options
   &key (names-to :name "the column that holds their names")
        (values-to :value "the column that holds their values")] :returns (or Frame Plan)
  (%assume (or Frame Plan) (%frame-pivot-longer frame columns options)))

(defn pivot-wider
  "The frame with a column for each different value of one column, holding the values of another, and a row for each different combination of the other columns."
  [frame & options
   &key (names-from nil "the column whose values name the new columns")
        (values-from nil "the column whose values fill them")
        (combine nil "what to do where more than one value belongs in a cell, or a function of a vector of them"
                 :type (suggest :sum :mean :min :max :median :count :first :last))] :returns (or Frame Plan)
  (%assume (or Frame Plan) (%frame-pivot-wider frame options)))

; Charts. Each gives a picture, as SVG, with the data as its plain text.

(defn bar
  "A bar chart of a frame or lazy plan: (f/bar sales :x :fruit :y :units)."
  [frame & options
   &key (x nil "the column of names along the axis, one row for each")
        (y nil "the column of numbers")
        (series nil "a column whose values get a bar each, side by side")
        (title nil "the heading above the chart")
        (width nil "how wide it is, in pixels")
        (height nil "how tall it is, in pixels")
        (theme nil "the colours; without it they follow the page" :type (suggest :light :dark))] :returns displayed
  (%assume displayed (displayed (%frame-bar frame options) nil)))

(defn line
  "A line chart of a frame or lazy plan: (f/line daily :x :day :y :total :series :region). A missing y breaks the line."
  [frame & options
   &key (x nil "a column of dates or numbers, drawn in order, or of names, drawn in the order of the rows")
        (y nil "the column of numbers")
        (series nil "a column whose values get a line each")
        (title nil "the heading above the chart")
        (width nil "how wide it is, in pixels")
        (height nil "how tall it is, in pixels")
        (theme nil "the colours; without it they follow the page" :type (suggest :light :dark))] :returns displayed
  (%assume displayed (displayed (%frame-line frame options) nil)))

(defn scatter
  "A chart with a point for each row of a frame or lazy plan: (f/scatter cars :x :weight :y :mpg)."
  [frame & options
   &key (x nil "a column of numbers or dates")
        (y nil "the column of numbers")
        (series nil "a column whose values get a colour and a shape each")
        (title nil "the heading above the chart")
        (width nil "how wide it is, in pixels")
        (height nil "how tall it is, in pixels")
        (theme nil "the colours; without it they follow the page" :type (suggest :light :dark))] :returns displayed
  (%assume displayed (displayed (%frame-scatter frame options) nil)))

(defn histogram
  "A histogram of a column of numbers of a frame or lazy plan, which shows how many values fall in each of a row of ranges: (f/histogram sales :price)."
  [frame column & options
   &key (bins nil "how many ranges there are")
        (title nil "the heading above the chart")
        (width nil "how wide it is, in pixels")
        (height nil "how tall it is, in pixels")
        (theme nil "the colours; without it they follow the page" :type (suggest :light :dark))] :returns displayed
  (%assume displayed (displayed (%frame-histogram frame column options) nil)))

; Lazy plans. A verb given a plan adds a step to it and does none of the work, which f/collect does.

(defn sink
  "Writes what a lazy plan gives to a CSV or TSV file, and returns the number of rows. It works a batch of rows at a time, so a file need not fit in memory, except at the steps that f/explain says hold rows. The file is replaced only once every row has been written."
  [plan path & options
   &key (format nil "the format, or its media type, where the name does not say" :type (suggest :csv :tsv))
        (separator nil "the character between fields")
        (batch 20000 "the number of rows in a batch")] :returns Integer
  (%assume Integer (%frame-sink plan path options)))

(defn scan
  "A lazy plan that reads the file at a path when it is collected. The format and the options are those of read. The verbs that work on a frame work on a plan, and each gives a plan."
  [path & options
   &key (format nil "the format, or a media type such as \"text/csv\", where the end of the name does not say" :type (suggest :csv :tsv :markdown :html :json))
        (separator nil "the character between fields, a comma unless given, such as \"\\t\" for TSV")
        (types nil "the types of some columns, such as {:name :string}, in place of what is inferred")
        (infer nil "false keeps every column that :types does not name as text")
        (max-record nil "the most characters a record may be")
        (short-rows nil "what to do with a row with fewer values than the header"
          :type (suggest (:error "raises an error, as without this") (:fill "reads them as nil") (:skip "leaves the row out")))
        (long-rows nil "what to do with a row with more values than the header"
          :type (suggest (:error "raises an error, as without this") (:truncate "drops them") (:skip "leaves the row out")))
        (table nil "which table of a Markdown or HTML file, counting from 0")] :returns Plan
  (%assume Plan (%frame-scan path options)))

(defn lazy
  "A lazy plan that starts from a frame."
  [frame] :returns Plan
  (%assume Plan (%frame-lazy frame)))

(defn collect
  "Runs a lazy plan and gives the frame it makes. It reads only the columns that the plan uses, and runs a filter sooner than it was written where that cannot change the result. A frame is given back as it is."
  [plan] :returns (or Frame GroupedFrame)
  (%assume (or Frame GroupedFrame) (%frame-collect plan)))

(defn explain
  "Prints what collecting a lazy plan would do, a step to a line in the order they run, and gives back the plan."
  [plan] :returns Plan
  (println (%frame-plan-text plan))
  (%assume Plan plan))

; Frames and channels. to-chan puts a frame's rows on a channel, as it does any sequence's, and these make frames of what
; a channel gives. f/batch takes its options before the source, as the ch/ stages do, so that it reads in a ->> chain.

(defn batch
  "(f/batch n option... source) gives a channel of frames of n rows, and of the rows left over when the source ends. The source is a frame, a lazy plan, which is run as the frames are taken, or a channel of rows such as maps or records. :timeout ms also gives a smaller frame that long after its first row came from a channel, and :buffer k holds k frames ready."
  [size & arguments] :returns Chan
  (let [given (%frame-batch-arguments size arguments)
        source (nth 0 given)
        ms (nth 1 given)
        buffer (nth 2 given)]
    (if (or (%frame? source) (%frame-plan? source))
        (let [out (chan buffer)]
          (onto-chan! out (expect (Seq Any) (if (%frame? source)
                                                (%frame-slices size source)
                                                (%frame-plan-batches size source))))
          out)
        (ch/map (fn [rows] (%frame-of-batch rows))
                :buffer buffer
                (let [n (expect Integer size)]
                  (if (some? ms) (ch/batch n :timeout ms source) (ch/batch n source)))))))

; Takes with chan-take rather than through ch/into, so that an error of the channel is shown at the caller's await.
(defn-async %gather [(channel :type Chan) (taken :type (Seq Any))] :returns Frame
  (%assume Frame
    (let [value (await (chan-take channel))]
      (if (nil? value)
          (%frame-gather (reverse taken))
          (await (%gather channel (cons (%frame-taken channel value) taken)))))))

(defn from-chan
  "Gives a task for one frame of everything the channel gives until it closes, which is rows such as maps or records, or frames such as f/batch gives. A channel closed with an error throws it."
  [channel] :returns (Task Frame)
  (%assume (Task Frame) (%gather (expect Chan (%frame-need-channel channel)) '())))
