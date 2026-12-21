# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/).

## [0.1.0-preview.8.0.0] — 2026-12-21

### Changed

- **Breaking:** depends on `Pure.Primitives` 4.1.0, `Pure.RelationalSchema`
  3.0.0, `Pure.RelationalSchema.HashCodes` 4.0.0,
  `Pure.RelationalSchema.Storage` 0.1.0-preview.9.0.0 and
  `Pure.Collections.Generic` 0.1.0-preview.4.0.0. Their values throw
  `NotSupportedException` from `Equals`, and the table hashes (`TableHash`)
  that match the conditions of a `PureQLFilteredSchemaDataSet` to its tables
  have new values: a table hash computed with an earlier
  `Pure.RelationalSchema.HashCodes` and persisted must be recomputed.
- **Breaking:** `Equals` of `PureQLProjection` and
  `PureQLFilteredSchemaDataSet` throws `NotSupportedException`, also for the
  same instance, as `GetHashCode` already did; so do `Equals` and
  `GetHashCode` of a projection's `TableSchema` and of the column type of a
  `decimal` result column. Before, `Equals` returned `true` for the same
  instance and, for a filtered dataset, threw for another one. Compare them
  with `ReferenceEquals`.
- **Breaking:** the indexer of `PureQLFilteredSchemaDataSet` throws
  `KeyNotFoundException` for a table the origin does not have, where it
  threw `NotSupportedException`.

### Fixed

- A `decimal` range frame took in a key just beyond its distance when
  `key - distance` needs more than 28 digits: the bound was rounded to 28
  digits, onto that key. With the distance `0.7499999999999999999999999999`,
  the window of the key `2.25` held the rows of `1.5`. The bound is now
  exact (#293).
- A surrogate without its pair sorted after U+E000-U+FFFF and after the
  characters beyond U+FFFF, in `orderBy`, comparisons, `min` / `max`,
  `greatest` / `least`, `mode` and `percentileDiscrete`. It is now ordered
  as the code point it is, as `length` and `contains` already read it
  (#310).
- Date math with an amount beyond 32 bits, such as `now+3000000000s`, which
  `DateTimeOffsetParameter(new Long(3_000_000_000))` writes, failed as out of
  range although its instant is in 2121. Every amount is now a 64-bit
  integer; only the value has to be in the years 0001 to 9999
  (Pure.RelationalSchema.Storage.PureQL.Projection.Parameters#26).
- A `sum`, `average` or `count` over a window frame evaluated its operand
  and its condition for every row of the partition once one row read it, so
  an error in a row that no evaluated frame holds, such as a row whose own
  window `if` never reaches, failed the query. Only the rows of the frames
  that are evaluated are now evaluated, each once (#303).

## [0.1.0-preview.7.1.3] — 2026-12-17

### Fixed

Cases where a query failed, or ended the process, although the specification
asks for a result:

- A query with nested string operators, `concat` for instance, held its
  operand twice at every level, so the tree doubled with each one. About 20
  nested levels took tens of seconds and ended in a stack overflow, which
  cannot be caught: one query ended the host process. The same held for
  `nullIfEqual` of any type. The operand is now held once and the tree grows
  with the number of operators: 12 nested `concat` of a nullable field are 89
  nodes of the tree, not 32,819, and 1,050 characters of SQL, not 1,458,437.
  A chain of `extractRegex` still grows with the square of its length (#325).
- An equality of `on` that can fail, `asInteger` of a text for instance, was
  made a key of the hash join wherever it stood in the `and`, so it was
  evaluated also for the rows an earlier condition of the same `and` excludes,
  and failed the query. It is a key only if it is the first condition or
  cannot fail; any other filters the pairs (#323).
- A `where` condition reading a part of a datetime (`year` to `microsecond`)
  in a zone given as a literal or a parameter was moved below the joins and
  failed for a row they drop, when the local date of the instant lies outside
  the years 0001 to 9999. Such a condition stays after the joins unless the
  zone keeps every date, as UTC does (#324).
- The partition and sort keys of a window function under `if`, `coalesce`,
  `and` or `or` were evaluated for every row, so a key that fails failed the
  query although no row reaches the function. Nothing of the window is now
  evaluated until a row reaches it (#326).
- An ordering comparison (`greaterThan`, `lessThan` and the like) with a null
  literal was folded to `false` when the tree was built, which hid the error
  of its other operand. It is folded only where that operand cannot fail; the
  same for `equal` of a value that cannot be null with a null literal. Not
  covered: translated, `greaterThan` and `lessThan` with a null literal still
  hide the error, as PostgreSQL drops the comparison without evaluating the
  operand, and in memory a null column on the left still skips the right
  operand (#327; #304 stays open).

## [0.1.0-preview.7.1.2] — 2026-12-11

### Fixed

Deviations found by tests written from specification `0.1.0-preview.3.0.0`
clause by clause (#313):

- A literal `offset`, `buckets`, frame count, range distance or `maxDepth`
  below its minimum was accepted, and the query ran with it. It is now an
  `ArgumentException` when the projection is built, as a parameter bound to
  such a value already was: an `offset`, `buckets` and `maxDepth` are 1 or
  more, a frame count and a range distance are above zero. A side of a frame
  or a range that has no rows is left out, not written as `0` (#314).
- A `where` condition over one source was evaluated below the joins, so a
  condition that can fail, a division for instance, failed the query for a
  row the joins drop. In a query with joins such a condition is now
  evaluated after them (#315).
- An enumerator of a projection disposed before its first row was asked for
  left the provider's values open: for a translated query, a database
  reader. Disposing it now closes them (#316).

## [0.1.0-preview.7.1.1] — 2026-12-10

### Changed

- A projection read with `await foreach` now runs the provider's query
  asynchronously: it asks the provider for the typed query
  (`CreateQuery<T>`) and reads it as an `IAsyncEnumerable<T>` when the
  provider offers one, passing the cancellation token on. Before, the
  synchronous run was wrapped in `ToAsyncEnumerable()`, so the query ran
  synchronously and the token never reached it. A provider without
  asynchronous enumeration is read as before, with the token checked before
  each row, and a query the provider refuses still falls back to memory
  (#301).
- A filtered table read asynchronously reads its provider's query as an
  `IAsyncEnumerable<IRow>` when it is one.

## [0.1.0-preview.7.1.0] — 2026-11-29

### Fixed

Deviations from specification `0.1.0-preview.3.0.0` found by its edge-case
suite (#291):

- A subquery with `distinctBy` read by `in` lost its `distinctBy` unless it
  was paged, so `in` saw the rows `distinctBy` drops. It is now dropped only
  when it lists the column `in` reads, where it changes nothing.
- A window function under `if`, `coalesce`, `and` or `or` was computed for
  every row, so an error in a branch that is not taken, or the `default` of
  `previous` / `next` where it is not read, failed the query. It is computed
  only for the rows that evaluate it.
- `round(divide(x, nullIfEqual(y, 0)))`, and any `round` of a quotient
  whose divisor is guarded, rounded the exact quotient once instead of the
  quotient `divide` rounds to 28 digits.
- `timeAddSeconds` of a large amount gave a wrong time or failed instead of
  wrapping around midnight, and `datetimeAddSeconds` of about 58 456 years
  wrapped its 64-bit ticks and returned a datetime instead of failing.
- A zone's offset was read to the minute: local mean time and the few later
  offsets of seconds (`Africa/Monrovia` until 1972, `Europe/Moscow` until
  1919, …) are now read to the second, from the stretches of such offsets
  of the IANA database compiled into the library.
- The `next` of a recursive subquery that also read the subquery as the list
  of `in` in a join's `on` was not rejected.
- `normalize` of a string holding U+FFFE failed (`ArgumentException`), and
  `contains` / `startsWith` / `endsWith` found half a surrogate pair in the
  pair, in memory and in a folded constant.
- A parameter value in another spelling than a literal's (`1.50`, `1e3`,
  `+5`, `007`, `18:30`, a datetime with an offset, an upper-case uuid) was
  bound, and a `decimal` of more than 28 decimal places was rounded: both
  are now `ArgumentException`. An `integer` written `5.0` is 5. `True` /
  `False`, a datetime without `Z` and a seventh digit of a second, which
  `Pure.RelationalSchema.Storage.PureQL.Projection.Parameters` writes, are
  still read.
- A `decimal` result a provider computed in 29 digits is rounded to the
  specification's 28 when it is read back.

### Added

- `PureQLText.Normalize`, `Contains`, `StartsWith` and `EndsWith`: the
  operators as the specification defines them, which a tree run in memory
  computes where it names the `string` methods.

### Changed

- Tests run the samples over PostgreSQL with
  `Pure.RelationalSchema.Storage.PostgreSQL.Querying` 0.1.0-preview.0.13.0
  and its translator, `Linq.Expressions.Translation.PostgreSql`
  0.1.0-preview.0.11.0 (was 0.1.0-preview.0.12.0 and 0.1.0-preview.0.10.0).
  A decimal quotient and average now keep the digits of `System.Decimal` and
  a stored datetime its fraction of a second, so 13 tests of
  `TranslatedDivergenceTests` are no longer skipped, and every sample still
  runs. The translator now orders `StringComparer.Ordinal` by UTF-16 code
  unit, as .NET does, and names the order of code points
  `PostgreSqlCollation.C`, which this library's tree does not hold: five
  tests of the order of strings beyond U+FFFF are skipped. A product that no
  quotient is part of is left exact, so
  `DecimalProductIsRoundedTo28DecimalPlaces` stays skipped.

## [0.1.0-preview.7.0.1] — 2026-11-25

### Fixed

- A lifted operator over an operand that is itself a lifted operation or an
  `if` held the operand twice, once checked for null and once read, so the
  tree doubled at every level of nesting: thirty nested `round(add(…))` did
  not finish building. The check and the value are now built from the
  operand's parts, and a nested expression costs its length.
- `previous` / `next` of a `boolean` whose operand and `default` are the
  literals `true` and `false` failed to build (`ArgumentException`): the
  conditional was simplified to its test, of type `bool` where the column is
  `bool?`.

### Changed

- Tests run every sample of `PureQL.CSharp.Model.Samples`
  0.1.0-preview.4.1.0, 386 queries (was 151 of 0.1.0-preview.4.0.0). The
  provider refuses 214 of them (was 53) and 14 read no stored table (was 1);
  `BlankValuesOfEveryTypeAsNullQuery` over the PostgreSQL fixtures is skipped
  until the provider reads a stored time with its seconds
  (kudima03/Pure.RelationalSchema.Storage.PostgreSQL.Querying#101).

## [0.1.0-preview.7.0.0] — 2026-11-25

Implements PureQL specification `0.1.0-preview.3.0.0` on
`PureQL.CSharp.Model` `0.1.0-preview.15.0.0` (was specification
`0.1.0-preview.2.0.1` on model `0.1.0-preview.13.0.0`; the model releases
`0.1.0-preview.14.0.0` and `0.1.0-preview.14.1.0` are skipped).

### Added

- **Queries.** Combined queries (`unionAll`, `union`, `intersect`, `except`)
  as the main query, a subquery or an input; inline rows; recursive
  subqueries with a plain or a grouped `next` and `maxDepth`, a row beyond
  which fails the query (`InvalidOperationException`); `orderBy` by a `select`
  column; `pagination` with only `skip` or only `take`.
- **Window functions** in a plain query: every aggregate over a partition, a
  frame of rows or a range of values (`integer`, `decimal`, `date`,
  `datetime` keys), `rowNumber`, `rank`, `denseRank`, `percentRank`,
  `cumulativeDistribution`, `ntile`, `previous` and `next`.
- **Operators.** `abs`, `sign`, `truncate`, `greatest` / `least`, `round`
  with `halfEven`, decimal `integerDivide` and `modulo`, `nullIfEqual`;
  `power`, `sqrt`, `exp`, `ln`, `log10`, `log`, `sin`, `cos`, `tan`, `asin`,
  `acos`, `atan`, `atan2`, `pi`; the string operators, `contains` /
  `startsWith` / `endsWith`, `foldCase`, `normalize`, `removeDiacritics`,
  `matchesRegex` / `extractRegex` / `replaceRegex`; the date and time parts,
  `startOf…`, months (`dateAddMonths`, `dateDiffMonths`, `datetimeAddMonths`,
  `datetimeDiffMonths`), `dateFromParts` / `timeFromParts` /
  `datetimeFromParts`, an optional `zone` wherever the specification has
  one; `as…`, `tryAs…`, `asNullable`.
- **Aggregates.** `countDistinct`, `first` / `last`, `concatAll`, `median`,
  `percentileContinuous` / `percentileDiscrete`, `mode`, the variances,
  standard deviations and covariances, `correlation`, `regressionSlope` /
  `regressionIntercept` / `regressionRSquared`.
- **Public functions and query operators**, which the tree calls where the
  BCL has no member that computes exactly what the specification defines,
  and which a provider recognises by their method: `PureQLMath`,
  `PureQLText`, `PureQLTime`, `PureQLConversions`, `PureQLAggregates`,
  `PureQLWindows` with `PureQLWindow<TRow>`, `PureQLFrame` and
  `PureQLRangeUnit`, and `PureQLRecursion`. The README lists the tree shape
  of every new construct. Called as code, the `IQueryable` forms of
  `PureQLWindows.Over` and `PureQLRecursion.Recursive` compute the operator
  over a LINQ to Objects query and refuse another provider's query with
  `NotSupportedException`, so a provider that evaluates closed calls while
  reading a tree (`Pure.RelationalSchema.Storage.PostgreSQL.Querying`)
  falls back to memory instead of looping.
- **Checks when a projection is built** (`ArgumentException`): the inputs of
  a set operation and the rows of an inline subquery have the same aliases
  and types that meet; the rules of a recursive subquery; an `orderBy`
  column is a `select` alias; a parameter has one type in the document; a
  regular expression, literal or bound, is a pattern of the dialect and has
  the group asked for; a zone, literal or bound, is a time zone name; a bound
  `fraction`, frame count, range distance, `offset`, `buckets` and `maxDepth`
  are in range; a `decimal` parameter has at most 28 digits.

### Changed

- **Breaking:** targets .NET 11 only (`net8.0`, `net9.0` and `net10.0` are
  dropped): `PureQL.CSharp.Model` `0.1.0-preview.15.0.0` is built with C# 15
  unions. Every query is built with the records of that model: the `OneOf`
  wrappers are gone, a paginated query requires `orderBy`, select items and
  group keys are one record each (see the model's changelog).
  `PureQLFilteredSchemaDataSet` takes the model's `BooleanRow` union.
- **Breaking:** results follow the specification's 3.0.0 semantics where
  they differ from what .NET computes. Run in memory, a `decimal` result is
  computed exactly and rounded once, half away from zero, to at most 28
  significant digits and 28 decimal places (`10 / 3` is
  `3.333333333333333333333333333`, where `System.Decimal` gave 29 digits),
  and a magnitude of 10²⁸ or more is an `OverflowException`; `sum` and
  `average` are computed from the exact values in any order, so a partial
  sum beyond 64 bits no longer fails; `add`, `subtract` and `multiply` over a
  list of integers and decimals keep their integer steps, checked; `round`
  to a negative number of digits rounds the exact quotient once.
- **Breaking:** `greaterThanOrEqual` and `lessThanOrEqual` of two nulls are
  `true`, as the specification now defines; in the tree such a comparison of
  two nullable operands is `a >= b || (a == null && b == null)`.
- `dateAddDays`, `timeAddSeconds` and `datetimeAddSeconds` read `operand` and
  `days` / `seconds`; `round` with `digits` keeps the type of its operand;
  `floor`, `ceiling` and `round` without `digits` take a `decimal`.
- The tree of every construct of specification `0.1.0-preview.2.0.1` is
  otherwise unchanged, so a provider that translated it still does. A query
  that holds a function or a query operator of this library is refused by
  `Pure.RelationalSchema.Storage.PostgreSQL.Querying` `0.1.0-preview.0.10.0`
  and runs in memory, until the provider translates it.

### Removed

- Target frameworks `net8.0`, `net9.0` and `net10.0`.

## [0.1.0-preview.6.2.0] — 2026-11-11

### Added

- Target framework `net11.0`; `net8.0`, `net9.0` and `net10.0` are kept.

### Changed

- Updated the Pure.* dependencies (`Pure.Primitives`, `Pure.RelationalSchema`,
  `Pure.RelationalSchema.HashCodes`, `Pure.RelationalSchema.Storage`,
  `Pure.RelationalSchema.Storage.PureQL.Projection.Parameters.Abstractions`,
  `Pure.Collections.Generic`) to their .NET 11 releases.
- Simplified collection initialization to satisfy the .NET 11 analyzers.

## [0.1.0-preview.6.1.0] — 2026-11-05

### Added

- `PureQLFilteredSchemaDataSet`: an `IStoredSchemaDataSet` over another one
  whose tables hold only the rows a PureQL condition (`BooleanRow`) is true
  for, so a host can restrict what a query reads, per table, to the rows a
  user may read (Elegant-soft/Concentrator#687). Conditions are given per
  table, matched by `TableHash`; a table without one is the origin's table.
  A `PureQLProjection` over it roots every scan of a filtered table, in the
  main query and in subqueries, on `Constant(table).Where(row => condition)`,
  below the joins and aggregates: a row the condition drops does not exist
  for the query (an outer join still gives the preserved side, with nulls),
  and the stored tables' provider still gets the whole query, so the
  condition is part of the one SQL statement, at the table's scan. A row is
  kept only where the condition is true, as with `where`.
- A condition's fields are columns of its table, declared with their type
  and nullability as a query's fields are; a field's source is not read.
  A field that names no column, a field declared with another type, a read
  of a parameter, a group key or a subquery column, or a condition given for
  a table the dataset does not have raises `ArgumentException` when the
  table (or, for an unknown table, the dataset) is read, before any row; a
  table is never read unfiltered.

## [0.1.0-preview.6.0.0] — 2026-11-02

### Changed

- **Breaking:** `datetime` result cells are written in UTC with the `Z`
  designator, the specification's one spelling of a `datetime`:
  `2025-01-01T15:54:04Z`, with fractional seconds only when present
  (`2025-01-01T15:54:04.5Z`). They were written without an offset, so
  readers took them for local time and a cell was not a valid `datetime`
  literal; a `datetime` literal now comes back exactly as it was sent, and a
  result cell can be bound as a parameter value unchanged (#267). Readers
  that append `Z` themselves or compare the old text must change. The public
  API is unchanged.

## [0.1.0-preview.5.1.0] — 2026-10-31

### Added

- Date math parameters: the value of a `date`, `time` or `datetime`
  parameter may be date math such as `now-10d` or `now-1M-5d`, which the
  current and offset parameters of
  `Pure.RelationalSchema.Storage.PureQL.Projection.Parameters` write. It has
  its value at the instant each run starts: every enumeration reads the clock
  once and binds the date math at that UTC instant, truncated to the
  microsecond, before the query goes to the provider or runs in memory.
  Years and months move it by calendar months together, the day clamped,
  then days, hours, minutes and seconds; a time wraps around midnight.
  Malformed date math (a unit the type does not take, units out of order or
  repeated, parts that mix signs) and values out of range fail when the
  projection is built, with `ArgumentException`.
- `PureQLProjection` constructors taking a `TimeProvider`, the clock date
  math reads; the other constructors use `TimeProvider.System`.

## [0.1.0-preview.5.0.0] — 2026-10-30

### Fixed

- A stored field is read by `Pure.RelationalSchema.Storage.PostgreSQL.Querying`
  0.1.0-preview.0.9.0 as its typed column instead of its cell text parsed
  back: a join or filter on a `date`, `datetime`, `time`, `uuid`, integer or
  boolean field compares the column itself, so PostgreSQL hashes or merges
  the join, uses its statistics and indexes, and no longer formats and
  parses every pair of rows (#250). A date range join of a few thousand rows
  a side takes under a second instead of half a minute. A field declared
  non-null is the column's value, which the provider and the translator
  (`Linq.Expressions.Translation.PostgreSql` 0.1.0-preview.0.7.0) take as
  never null, so it still compares with `=`; an empty cell there is now a
  NULL that matches nothing, where the text parse failed the query.
- An aggregate over all rows in a plain `select` is translated by the
  translator 0.1.0-preview.0.7.0 as a window aggregate (`COUNT(*) OVER ()`,
  `SUM(...) OVER ()`, ...) computed in the pass that reads the rows, instead
  of a scalar subquery that ran the whole `from`/`joins`/`where` a second
  time (#248). The tree is unchanged: the aggregate reads the one shared
  subtree of the query's rows, which the translator recognises below the
  projection.

### Changed

- **Breaking:** query parameters are bound to Pure parameters. The
  `PureQLProjection` constructors that take parameters take
  `IReadOnlyDictionary<string, IParameter>` (from
  `Pure.RelationalSchema.Storage.PureQL.Projection.Parameters.Abstractions`,
  a new dependency) instead of `IReadOnlyDictionary<string, ILiteral>`. A
  parameter's `Type` is checked against the query's: an integer binds a
  decimal, a typed null binds only a nullable parameter, and a list
  (`IListParameter`) binds item by item. A missing parameter, a type
  mismatch or a value that does not parse is an `ArgumentException` when
  the projection is built.
- The translated sample, join and plan tests run with the provider
  0.1.0-preview.0.9.0 and the translator 0.1.0-preview.0.7.0; the plan
  tests of #248 and #250 are no longer skipped.

## [0.1.0-preview.4.6.0] — 2026-10-28

### Fixed

- A join key the query declares nullable that `on` or `where` guards with
  `notEqual(key, null)` is compiled as the key or, where it is null, the
  default of its type, so a translating provider compares it with `=`
  instead of `IS NOT DISTINCT FROM`, and PostgreSQL hashes or merges the
  join instead of running a nested loop (#249). The guard drops every row
  with a null key, so the result is unchanged.
- A parameter given no literal is rejected with `ArgumentException` when
  the projection is built, together with the other parameter checks,
  instead of `NotSupportedException` when the query reads it (#251). A
  query with parameters thus needs the constructor taking the literals.
- A decimal result is written exactly, in the specification's spelling (no
  exponent, no trailing zeros in the fraction), instead of as a double
  (`divide(1, 3)` is `0.3333333333333333333333333333`, not
  `0.33333333333333337`), and a decimal result column is typed by a column
  type named `decimal` that holds it exactly, instead of `double` (#252).

### Changed

- Every sample of `PureQL.CSharp.Model.Samples` is verified to be translated
  by `Pure.RelationalSchema.Storage.PostgreSQL.Querying` 0.1.0-preview.0.8.0
  with `Linq.Expressions.Translation.PostgreSql` 0.1.0-preview.0.6.2 to one
  SQL statement over PostgreSQL and to return its expected result, without
  falling back to memory (`TranslatedSampleTests`, no longer skipped).

## [0.1.0-preview.4.5.1] — 2026-10-28

### Fixed

- A field the query declares non-null is read without a null check, so a
  translating provider joins and filters on it with `=` instead of
  `IS NOT DISTINCT FROM`, and PostgreSQL hashes or merges such a join
  instead of running a nested loop over every pair of rows (#243). An empty
  cell under a non-null declaration fails to parse, as the declaration
  rules it out.

## [0.1.0-preview.4.5.0] — 2026-10-27

### Fixed

- Enumerating a projection hands the query below its result rows to the
  provider of the stored tables it reads, as `provider.CreateQuery(query)`,
  and maps the values it returns to result rows; a translating provider
  thus runs the whole query as one SQL statement, and the tables are no
  longer read in full for every query (#237). The tree runs in memory only
  over tables held in memory (LINQ to Objects' `EnumerableQuery`) or when
  the provider refuses the query with `NotSupportedException` before its
  first value; any other exception of the provider fails the enumeration.

### Added

- `PureQLProjection.Execution` (`QueryExecution.NotRun`, `Translated` or
  `InMemory`) tells where the last enumeration ran the query, and
  `PureQLProjection.FallbackReason` holds the provider's
  `NotSupportedException` when the query fell back to memory.

### Changed

- The projection's tree always ends in the `Select` that builds the result
  rows, which is no longer simplified into the query: it only maps the
  items of the query's row tuple, and pagination ends the query below it.

## [0.1.0-preview.4.4.1] — 2026-10-25

### Changed

- Joins whose condition equates the rows so far with the joined source are
  hash joins instead of nested loops: `Join` for inner joins, `GroupJoin`
  with `DefaultIfEmpty` for left and right joins, and a left join plus the
  unmatched joined rows for full joins. Null keys still match, as `=` says.
  A chain of joins over thousands of rows no longer takes minutes.
- Running a projection in memory compiles its tree once per run, reads each
  stored table once, and computes each uncorrelated subquery once; `in`
  over a subquery is a hash-set lookup.

### Fixed

- A comparison of two string literals folded at build time uses code-point
  order, as the specification requires, instead of UTF-16 ordinal order.

## [0.1.0-preview.4.4.0] — 2026-10-23

### Changed

- Updated `Pure.RelationalSchema` dependency from `2.0.3` to `2.1.0`.

## [0.1.0-preview.4.3.0] — 2026-10-22

### Added

- `PureQLProjection` constructors taking an
  `IReadOnlyDictionary<string, ILiteral>` bind query parameters to literals
  by name. Each literal is checked against its parameter's type (an integer
  literal binds a decimal parameter; a typed null binds only a nullable
  one); a mismatch, or a bound pagination value out of range, throws
  `ArgumentException`. Reading a parameter that is not bound still throws
  `NotSupportedException`.

## [0.1.0-preview.4.2.0] — 2026-10-22

### Changed

- Updated `Pure.Primitives` dependency from `3.6.5` to `3.7.0`.

## [0.1.0-preview.4.1.0] — 2026-10-15

### Changed

- The projection compiles its query to one LINQ expression tree, exposed by
  `Expression`, for a LINQ provider to translate to SQL: standard query
  operators over one constant root per stored table, value tuples, BCL
  members, constants and captured parameters, with the result rows built
  only by the last `Select`. Enumerating the projection runs the tree in
  memory, as before, reading each stored table once per enumeration.
- The tree is optimized when it is built: constants fold, conditions
  simplify, `where` conditions move to the sources (or joins, or subqueries)
  they read, adjacent `Where`s merge, redundant `Select`, `OrderBy` and
  `distinctBy` are dropped, only the fields a query reads are read, and
  pagination comes last.
- `add`, `subtract`, `multiply`, `divide`, `integerDivide` and `modulo`
  evaluate every operand, so an operand that fails (an overflow, a division
  by zero) fails the query even when another operand is `null`, as in SQL.
- Without `orderBy`, a `right` join returns its rows in the order of the
  joined source.

## [0.1.0-preview.4.0.0] — 2026-10-14

### Changed

- **Breaking:** updated for `PureQL.CSharp.Model` `0.1.0-preview.13.0.0`,
  which models PureQL specification `0.1.0-preview.2.0.0`. The interpreter
  follows `0.1.0-preview.2.0.1`, which adds microsecond precision.
- **Breaking:** `distinctBy` replaces `distinct`. After `orderBy` it keeps,
  of the rows equal on the listed columns, the first in order, and
  pagination comes after it. `distinctBy` may list only select aliases.
- **Breaking:** group keys have aliases and are referenced by them; key
  aliases must be unique.
- A plain query always returns one row per row left by `where`.
- Seconds in time and datetime arithmetic, and time and datetime averages,
  round half away from zero to the microsecond.

### Added

- Total queries (`MainTotalQuery` / `TotalQuery`): `aggregate` columns and
  exactly one row, even over no rows, also as a one-row subquery source.

## [0.1.0-preview.3.0.0] — 2026-10-10

### Changed

- **Breaking:** rewritten for `PureQL.CSharp.Model` `0.1.0-preview.12.0.0`,
  which models PureQL specification `0.1.0-preview.1.0.0`. The constructor
  now takes a `PureQLQuery` (or a subquery-less `Query`); the previous
  expression model is gone.
- The interpreter follows the specification's semantics: `null` equals
  `null`, exact `decimal` and checked 64-bit `integer` arithmetic,
  code-point string ordering, datetimes as UTC instants, lazy `if`,
  `coalesce`, `and` and `or`.
- Integer result columns are `LongColumnType`; decimal result columns are
  `DoubleColumnType`.
- The NuGet package now ships `README.md`.

### Added

- Every clause and operator of the specification: aliases and self-joins,
  computed group keys, `having`, `orderBy` over any expression, aggregates
  with `predicate` and `over`, `any`/`all`, `in` over lists and subquery
  columns, `if`, `coalesce`, `concat`, rounding, integer division and all
  date/time arithmetic.
- Subqueries read through `from`, `join` and `in`.
- Query validation against the datasets' schemas when the projection is
  built (`ArgumentException`).

### Known gaps

- Parameters cannot be bound; evaluating one raises
  `NotSupportedException`.

## [0.1.0-preview.2.0.0] — 2026-05-28

### Changed

- Updated `PureQL.CSharp.Model` dependency from `0.1.0-preview.10.0.0` to
  `0.1.0-preview.11.0.0`, which tracks PureQL specification
  `0.1.0-preview.0.5.0`.
- `Query.Where` is now `OneOf<BooleanReturning, BooleanArrayReturning>?`
  — `RowsFromDatasets` dispatches on both arms via the new
  `WhereExpressionBuilder.BuildPredicate` entry point.
- `Query.OrderBy` is now `IEnumerable<OrderByItem>?` — `OrderByApplicator`
  honours the per-item `SortDirection` (`Asc`/`Desc`), using
  `OrderByDescending`/`ThenByDescending` for descending keys.
- `Join.On` is now `OneOf<BooleanReturning, BooleanArrayReturning>` —
  `JoinApplicator` routes the union through `BuildPredicate` so each\*
  predicates work as join conditions.
- `Field` union widened with the new `NullField` arm. `OrderByApplicator`
  and `GroupByApplicator` accept it (treated as a constant-null sort /
  group key).
- `NumberReturning` extended with `Arithmetic`, `NumberAggregate`,
  `Count`; `DateReturning` with `DateAggregate`; `StringReturning` with
  `StringAggregate`; `TimeReturning` with `TimeAggregate`;
  `DateTimeReturning` with `DateTimeAggregate`. The `WhereExpressionBuilder`
  match arms are exhaustive; aggregates / single-value arithmetic in
  row-by-row contexts raise `NotSupportedException` and are documented
  in `EXECUTION_GAPS.md`.

### Added

- Execution support for the per-row predicate family
  (`EachBooleanEquality`, `EachNumberEquality`, `EachStringEquality`,
  `EachDateEquality`, `EachTimeEquality`, `EachDateTimeEquality`,
  `EachUuidEquality`, `EachNumberComparison`, `EachStringComparison`,
  `EachDateComparison`, `EachTimeComparison`, `EachDateTimeComparison`,
  `EachAndOperator`, `EachOrOperator`, `EachNotOperator`) inside `Where`
  and `Join.On` predicates. Supports both broadcast (`*Returning`
  right-hand side) and zip (`*ArrayReturning` right-hand side) modes.
- Execution support for the per-row arithmetic family
  (`EachAdd`, `EachSubtract`, `EachMultiply`, `EachDivide`) and the
  per-row date / time / datetime math operators
  (`EachDateAddDays`, `EachDateDiffDays`, `EachTimeAddSeconds`,
  `EachTimeDiffSeconds`, `EachDateTimeAddSeconds`,
  `EachDateTimeDiffSeconds`) as operands of each\*-comparisons inside
  filters. Numeric operations propagate `null` cleanly; division by
  zero yields `null`.
- `Query.Distinct` is honoured by a new `DistinctApplicator` that
  deduplicates by ordinal-compared text cell values.
- New test class `PureQLProjectionEachTests` covering each\* equality,
  comparison, boolean composition, field-to-field comparison, empty
  inputs, descending order, and `Distinct`.
- `EXECUTION_GAPS.md` documenting the remaining executor gaps.
- `CHANGELOG.md` (this file).

### Removed

- The `WhereExpressionBuilder.BuildBoolArrayReturningAsSingleBool` helper
  is no longer reachable as a separate method — its responsibility has
  been folded into `BuildBoolArrayPerRow`, which now handles all eight
  arms of `BooleanArrayReturning`.
