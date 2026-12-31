; The types of lispish.frames and lispish.duck, written as LibraryTypes.lsp is, with each name after its module. A frame
; verb takes a lazy plan as well as a frame. Macros are not typed, as their arguments are code.

(show-frame [frame (or Frame GroupedFrame) limit (or Integer nil)])

; making and reading frames
(lispish.frames/frame? [x Any] Boolean)
(lispish.frames/grouped? [x Any] Boolean)
(lispish.frames/columns [names-and-values Any] Frame)
(lispish.frames/rows [names (or Seq nil) data (or Seq nil)] Frame)
(lispish.frames/from [items (or Seq nil)] Frame)
(lispish.frames/column [frame Frame name (or Keyword String)] Vector)
(lispish.frames/row [frame Frame index Integer] (or Map nil))
(lispish.frames/cell [frame Frame index Integer name (or Keyword String)])
(lispish.frames/column-names [frame Frame] (Vector Keyword))
(lispish.frames/shape [frame Frame] (Vector Integer))
(lispish.frames/schema [frame Frame] Frame)

; text and files
(lispish.frames/parse-csv [text String separator (or String Char) types Map infer Boolean max-record Integer] Frame)
(lispish.frames/to-csv [frame Frame separator (or String Char)] String)
(lispish.frames/parse-markdown [text String table Integer types Map infer Boolean] Frame)
(lispish.frames/to-markdown [frame Frame] String)
(lispish.frames/parse-html [text String table (or Integer String) types Map infer Boolean] Frame)
(lispish.frames/to-html [frame Frame] String)
(lispish.frames/parse-json [source Any types Map] Frame)
(lispish.frames/to-json [frame Frame] String)
(lispish.frames/read [path String separator (or String Char) types Map infer Boolean max-record Integer
                      table (or Integer String)] Frame)
(lispish.frames/write [frame Frame path String separator (or String Char)] nil)

; verbs
(lispish.frames/select [frame (or Frame LazyFrame) names (or Keyword String)] (or Frame LazyFrame))
(lispish.frames/drop [frame (or Frame LazyFrame) names (or Keyword String)] (or Frame LazyFrame))
(lispish.frames/rename [frame (or Frame LazyFrame) names (or Keyword String)] (or Frame LazyFrame))
(lispish.frames/head [frame (or Frame LazyFrame) count Integer] (or Frame LazyFrame))
(lispish.frames/tail [frame (or Frame LazyFrame) count Integer] (or Frame LazyFrame))
(lispish.frames/distinct [frame (or Frame LazyFrame) names (or Keyword String)] (or Frame LazyFrame))
(lispish.frames/drop-missing [frame (or Frame LazyFrame) names (or Keyword String)] (or Frame LazyFrame))
(lispish.frames/fill-missing [frame (or Frame LazyFrame) names-and-values Any] (or Frame LazyFrame))
(lispish.frames/describe [frame (or Frame LazyFrame)] (or Frame LazyFrame))
(lispish.frames/append [frame (or Frame LazyFrame) frames (or Frame LazyFrame)] (or Frame LazyFrame))
(lispish.frames/join [left (or Frame LazyFrame) right (or Frame LazyFrame) on (or Keyword String Vector Map) suffix String]
                     (or Frame LazyFrame))
(lispish.frames/pivot-longer [frame (or Frame LazyFrame) columns (or Vector List) names-to (or Keyword String)
                              values-to (or Keyword String)] (or Frame LazyFrame))
(lispish.frames/pivot-wider [frame (or Frame LazyFrame) names-from (or Keyword String) values-from (or Keyword String)]
                            (or Frame LazyFrame))

; charts
(lispish.frames/bar [frame (or Frame LazyFrame) x (or Keyword String) y (or Keyword String) series (or Keyword String)
                     title (or String nil) width (or Integer nil) height (or Integer nil)])
(lispish.frames/line [frame (or Frame LazyFrame) x (or Keyword String) y (or Keyword String) series (or Keyword String)
                      title (or String nil) width (or Integer nil) height (or Integer nil)])
(lispish.frames/scatter [frame (or Frame LazyFrame) x (or Keyword String) y (or Keyword String) series (or Keyword String)
                         title (or String nil) width (or Integer nil) height (or Integer nil)])
(lispish.frames/histogram [frame (or Frame LazyFrame) column (or Keyword String) bins Integer title (or String nil)
                           width (or Integer nil) height (or Integer nil)])

; lazy plans and channels
(lispish.frames/sink [plan (or Frame LazyFrame) path String separator (or String Char) batch Integer] Integer)
(lispish.frames/scan [path String separator (or String Char) types Map infer Boolean max-record Integer
                      table (or Integer String)] LazyFrame)
(lispish.frames/lazy [frame (or Frame LazyFrame)] LazyFrame)
(lispish.frames/collect [plan (or Frame GroupedFrame LazyFrame)] (or Frame GroupedFrame))
(lispish.frames/explain [plan LazyFrame] LazyFrame)
(lispish.frames/batch [size Integer arguments Any] Chan)
(lispish.frames/from-chan [channel Chan])

; DuckDB
(lispish.duck/sql [query String arguments Any] Frame)
(lispish.duck/read-parquet [path String] Frame)
(lispish.duck/scan-parquet [path String] LazyFrame)
(lispish.duck/write-parquet [data (or Frame LazyFrame) path String] Integer)
(lispish.duck/read-arrow [path String] Frame)
(lispish.duck/scan-arrow [path String] LazyFrame)
(lispish.duck/write-arrow [data (or Frame LazyFrame) path String] Integer)
