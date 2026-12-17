using System.Linq.Expressions;
using Pure.RelationalSchema.Abstractions.Column;
using Pure.RelationalSchema.Abstractions.Table;
using Pure.RelationalSchema.Storage.Abstractions;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Keys;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.Parameters;

namespace Pure.RelationalSchema.Storage.PureQL.Projection;

// The tree of one query, in the specification's order, as standard query
// operators over IQueryable:
//
//   scan(from) [.Where] (join)* [.Where(rest of where)]
//     plain:   [.Over(window)]* [.OrderBy/ThenBy] .Select(columns)
//     grouped: .GroupBy(keys) [.Where(having)] [.OrderBy/ThenBy] .Select(columns)
//     total:   one-row constant .Select(aggregates over the rows)
//   [.DistinctBy(columns)] [.Skip] [.Take]
//
// A stored source is scanned as Constant(dataset).Select(row => (fields)): a
// root per source, reading only the fields the query reads; a filtered table
// (FilteredTable) is rooted on its origin, as
// Constant(origin).Where(row => condition).Select(row => (fields)), so every
// scan of it, in any query of the document, reads only the rows its condition
// is true for, below the joins and everything else. A where condition
// is split into its and-ed conditions and each moves to the source it reads
// (or to the join that first sees all the sources it reads), unless an outer
// join may leave one of them without a row. A join is a hash join (Join, or
// GroupJoin then SelectMany with DefaultIfEmpty for an outer side) on the
// equalities of its condition between the rows so far and the joined source,
// or a correlated SelectMany when there is none (see Join). An order key the rows do not
// change, a repeated order key and a distinctBy the rows already satisfy are
// dropped, and a subquery read only for membership or by aggregates is not
// ordered. Rows are value tuples (Tuples); the query's own rows, which
// aggregates over all rows read, are one shared subtree. A window function
// of a plain query is computed by a pass over the rows before they are
// ordered and selected (Windows, PureQLWindows.Over): each pass pairs every
// row with the function's value, (row, value), and the select reads it there.
internal sealed class QueryTree
{
    // The operators that give a value, or null, for every value of their
    // operands, so evaluating one is never an execution error; but a part of
    // an instant read in a zone fails where the zone moves its local date out
    // of the calendar (KeepsDates).
    private static readonly HashSet<string> Unfailing =
    [
        "And",
        "Or",
        "Not",
        "If",
        "Coalesce",
        "Greatest",
        "Least",
        "NullIfEqual",
        "Equal",
        "NotEqual",
        "GreaterThan",
        "GreaterThanOrEqual",
        "LessThan",
        "LessThanOrEqual",
        "In",
        "AsNullable",
        "AsString",
        "TryAsInteger",
        "TryAsDecimal",
        "TryAsBoolean",
        "TryAsDate",
        "TryAsTime",
        "TryAsDatetime",
        "TryAsUuid",
        "Length",
        "Upper",
        "Lower",
        "FoldCase",
        "Trim",
        "TrimStart",
        "TrimEnd",
        "Contains",
        "StartsWith",
        "EndsWith",
        "Year",
        "Quarter",
        "Month",
        "Day",
        "DayOfWeek",
        "DayOfYear",
        "Week",
        "WeekYear",
        "Hour",
        "Minute",
        "Second",
        "Microsecond",
    ];

    private readonly DocumentTree _document;

    private readonly QueryClauses _query;

    private readonly IReadOnlyDictionary<string, int> _keys;

    private readonly bool _distinct;

    private readonly bool _ordered;

    private readonly IReadOnlyList<SourceScan> _sources;

    private QueryTree(DocumentTree document, QueryClauses query, QueryUse use)
    {
        _document = document;
        _query = query;
        _keys = (query.GroupBy ?? [])
            .Select((key, index) => KeyValuePair.Create(key.Alias, index))
            .ToDictionary(StringComparer.Ordinal);
        _distinct =
            query.DistinctBy.Count > 0
            && !(use == QueryUse.Membership && query.Pagination is null)
            && !DistinctByCoversGroupKeys();
        _ordered = use == QueryUse.Rows || query.Pagination is not null || _distinct;
        _sources = Scans(
            query.IsTotal || !_ordered ? QueryUse.Aggregated : QueryUse.Rows
        );
        RowType = _sources.Count == 1
            ? _sources[0].RowType
            : Tuples.Of([.. _sources.Select(source => source.RowType)]);
    }

    // A row of the from/joins product: the source's row for one source, a
    // tuple of one row per source for several.
    public Type RowType { get; }

    // The rows left by where: what aggregates over all rows fold.
    public Expression AllRows
    {
        get =>
            field
            ?? throw new InvalidOperationException(
                "Rows are read before where is built."
            );
        private set;
    }

    public static CompiledQuery Build(
        DocumentTree document,
        QueryClauses query,
        QueryUse use
    )
    {
        return new QueryTree(document, query, use).Build();
    }

    public Scope RowScope(Expression row)
    {
        return new Scope(this, field => Field(row, field), null);
    }

    public Expression Key(ParameterExpression group, string alias)
    {
        return Tuples.Item(Expression.Property(group, "Key"), _keys[alias]);
    }

    public Expression Parameter(IParameter parameter)
    {
        return _document.Parameter(parameter);
    }

    public Expression SubqueryColumn(string subquery, string field, Type item)
    {
        CompiledQuery compiled = _document.Member(subquery, field);
        ParameterExpression row = Expression.Parameter(compiled.RowType, subquery);

        return Linq.Select(
            compiled.Rows,
            Expression.Lambda(
                Typed.As(Tuples.Item(row, compiled.Column(field)), item),
                row
            )
        );
    }

    private CompiledQuery Build()
    {
        AllRows = Simplifier.Simplify(Filtered());

        Expression projected = _query.GroupBy is not null ? Grouped(_query.GroupBy)
            : _query.IsTotal ? Total()
            : Plain();

        return new CompiledQuery(
            Simplifier.Simplify(Page(Distinct(projected))),
            Headers.Of(_query)
        );
    }

    private List<SourceScan> Scans(QueryUse use)
    {
        List<Source> sources = [_query.From, .. _query.Joins.Select(join => join.Source)];
        bool[] optional = new bool[sources.Count];

        for (int i = 1; i < sources.Count; i++)
        {
            switch (_query.Joins[i - 1].Kind)
            {
                case JoinKind.Left:
                    optional[i] = true;
                    break;
                case JoinKind.Right:
                    Array.Fill(optional, true, 0, i);
                    break;
                case JoinKind.Full:
                    Array.Fill(optional, true, 0, i + 1);
                    break;
                case JoinKind.Inner:
                default:
                    break;
            }
        }

        ILookup<string, string> fields = Expressions()
            .SelectMany(expression => ModelNode.Nodes(expression, _ => true))
            .OfType<IField>()
            .ToLookup(
                field => field.Source,
                field => field.Field,
                StringComparer.Ordinal
            );
        HashSet<(string Source, string Field)> required = Required();

        return
        [
            .. sources.Select(
                (source, index) => Scan(
                    source,
                    new HashSet<string>(fields[source.Name], StringComparer.Ordinal),
                    field => !required.Contains((source.Name, field)),
                    optional[index],
                    use
                )
            ),
        ];
    }

    // The fields the query declares non-null: one of their references
    // declares them so, and none declares them nullable where its source
    // still has a row of its own. A reference on the optional side of an
    // outer join is declared nullable whatever the field holds, so it says
    // nothing about the field; the sources that are optional at a join's on
    // are those the joins before it made so, as the validator sees them.
    private HashSet<(string Source, string Field)> Required()
    {
        HashSet<(string Source, string Field)> nonNull = [];
        HashSet<(string Source, string Field)> nullable = [];
        HashSet<string> optional = [with(StringComparer.Ordinal)];
        List<Source> sources = [_query.From, .. _query.Joins.Select(join => join.Source)];

        void declare(object expression)
        {
            foreach (
                IField field in ModelNode.Nodes(expression, _ => true).OfType<IField>()
            )
            {
                if (!field.Type.Nullable)
                {
                    _ = nonNull.Add((field.Source, field.Field));
                }
                else if (!optional.Contains(field.Source))
                {
                    _ = nullable.Add((field.Source, field.Field));
                }
            }
        }

        for (int i = 0; i < _query.Joins.Count; i++)
        {
            JoinClause join = _query.Joins[i];
            declare(join.On);
            optional.UnionWith(
                join.Kind switch
                {
                    JoinKind.Left => [join.Source.Name],
                    JoinKind.Right => sources.Take(i + 1).Select(source => source.Name),
                    JoinKind.Full => sources.Take(i + 2).Select(source => source.Name),
                    JoinKind.Inner or _ => [],
                }
            );
        }

        foreach (
            object expression in new object?[] { _query.Where, _query.Having }
                .Concat((_query.GroupBy ?? []).Select(key => key.Expression))
                .Concat(_query.Select.Select(column => column.Expression))
                .Concat(_query.OrderBy.Select(_query.Sorted))
                .OfType<object>()
        )
        {
            declare(expression);
        }

        nonNull.ExceptWith(nullable);
        return nonNull;
    }

    private SourceScan Scan(
        Source source,
        HashSet<string> fields,
        Func<string, bool> nullable,
        bool optional,
        QueryUse use
    )
    {
        if (source.IsSubquery)
        {
            CompiledQuery subquery = _document.Subquery(source.Target, use);
            List<string> read =
            [
                .. subquery
                    .Columns.Select(column => column.Alias)
                    .Where(fields.Contains),
            ];
            ParameterExpression row = Expression.Parameter(subquery.RowType, source.Name);

            return new SourceScan(
                source.Name,
                read,
                Linq.Select(
                    subquery.Rows,
                    Expression.Lambda(
                        Tuples.New(
                            [
                                .. read.Select(alias =>
                                    Tuples.Item(row, subquery.Column(alias))
                                ),
                            ]
                        ),
                        row
                    )
                ),
                optional
            );
        }

        KeyValuePair<ITable, IStoredTableDataSet> table = _document.Table(source.Target);
        List<IColumn> columns =
        [
            .. table.Key.Columns.Where(column => fields.Contains(column.Name.TextValue)),
        ];
        ParameterExpression stored = Expression.Parameter(typeof(IRow), source.Name);

        return new SourceScan(
            source.Name,
            [.. columns.Select(column => column.Name.TextValue)],
            Linq.Select(
                FilteredTable.Root(table.Value),
                Expression.Lambda(
                    Tuples.New(
                        [
                            .. columns.Select(column =>
                                StoredColumn.Read(
                                    stored,
                                    column,
                                    nullable(column.Name.TextValue)
                                )
                            ),
                        ]
                    ),
                    stored
                )
            ),
            optional
        );
    }

    // from, joins and where: each and-ed condition of where at the source
    // or join it belongs to, the rest after the joins. A condition that may
    // fail stays after the joins of a query that has them: where is
    // evaluated for the rows they leave, so a row they drop must not fail
    // the query.
    private Expression Filtered()
    {
        int count = _sources.Count;
        List<object>[] atSource =
        [
            .. Enumerable.Range(0, count).Select(_ => new List<object>()),
        ];
        List<object>[] atJoin =
        [
            .. Enumerable.Range(0, count).Select(_ => new List<object>()),
        ];
        List<object> after = [];

        foreach (object condition in _query.Where is null ? [] : Conjuncts(_query.Where))
        {
            int[] read = [.. Sources(condition)];

            if (
                read.Any(source => _sources[source].Optional)
                || (count > 1 && MayFail(condition))
            )
            {
                after.Add(condition);
            }
            else if (read.Length > 1)
            {
                atJoin[read.Max()].Add(condition);
            }
            else if (read.Length == 1)
            {
                atSource[read[0]].Add(condition);
            }
            else if (!_sources[0].Optional)
            {
                atSource[0].Add(condition);
            }
            else
            {
                after.Add(condition);
            }
        }

        Expression rows = Filtered(0, atSource[0]);

        for (int i = 1; i < count; i++)
        {
            rows = Join(rows, i, Filtered(i, atSource[i]), atJoin[i]);
        }

        if (after.Count == 0)
        {
            return rows;
        }

        ParameterExpression row = Expression.Parameter(RowType, "row");
        Scope scope = RowScope(row);

        return Linq.Where(
            rows,
            Expression.Lambda(Typed.All(after.Select(scope.Test)), row)
        );
    }

    private Expression Filtered(int source, List<object> conditions)
    {
        SourceScan scan = _sources[source];

        if (conditions.Count == 0)
        {
            return scan.Rows;
        }

        ParameterExpression row = Expression.Parameter(scan.RowType, scan.Name);
        Scope scope = new(
            this,
            field => Tuples.Item(row, scan.Field(field.Field)),
            null
        );

        return Linq.Where(
            scan.Rows,
            Expression.Lambda(Typed.All(conditions.Select(scope.Test)), row)
        );
    }

    // inner keeps the pairs on is true for; left also keeps every row so far
    // that matched nothing, right every joined row that matched nothing, and
    // full both, with an all-null source row for the missing side. An and-ed
    // condition of on (or of where, moved into an inner join) that equates
    // an expression over the rows so far with one over the joined source is
    // a join key, unless it may fail and a condition comes before it. With
    // keys the join is a hash join on them, which costs the
    // rows of both sides rather than their product: Join for inner, GroupJoin
    // then DefaultIfEmpty for an outer side, the other conditions filtering
    // the pairs; full is the left join plus the joined rows whose group of
    // matches is empty. Keys compare as equal does (null equals null, an
    // integer equals its decimal), and a tuple of keys is never null, so a
    // null key matches. Without a key the join is a correlated SelectMany
    // over the joined rows the condition holds for.
    private Expression Join(
        Expression rows,
        int source,
        Expression right,
        List<object> conditions
    )
    {
        JoinClause join = _query.Joins[source - 1];
        ParameterExpression left = Expression.Parameter(
            Linq.ElementType(rows.Type),
            "left"
        );
        ParameterExpression joined = Expression.Parameter(
            Linq.ElementType(right.Type),
            _sources[source].Name
        );
        List<(object Left, object Right)> keys = [];
        List<object> rest = [];
        bool first = true;

        // and evaluates a condition only for the pairs no condition before it
        // is false for, while a hash join evaluates its keys for every row of
        // either side. So an equality that may fail is a key only as the first
        // condition; after it, it filters the pairs with the other conditions.
        foreach (object condition in Conjuncts(join.On).Concat(conditions))
        {
            bool key = first || !MayFail(condition);
            first = false;

            if (key && KeySides(condition, source) is (object l, object r))
            {
                keys.Add((l, r));
            }
            else
            {
                rest.Add(condition);
            }
        }

        if (keys.Count == 0)
        {
            return NestedLoopJoin(rows, source, right, left, joined, rest);
        }

        Scope scope = new(this, field => JoinField(left, joined, source, field), null);
        List<object> guards =
        [
            .. Conjuncts(join.On),
            .. conditions,
            .. _query.Where is null ? [] : Conjuncts(_query.Where),
        ];
        List<(Expression Left, Expression Right)> compiled =
        [
            .. keys.Select(key =>
            {
                Expression l = Key(scope, key.Left, guards);
                Expression r = Key(scope, key.Right, guards);
                Type type = Typed.Common(l.Type, r.Type);
                return (Typed.As(l, type), Typed.As(r, type));
            }),
        ];
        LambdaExpression leftKey = Expression.Lambda(
            Tuples.New([.. compiled.Select(key => key.Left)]),
            left
        );
        LambdaExpression rightKey = Expression.Lambda(
            Tuples.New([.. compiled.Select(key => key.Right)]),
            joined
        );

        return join.Kind switch
        {
            JoinKind.Left => OuterJoin(
                rows,
                right,
                leftKey,
                rightKey,
                (left, joined),
                source,
                rest,
                false
            ),
            JoinKind.Right => OuterJoin(
                right,
                rows,
                rightKey,
                leftKey,
                (left, joined),
                source,
                rest,
                true
            ),
            JoinKind.Full => Linq.Concat(
                OuterJoin(
                    rows,
                    right,
                    leftKey,
                    rightKey,
                    (left, joined),
                    source,
                    rest,
                    false
                ),
                Unmatched(rows, right, leftKey, rightKey, (left, joined), source, rest)
            ),
            JoinKind.Inner or _ => InnerJoin(
                rows,
                right,
                leftKey,
                rightKey,
                (left, joined),
                source,
                rest
            ),
        };
    }

    // The pairs equal on the keys, filtered by the other conditions.
    private Expression InnerJoin(
        Expression rows,
        Expression right,
        LambdaExpression leftKey,
        LambdaExpression rightKey,
        (ParameterExpression Left, ParameterExpression Joined) sides,
        int source,
        List<object> rest
    )
    {
        LambdaExpression pair = Expression.Lambda(
            Pair(sides.Left, sides.Joined, source),
            sides.Left,
            sides.Joined
        );
        Expression pairs = Linq.Join(rows, right, leftKey, rightKey, pair);

        if (rest.Count == 0)
        {
            return pairs;
        }

        ParameterExpression row = Expression.Parameter(pair.ReturnType, "row");
        Scope scope = RowScope(row);

        return Linq.Where(
            pairs,
            Expression.Lambda(Typed.All(rest.Select(scope.Test)), row)
        );
    }

    // Each driving row with its matches, (row, matches), then the pairs with
    // each match the other conditions hold for, or with the default row of
    // the other side when there is none. The joined source drives a right
    // join, the rows so far a left join.
    private Expression OuterJoin(
        Expression driving,
        Expression other,
        LambdaExpression drivingKey,
        LambdaExpression otherKey,
        (ParameterExpression Left, ParameterExpression Joined) sides,
        int source,
        List<object> rest,
        bool rightDriven
    )
    {
        Expression groups = Groups(driving, other, drivingKey, otherKey, rightDriven);
        ParameterExpression match = Expression.Parameter(
            Linq.ElementType(groups.Type),
            "match"
        );
        ParameterExpression inner = rightDriven ? sides.Left : sides.Joined;
        Expression driver = Tuples.Item(match, 0);
        (Expression Left, Expression Joined) pair = rightDriven
            ? (inner, driver)
            : (driver, inner);

        return Linq.SelectMany(
            groups,
            Expression.Lambda(
                typeof(Func<,>).MakeGenericType(
                    match.Type,
                    typeof(IEnumerable<>).MakeGenericType(inner.Type)
                ),
                Linq.DefaultIfEmpty(Matches(match, inner, pair, source, rest)),
                match
            ),
            Expression.Lambda(Pair(pair.Left, pair.Joined, source), match, inner)
        );
    }

    // The joined rows no row so far matches, each paired with the default row
    // of the rows so far.
    private Expression Unmatched(
        Expression rows,
        Expression right,
        LambdaExpression leftKey,
        LambdaExpression rightKey,
        (ParameterExpression Left, ParameterExpression Joined) sides,
        int source,
        List<object> rest
    )
    {
        Expression groups = Groups(right, rows, rightKey, leftKey, true);
        ParameterExpression match = Expression.Parameter(
            Linq.ElementType(groups.Type),
            "match"
        );
        Expression joined = Tuples.Item(match, 0);

        return Linq.Select(
            Linq.Where(
                groups,
                Expression.Lambda(
                    Expression.Not(
                        Linq.Any(Matches(match, sides.Left, (sides.Left, joined), source, rest))
                    ),
                    match
                )
            ),
            Expression.Lambda(
                Pair(Expression.Default(sides.Left.Type), joined, source),
                match
            )
        );
    }

    // (driving row, the other side's rows equal on the keys).
    private static Expression Groups(
        Expression driving,
        Expression other,
        LambdaExpression drivingKey,
        LambdaExpression otherKey,
        bool rightDriven
    )
    {
        ParameterExpression row = drivingKey.Parameters[0];
        ParameterExpression matches = Expression.Parameter(
            typeof(IEnumerable<>).MakeGenericType(Linq.ElementType(other.Type)),
            rightDriven ? "lefts" : "matches"
        );

        return Linq.GroupJoin(
            driving,
            other,
            drivingKey,
            otherKey,
            Expression.Lambda(Tuples.New([row, matches]), row, matches)
        );
    }

    // The matches of a driving row the other conditions hold for.
    private Expression Matches(
        ParameterExpression match,
        ParameterExpression inner,
        (Expression Left, Expression Joined) pair,
        int source,
        List<object> rest
    )
    {
        Expression matches = Tuples.Item(match, 1);

        if (rest.Count == 0)
        {
            return matches;
        }

        Scope scope = new(
            this,
            field => JoinField(pair.Left, pair.Joined, source, field),
            null
        );

        return Linq.Where(
            matches,
            Expression.Lambda(Typed.All(rest.Select(scope.Test)), inner)
        );
    }

    // A correlated SelectMany: the joined rows the condition holds for, for
    // each row so far (or the other way round for right), DefaultIfEmpty for
    // an outer side; full is the left join plus the unmatched joined rows.
    private Expression NestedLoopJoin(
        Expression rows,
        int source,
        Expression right,
        ParameterExpression left,
        ParameterExpression joined,
        List<object> conditions
    )
    {
        JoinClause join = _query.Joins[source - 1];
        Scope scope = new(this, field => JoinField(left, joined, source, field), null);
        Expression on = Typed.All(conditions.Select(scope.Test));

        LambdaExpression pair = Expression.Lambda(
            Pair(left, joined, source),
            left,
            joined
        );

        Expression leftJoin(bool outer)
        {
            Expression matches = Linq.Where(right, Expression.Lambda(on, joined));

            return Linq.SelectMany(
                rows,
                Expression.Lambda(
                    typeof(Func<,>).MakeGenericType(
                        left.Type,
                        typeof(IEnumerable<>).MakeGenericType(joined.Type)
                    ),
                    outer ? Linq.DefaultIfEmpty(matches) : matches,
                    left
                ),
                pair
            );
        }

        return join.Kind switch
        {
            JoinKind.Left => leftJoin(true),
            JoinKind.Right => Linq.SelectMany(
                right,
                Expression.Lambda(
                    typeof(Func<,>).MakeGenericType(
                        joined.Type,
                        typeof(IEnumerable<>).MakeGenericType(left.Type)
                    ),
                    Linq.DefaultIfEmpty(Linq.Where(rows, Expression.Lambda(on, left))),
                    joined
                ),
                Expression.Lambda(Pair(left, joined, source), joined, left)
            ),
            JoinKind.Full => Linq.Concat(
                leftJoin(true),
                Linq.Select(
                    Linq.Where(
                        right,
                        Expression.Lambda(
                            Expression.Not(Linq.Any(rows, Expression.Lambda(on, left))),
                            joined
                        )
                    ),
                    Expression.Lambda(
                        Pair(Expression.Default(left.Type), joined, source),
                        joined
                    )
                )
            ),
            JoinKind.Inner or _ => leftJoin(false),
        };
    }

    // A key side the join's on (or where) guards with notEqual(side, null) is
    // read as its value, or the default of its type where it is null: the key
    // is then never null, so a provider compares it with =, which a hash or
    // merge join serves, instead of IS NOT DISTINCT FROM, which needs a nested
    // loop (issue #249). The rows whose key is null pair with those whose key
    // is the default, and the guard drops every row with a null key, those
    // pairs with it, so the join's result is the same.
    private static Expression Key(Scope scope, object side, List<object> guards)
    {
        Expression compiled = scope.Compile(side);
        Type? underlying = Nullable.GetUnderlyingType(compiled.Type);
        bool guarded = guards.Any(guard =>
            NullGuarded(guard) is object operand && operand.Equals(ModelNode.Unwrap(side))
        );

        return !guarded || (underlying is null && compiled.Type != typeof(string))
            ? compiled
            : Expression.Coalesce(
                compiled,
                underlying is null
                    ? Expression.Constant(string.Empty)
                    : Expression.Constant(Activator.CreateInstance(underlying), underlying)
            );
    }

    // The operand a condition of the form notEqual(operand, null) requires
    // not to be null.
    private static object? NullGuarded(object condition)
    {
        object leaf = ModelNode.Unwrap(condition);

        if (Operator.Name(leaf.GetType()) != "NotEqual")
        {
            return null;
        }

        object left = ModelNode.Unwrap(ModelNode.Child(leaf, "Left"));
        object right = ModelNode.Unwrap(ModelNode.Child(leaf, "Right"));

        return IsNullLiteral(right) ? left
            : IsNullLiteral(left) ? right
            : null;
    }

    private static bool IsNullLiteral(object leaf)
    {
        return leaf is ILiteral literal && Literals.Of(literal) is null;
    }

    // The sides of an equality that is a join key: one reads only sources
    // before the joined one, the other only the joined source. The one over
    // the rows so far comes first.
    private (object Left, object Right)? KeySides(object condition, int source)
    {
        object leaf = ModelNode.Unwrap(condition);

        if (Operator.Name(leaf.GetType()) != "Equal")
        {
            return null;
        }

        object left = ModelNode.Child(leaf, "Left");
        object right = ModelNode.Child(leaf, "Right");
        int[] leftReads = [.. Sources(left)];
        int[] rightReads = [.. Sources(right)];

        bool before(int[] read)
        {
            return read.Length > 0 && read.All(index => index < source);
        }

        bool joined(int[] read)
        {
            return read.Length == 1 && read[0] == source;
        }

        return before(leftReads) && joined(rightReads) ? (left, right)
            : joined(leftReads) && before(rightReads) ? (right, left)
            : null;
    }

    // The joined row of the rows so far and the row of the joined source.
    private static Expression Pair(Expression left, Expression joined, int source)
    {
        return Tuples.New(
            source == 1
                ? [left, joined]
                :
                [
                    .. Enumerable.Range(0, source).Select(i => Tuples.Item(left, i)),
                    joined,
                ]
        );
    }

    private Expression JoinField(
        Expression left,
        Expression joined,
        int source,
        IField field
    )
    {
        int index = Source(field.Source);
        Expression row = index == source ? joined
            : source == 1 ? left
            : Tuples.Item(left, index);

        return Tuples.Item(row, _sources[index].Field(field.Field));
    }

    private Expression Field(Expression row, IField field)
    {
        int index = Source(field.Source);
        Expression source = _sources.Count == 1 ? row : Tuples.Item(row, index);

        return Tuples.Item(source, _sources[index].Field(field.Field));
    }

    private Expression Plain()
    {
        (
            Expression rows,
            Func<Expression, Expression> source,
            Func<Expression, IReadOnlyDictionary<object, Expression>> computed
        ) = Windowed();
        ParameterExpression row = Expression.Parameter(
            Linq.ElementType(rows.Type),
            "row"
        );
        Scope scope = new(this, field => Field(source(row), field), null, null, computed(row));

        return Linq.Select(
            Ordered(rows, row, scope),
            Expression.Lambda(Columns(scope), row)
        );
    }

    // The rows with the value of every window function the select and the
    // orderBy read: one pass per function, each over the rows of the pass
    // before and pairing every one of them with the function's value, so
    // after the last pass a row is (...((row, value), value)..., value).
    // A function evaluation may never reach in some rows (Reached: one in
    // a branch if does not take, after the condition that settles an and or
    // an or, after a non-null operand of a coalesce) is computed only for the
    // rows that reach it, and nothing reads its place in the others.
    // Returns the rows, how the query's own row is read from one of them, and
    // where each function's value is read from one of them.
    private (
        Expression Rows,
        Func<Expression, Expression> Source,
        Func<Expression, IReadOnlyDictionary<object, Expression>> Computed
    ) Windowed()
    {
        IReadOnlyList<(
            object Function,
            IReadOnlyList<IReadOnlyList<Step>>? Ways
        )> functions = Reached.In(
            _query
                .Select.Select(column => column.Expression)
                .Concat(_ordered ? _query.OrderBy.Select(_query.Sorted) : [])
        );
        Expression rows = AllRows;
        int passes = functions.Count;

        // The query's own row inside a row of the pass at a depth: the first
        // item, as many times as passes were made over it.
        static Expression inner(Expression row, int depth)
        {
            return depth == 0 ? row : inner(Tuples.Item(row, 0), depth - 1);
        }

        // Where a row of the pass at a depth holds the values of the
        // functions computed so far.
        Dictionary<object, Expression> computed(Expression row, int depth)
        {
            return functions
                .Take(depth)
                .Select(
                    (function, index) => KeyValuePair.Create(
                        function.Function,
                        Tuples.Item(inner(row, depth - index - 1), 1)
                    )
                )
                .ToDictionary(ReferenceEqualityComparer.Instance);
        }

        for (int i = 0; i < passes; i++)
        {
            int depth = i;
            rows = Pass(
                rows,
                functions[i].Function,
                functions[i].Ways,
                row => inner(row, depth),
                row => computed(row, depth)
            );
        }

        return (rows, row => inner(row, passes), row => computed(row, passes));
    }

    // One window function over the rows: every row paired with its value,
    // or, where no way reaches the function, with the default of its type.
    private Expression Pass(
        Expression rows,
        object function,
        IReadOnlyList<IReadOnlyList<Step>>? ways,
        Func<Expression, Expression> source,
        Func<Expression, IReadOnlyDictionary<object, Expression>> computed
    )
    {
        Type element = Linq.ElementType(rows.Type);
        object over = ModelNode.Unwrap(ModelNode.Child(function, "Over"));
        ParameterExpression row = Expression.Parameter(element, "row");
        Scope scope = RowScope(source(row));
        ParameterExpression partition = Expression.Parameter(
            typeof(IEnumerable<>).MakeGenericType(element),
            "partition"
        );
        List<object> orderBy = [.. ModelNode.OptionalChildren(over, "OrderBy")];
        ParameterExpression window = Expression.Parameter(
            typeof(PureQLWindow<>).MakeGenericType(element),
            "window"
        );
        Expression current = Expression.Property(window, "Row");
        Scope windowed = new(
            this,
            field => Field(source(current), field),
            null,
            new RowSet(
                Expression.Property(window, "Rows"),
                element,
                other => RowScope(source(other)),
                window
            )
        );
        Scope reaching = new(
            this,
            field => Field(source(current), field),
            null,
            null,
            computed(current)
        );
        Expression value = Operator.Of(function.GetType()).Compile(function, windowed);
        LambdaExpression result = Expression.Lambda(
            Tuples.New(
                [
                    current,
                    ways is null
                        ? value
                        : Expression.Condition(
                            Reaching(ways, reaching),
                            value,
                            Expression.Default(value.Type)
                        ),
                ]
            ),
            window
        );
        LambdaExpression partitionBy = Expression.Lambda(
            Tuples.New(
                [
                    .. ModelNode
                        .OptionalChildren(over, "PartitionBy")
                        .Select(scope.Compile),
                ]
            ),
            row
        );
        LambdaExpression peers = Expression.Lambda(
            Tuples.New(
                [
                    .. orderBy.Select(item =>
                        scope.Compile(ModelNode.Child(item, "Expression"))
                    ),
                ]
            ),
            row
        );
        LambdaExpression order = Expression.Lambda(
            typeof(Func<,>).MakeGenericType(partition.Type, partition.Type),
            Ordering.Sorted(
                partition,
                row,
                orderBy.Select(item =>
                    (
                        ModelNode.Child(item, "Expression"),
                        (SortDirection)ModelNode.Child(item, "Direction")
                            == SortDirection.Desc
                    )
                ),
                scope.Compile
            ),
            partition
        );

        return Expression.Call(
            typeof(PureQLWindows)
                .GetMethods()
                .Single(method =>
                    method.Name == nameof(PureQLWindows.Over)
                    && Linq.IsQueryable(method.GetParameters()[0].ParameterType)
                )
                .MakeGenericMethod(
                    element,
                    partitionBy.ReturnType,
                    peers.ReturnType,
                    result.ReturnType
                ),
            rows,
            Expression.Quote(partitionBy),
            Expression.Quote(order),
            Expression.Quote(peers),
            Windows.Frame(over, scope),
            Expression.Quote(result)
        );
    }

    // Whether a row reaches a window function: by one of the ways to it,
    // every step of which leads on, each step read only when those before
    // it did.
    private static Expression Reaching(
        IReadOnlyList<IReadOnlyList<Step>> ways,
        Scope scope
    )
    {
        return ways.Select(way =>
                way.Select(step =>
                        step.When switch
                        {
                            Leads.True => scope.Test(step.Operand),
                            Leads.NotTrue => Expression.Not(scope.Test(step.Operand)),
                            Leads.Null or _ => IsNull(scope.Compile(step.Operand)),
                        }
                    )
                    .Aggregate(Expression.AndAlso)
            )
            .Aggregate(Expression.OrElse);
    }

    private static Expression IsNull(Expression value)
    {
        return Typed.IsNull(Typed.As(value, Typed.OrNull(value.Type)));
    }

    // Groups by keys compared with equal. A group always has a row, so no
    // rows give no groups.
    private Expression Grouped(IReadOnlyList<TypedExpression> groupBy)
    {
        ParameterExpression row = Expression.Parameter(RowType, "row");
        Scope rowScope = RowScope(row);

        Expression groups = Linq.GroupBy(
            AllRows,
            Expression.Lambda(
                Tuples.New(
                    [
                        .. groupBy.Select(key =>
                            Typed.As(
                                rowScope.Compile(key.Expression),
                                ValueTypes.Clr(key.Type)
                            )
                        ),
                    ]
                ),
                row
            )
        );

        ParameterExpression group = Expression.Parameter(
            Linq.ElementType(groups.Type),
            "group"
        );
        Scope scope = new(this, null, group);

        if (_query.Having is not null)
        {
            groups = Linq.Where(
                groups,
                Expression.Lambda(scope.Test(_query.Having), group)
            );
        }

        return Linq.Select(
            Ordered(groups, group, scope),
            Expression.Lambda(Columns(scope), group)
        );
    }

    // Exactly one row, even over no rows: the aggregates over the rows, read
    // from a one-row constant source.
    private Expression Total()
    {
        Scope scope = new(this, null, null);

        return Linq.Select(
            DocumentTree.One,
            Expression.Lambda(Columns(scope), Expression.Parameter(typeof(int), "one"))
        );
    }

    private Expression Columns(Scope scope)
    {
        return Tuples.New(
            [
                .. _query.Select.Select(column =>
                    Typed.As(
                        scope.Compile(column.Expression),
                        ValueTypes.Clr(column.Type)
                    )
                ),
            ]
        );
    }

    // Each key breaks the ties of the previous one (see Ordering).
    private Expression Ordered(Expression rows, ParameterExpression row, Scope scope)
    {
        return _ordered
            ? Ordering.Sorted(
                rows,
                row,
                _query.OrderBy.Select(key =>
                    (_query.Sorted(key), key.Direction == SortDirection.Desc)
                ),
                scope.Compile
            )
            : rows;
    }

    // Keeps, of the rows equal on the distinctBy columns, the first in order.
    private Expression Distinct(Expression rows)
    {
        if (!_distinct)
        {
            return rows;
        }

        ParameterExpression row = Expression.Parameter(
            Linq.ElementType(rows.Type),
            "row"
        );

        return Linq.DistinctBy(
            rows,
            Expression.Lambda(
                Tuples.New(
                    [
                        .. _query
                            .DistinctBy.Distinct(StringComparer.Ordinal)
                            .Select(alias => Tuples.Item(row, Column(alias))),
                    ]
                ),
                row
            )
        );
    }

    // Skips skip rows, or none without skip, then takes at most take rows,
    // or every row that is left without take.
    private Expression Page(Expression rows)
    {
        if (_query.Pagination is null)
        {
            return rows;
        }

        Expression paged = rows;

        if (
            ModelNode.Optional(_query.Pagination, "Skip") is object skip
            && Count(skip) is not ConstantExpression { Value: 0 }
        )
        {
            paged = Linq.Skip(paged, Count(skip));
        }

        return ModelNode.Optional(_query.Pagination, "Take") is object take
            ? Linq.Take(paged, Count(take))
            : paged;
    }

    private Expression Count(object count)
    {
        return count is long number
            ? Expression.Constant((int)Math.Min(number, int.MaxValue))
            : Expression.Convert(
                Expression.Call(
                    typeof(Math).GetMethod(
                        nameof(Math.Min),
                        [typeof(long), typeof(long)]
                    )!,
                    Typed.As(Parameter((IParameter)count), typeof(long)),
                    Expression.Constant((long)int.MaxValue)
                ),
                typeof(int)
            );
    }

    // Groups are unique on their keys, so a distinctBy listing a column of
    // every key keeps every row.
    private bool DistinctByCoversGroupKeys()
    {
        return _query.GroupBy is not null
            && _query.GroupBy.All(key =>
                _query.DistinctBy.Any(alias =>
                    ModelNode.Unwrap(_query.Select[Column(alias)].Expression) is IKey read
                    && read.Key == key.Alias
                )
            );
    }

    private int Column(string alias)
    {
        return _query.Select.Select(column => column.Alias).ToList().IndexOf(alias);
    }

    private int Source(string name)
    {
        for (int i = 0; i < _sources.Count; i++)
        {
            if (_sources[i].Name == name)
            {
                return i;
            }
        }

        throw new InvalidOperationException($"Source '{name}' is not declared.");
    }

    private IEnumerable<int> Sources(object condition)
    {
        return ModelNode
            .Nodes(condition, _ => true)
            .OfType<IField>()
            .Select(field => Source(field.Source))
            .Distinct();
    }

    private IEnumerable<object> Expressions()
    {
        return new object?[] { _query.Where, _query.Having }
            .Concat(_query.Joins.Select(join => join.On))
            .Concat((_query.GroupBy ?? []).Select(key => key.Expression))
            .Concat(_query.Select.Select(column => column.Expression))
            .Concat(_ordered ? _query.OrderBy.Select(_query.Sorted) : [])
            .OfType<object>();
    }

    // Whether evaluating a condition can be an execution error: it holds an
    // operator that is not one of those defined for every value, or one
    // whose zone may move the local date of an instant out of the calendar.
    private bool MayFail(object condition)
    {
        return ModelNode
            .Nodes(condition, _ => true)
            .Any(node =>
                Operator.Name(node.GetType()) is string name
                && (
                    !Unfailing.Contains(name)
                    || (
                        ModelNode.Optional(node, "Zone") is object zone
                        && !KeepsDates(zone)
                    )
                )
            );
    }

    // Whether a zone keeps the local date of every instant within the years
    // 0001-9999, so that reading a part of an instant in it cannot fail: a
    // literal or a parameter that is null or names such a zone, as UTC. A
    // zone computed for a row may be any.
    private bool KeepsDates(object zone)
    {
        static bool keeps(object? name)
        {
            return name is not string text || ZoneClock.KeepsDates(text);
        }

        return zone switch
        {
            ILiteral literal => keeps(Literals.Of(literal)),
            IParameter parameter => keeps(_document.Value(parameter)),
            _ => false,
        };
    }

    private static IEnumerable<object> Conjuncts(object condition)
    {
        object leaf = ModelNode.Unwrap(condition);

        return Operator.Name(leaf.GetType()) == "And"
            ? ModelNode.Children(leaf, "Conditions").SelectMany(Conjuncts)
            : [leaf];
    }
}
