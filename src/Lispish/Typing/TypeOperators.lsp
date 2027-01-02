; The signature, doc and example of each word that starts a type in brackets:
; (deftype-operator name doc [argument...] example), quoted as it is data. Editors read them; a program cannot declare
; its own.

'(deftype-operator or
  "A value of any one of the types. (or T nil) lets nil be given."
  [ type type...]
  "(defn f [(x :type (or String nil))] x)")
'(deftype-operator and
  "A value of every one of the types, such as two interfaces, or two shapes, whose keys are put together."
  [ type type...]
  "(defn f [(x :type (and {:id Integer} {:name String}))] x)")
'(deftype-operator where
  "A value of the type for which the test is true. The description is what errors say was expected."
  [ type test description]
  "(defn f [(n :type (where Integer even? \"an even number\"))] n)")
'(deftype-operator one-of
  "One of the values listed, and no other. A value may be written (value \"description\")."
  [ value...]
  "(defn f [(mode :type (one-of :fast :slow))] mode)")
'(deftype-operator suggest
  "Offers the values listed, and takes any other too."
  [ value...]
  "(defn f [(format :type (suggest :csv :tsv))] format)")
'(deftype-operator Integer
  "A whole number, optionally bounded."
  [ [:min n] [:max n]]
  "(defn f [(port :type (Integer :min 1 :max 65535))] port)")
'(deftype-operator Number
  "A number of any kind, optionally bounded."
  [ [:min n] [:max n]]
  "(defn f [(rate :type (Number :min 0))] rate)")
'(deftype-operator String
  "Text, optionally bounded in length or held to a pattern."
  [ [:min-length n] [:max-length n] [:matches pattern]]
  "(defn f [(code :type (String :min-length 3))] code)")
'(deftype-operator List
  "A list of items of one type."
  [ type [:min-length n] [:max-length n]]
  "(List String)")
'(deftype-operator Vector
  "A vector of items of one type."
  [ type [:min-length n] [:max-length n]]
  "(Vector Integer)")
'(deftype-operator Set
  "A set of items of one type."
  [ type [:min-length n] [:max-length n]]
  "(Set Keyword)")
'(deftype-operator LazySeq
  "A lazy sequence of items of one type."
  [ type]
  "(LazySeq Integer)")
'(deftype-operator Array
  "A .NET array of items of one type."
  [ type [:min-length n] [:max-length n]]
  "(Array Byte)")
'(deftype-operator Seq
  "Anything that can be walked, with items of one type."
  [ type [:min-length n] [:max-length n]]
  "(Seq String)")
'(deftype-operator Atom
  "An atom that holds a value of the type."
  [ type]
  "(Atom Integer)")
'(deftype-operator TRef
  "A tref that holds a value of the type."
  [ type]
  "(TRef Integer)")
'(deftype-operator Pid
  "The pid of a process that runs a server."
  [ server]
  "(defserver counter (init [] 0)) (defn f [(c :type (Pid counter))] c)")
'(deftype-operator Task
  "A .NET task whose result is of the type."
  [ type]
  "(Task Integer)")
'(deftype-operator Map
  "A map with keys and values of the types given."
  [ key value [:min-length n] [:max-length n]]
  "(Map Keyword String)")
'(deftype-operator MutableDictionary
  "A .NET dictionary that can change, with keys and values of the types given."
  [ key value]
  "(MutableDictionary String Integer)")
'(deftype-operator Tuple
  "A list or vector of a fixed length, with a type for each place, as a .NET method with out parameters gives."
  [ type...]
  "(defn f [(pair :type (Tuple Boolean Int32))] pair)")
'(deftype-operator fn
  "A function. & before the last type is for any number of further arguments."
  [ [type...] result]
  "(defn f [(test :type (fn [Integer] Boolean))] (test 1))")
'(deftype-operator Optional
  "For a key of a shape that may be left out."
  [ type]
  "(defn f [(to :type {:city String :zip (Optional String)})] to)")
'(deftype-operator Frame
  "A data frame with these columns and no others. (Frame (open {...})) may have more, and (Frame Sale) has the fields of a record."
  [ columns]
  "(Frame {:fruit String :units (or Int64 nil)})")
'(deftype-operator Plan
  "A lazy plan that gives a frame of these columns. The columns are checked before a program runs."
  [ columns]
  "(Plan {:units Int64})")
'(deftype-operator Pick
  "The keys listed, of a shape or a record."
  [ shape :key :key...]
  "(Pick {:id Int32 :name String} :id)")
'(deftype-operator Omit
  "A shape or a record without the keys listed."
  [ shape :key :key...]
  "(Omit {:id Int32 :name String} :id)")
'(deftype-operator Merge
  "The keys of each shape. Where two have a key, the later one wins."
  [ shape shape...]
  "(Merge {:id Int32} {:name String})")
'(deftype-operator Partial
  "A shape or a record with every key optional."
  [ shape]
  "(Partial {:id Int32 :name String})")
'(deftype-operator Get
  "The type at one key of a shape or a record."
  [ shape :key]
  "(Get {:id Int32} :id)")
'(deftype-operator KeysOf
  "One of the keys of a shape or a record, as one-of writes them."
  [ shape]
  "(KeysOf {:id Int32 :name String})")
'(deftype-operator match-arg
  "A function's result, which the value of an argument picks. Where only running can tell the value, it is any of them."
  [ parameter value type value type...]
  "(defn f [(as :type (one-of :n :s))] :returns (match-arg as :n Int32 :s String) (if (= as :n) 1 \"1\"))")
'(deftype-operator match-type
  "The result of the first pattern that the type fits. [E] names what the patterns fill, and _ comes last."
  [type [variable...] pattern result _ result]
  "(match-type (List Int32) [E] (List E) E _ String)")
