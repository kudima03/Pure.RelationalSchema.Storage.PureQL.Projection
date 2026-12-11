using System.Collections;
using System.Linq.Expressions;
using System.Reflection;
using Pure.RelationalSchema.Storage.Abstractions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection;

// Runs a projection's tree, Select(query, row => new ResultRow(...)). The
// query, everything below the result rows, goes to the provider of the
// stored tables it reads, which runs it as it can (as one SQL statement over
// one database), and every value it returns becomes a result row here. The
// provider of a table held in memory (LINQ to Objects' EnumerableQuery) is
// never asked: the tree runs in memory (LocalProvider), as it does when the
// provider cannot run the query, which it says with NotSupportedException
// before it returns a row. Which happened is kept for the projection to
// report. A run that reads a parameter bound to date math reads the clock
// once, when it starts, and runs the tree with those parameters bound at
// that instant. An asynchronous run asks the provider for the query typed,
// CreateQuery<T> of the query's element type (a value tuple, which an
// IAsyncEnumerable<object> never is), and reads its values asynchronously
// when that query is an IAsyncEnumerable<T>; otherwise, and in memory, it
// reads them as a synchronous run does.
internal sealed class Execution
{
    private readonly TimeProvider _clock;

    private readonly IQueryProvider? _provider;

    private readonly bool _relative;

    private readonly Lazy<Func<object?, IRow>> _row;

    private readonly Lazy<AsyncValues> _values;

    public Execution(Expression tree, TimeProvider clock)
    {
        if (
            tree is not MethodCallExpression call
            || !Linq.Is(call, nameof(Queryable.Select))
            || Linq.Lambda(call.Arguments[1]) is not { Body: NewExpression created } map
            || created.Constructor != ResultRow.Constructor
        )
        {
            throw new InvalidOperationException(
                "A projection's tree ends in the Select that builds its result rows."
            );
        }

        Tree = tree;
        _clock = clock;
        _relative = Relatives.In(tree);
        _provider = Roots
            .In(call.Arguments[0])
            .Select(table => table.Provider)
            .FirstOrDefault(provider => provider is not EnumerableQuery);
        _row = new Lazy<Func<object?, IRow>>(() => Row(map));
        _values = new Lazy<AsyncValues>(() => Values(map.Parameters[0].Type));
    }

    public Expression Tree { get; }

    public QueryExecution Path { get; private set; }

    public NotSupportedException? FallbackReason { get; private set; }

    public IEnumerator<IRow> Rows()
    {
        Expression tree = Bound();

        if (_provider is not null)
        {
            try
            {
                IEnumerator<IRow> rows = Translated(
                    _provider,
                    ((MethodCallExpression)tree).Arguments[0]
                );
                Path = QueryExecution.Translated;
                FallbackReason = null;
                return rows;
            }
            catch (NotSupportedException exception)
            {
                FallbackReason = exception;
            }
        }

        Path = QueryExecution.InMemory;
        return LocalProvider.Run<IRow>(tree).GetEnumerator();
    }

    // The rows of a run read asynchronously: as Rows, the first value read
    // before the run is said to be translated, and a NotSupportedException
    // until then a fallback to memory, which runs synchronously.
    public async IAsyncEnumerator<IRow> RowsAsync(CancellationToken cancellationToken)
    {
        Expression tree = Bound();
        IAsyncEnumerator<object?>? values = null;
        bool any = false;

        if (_provider is not null)
        {
            try
            {
                values = _values.Value(
                    _provider,
                    ((MethodCallExpression)tree).Arguments[0],
                    cancellationToken
                );
                any = await values.MoveNextAsync();
                Path = QueryExecution.Translated;
                FallbackReason = null;
            }
            catch (NotSupportedException exception)
            {
                FallbackReason = exception;
                await Disposed(values);
                values = null;
            }
            catch
            {
                await Disposed(values);
                throw;
            }
        }

        if (values is null)
        {
            Path = QueryExecution.InMemory;

            foreach (IRow row in LocalProvider.Run<IRow>(tree))
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return row;
            }

            yield break;
        }

        await using (values)
        {
            while (any)
            {
                yield return _row.Value(values.Current);
                any = await values.MoveNextAsync();
            }
        }
    }

    // The tree of a run, its date math bound at the instant the run starts.
    private Expression Bound()
    {
        return _relative ? Relatives.At(Tree, _clock.GetUtcNow().UtcDateTime) : Tree;
    }

    private static async ValueTask Disposed(IAsyncEnumerator<object?>? values)
    {
        if (values is not null)
        {
            await values.DisposeAsync();
        }
    }

    // The query's values as the provider returns them, the first read now:
    // a provider that refuses a query does so when the query is created,
    // enumerated or first read, never after a value.
    private IEnumerator<IRow> Translated(IQueryProvider provider, Expression query)
    {
        IEnumerator values = provider.CreateQuery(query).GetEnumerator();

        try
        {
            return new MappedRows(values, values.MoveNext(), _row.Value);
        }
        catch
        {
            (values as IDisposable)?.Dispose();
            throw;
        }
    }

    // The result row of a value of the query, boxed as the provider returns it.
    private static Func<object?, IRow> Row(LambdaExpression map)
    {
        ParameterExpression value = Expression.Parameter(typeof(object), "value");

        return Expression
            .Lambda<Func<object?, IRow>>(
                Expression.Invoke(
                    map,
                    Expression.Convert(value, map.Parameters[0].Type)
                ),
                value
            )
            .Compile();
    }

    // The result rows of the values a provider returns, the first of which
    // is read already. It is no iterator: one disposed before its first row
    // is asked for runs none of its code, and the values would stay open.
    private sealed class MappedRows(
        IEnumerator values,
        bool any,
        Func<object?, IRow> row
    ) : IEnumerator<IRow>
    {
        private bool _any = any;

        private bool _started;

        private bool _disposed;

        public IRow Current
        {
            get => field ?? throw new InvalidOperationException("No row is read.");
            private set;
        }

        object IEnumerator.Current => Current;

        public bool MoveNext()
        {
            try
            {
                _any = _any && !_disposed && (!_started || values.MoveNext());
                _started = true;

                if (_any)
                {
                    Current = row(values.Current);
                    return true;
                }
            }
            catch
            {
                Dispose();
                throw;
            }

            Dispose();
            return false;
        }

        public void Reset()
        {
            throw new NotSupportedException();
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                (values as IDisposable)?.Dispose();
            }
        }
    }

    // The values of a query a provider runs, boxed.
    private delegate IAsyncEnumerator<object?> AsyncValues(
        IQueryProvider provider,
        Expression query,
        CancellationToken cancellationToken
    );

    // The asynchronous read of a query whose values are of the given type,
    // made once per projection, when it is first read asynchronously.
    private static AsyncValues Values(Type values)
    {
        return typeof(Execution)
            .GetMethod(nameof(Boxed), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(values)
            .CreateDelegate<AsyncValues>();
    }

    // The values of a query the provider creates typed, each boxed: read
    // asynchronously, with the token, when the query is an
    // IAsyncEnumerable<T>, else synchronously, the token checked before each
    // value. The query is created and enumerated when the first value is
    // read.
    private static async IAsyncEnumerator<object?> Boxed<T>(
        IQueryProvider provider,
        Expression query,
        CancellationToken cancellationToken
    )
    {
        IQueryable<T> values = provider.CreateQuery<T>(query);

        if (values is IAsyncEnumerable<T> asynchronous)
        {
            await foreach (T value in asynchronous.WithCancellation(cancellationToken))
            {
                yield return value;
            }

            yield break;
        }

        foreach (T value in values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return value;
        }
    }

    // Whether a tree has query parameters bound to date math, and the tree
    // with its parameters bound again at an instant (a parameter not bound to
    // date math is itself at any instant).
    private sealed class Relatives(DateTime? now) : ExpressionVisitor
    {
        private bool _any;

        public static bool In(Expression tree)
        {
            Relatives relatives = new(null);
            _ = relatives.Visit(tree);
            return relatives._any;
        }

        public static Expression At(Expression tree, DateTime now)
        {
            return new Relatives(now).Visit(tree);
        }

        protected override Expression VisitConstant(ConstantExpression node)
        {
            if (node.Value is not IRelativeParameter parameter)
            {
                return node;
            }

            _any |= parameter.Relative;
            return now is DateTime instant
                ? Expression.Constant(parameter.At(instant), node.Type)
                : node;
        }
    }

    // The stored tables a query reads, in the order it reads them.
    private sealed class Roots : ExpressionVisitor
    {
        private readonly List<IStoredTableDataSet> _tables = [];

        private Roots() { }

        public static IReadOnlyList<IStoredTableDataSet> In(Expression query)
        {
            Roots roots = new();
            _ = roots.Visit(query);
            return roots._tables;
        }

        protected override Expression VisitConstant(ConstantExpression node)
        {
            if (node.Value is IStoredTableDataSet table)
            {
                _tables.Add(table);
            }

            return node;
        }
    }
}
