using System.Collections;
using System.Linq.Expressions;
using Pure.RelationalSchema.Storage.Abstractions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;

// A LINQ provider over ApiScriptedTables whose behaviour a test changes
// between runs and that fails in the middle of a result. It answers a query
// with LINQ to Objects over the tables' rows, as a translating provider
// answers it from a database. While OnCreation is set, creating a query
// throws it; while Failure is set, the read of the value after FailureAfter
// values throws it. It counts the readers of values it opened and the ones
// that were disposed, so a test sees a reader that was left open. An
// asynchronous provider creates a typed query that is also an
// IAsyncEnumerable<T>, read one value at a time after a yield, the token
// checked before each value.
internal sealed class ApiScriptedProvider(bool asynchronous = false) : IQueryProvider
{
    private readonly bool _asynchronous = asynchronous;

    public Exception? OnCreation { get; set; }

    public Exception? Failure { get; set; }

    public int FailureAfter { get; set; }

    public List<Expression> Queries { get; } = [];

    public List<CancellationToken> Tokens { get; } = [];

    public int Opened { get; private set; }

    public int Closed { get; private set; }

    public int SynchronousReads { get; private set; }

    public IQueryable CreateQuery(Expression expression)
    {
        Record(expression);
        return new Query<object>(this, expression);
    }

    public IQueryable<TElement> CreateQuery<TElement>(Expression expression)
    {
        Record(expression);
        return _asynchronous
            ? new AsynchronousQuery<TElement>(this, expression)
            : new Query<TElement>(this, expression);
    }

    public object? Execute(Expression expression)
    {
        Record(expression);
        return Run(expression);
    }

    public TResult Execute<TResult>(Expression expression)
    {
        return (TResult)Execute(expression)!;
    }

    private void Record(Expression expression)
    {
        Queries.Add(expression);

        if (OnCreation is not null)
        {
            throw OnCreation;
        }
    }

    private static object? Run(Expression expression)
    {
        return Expression
            .Lambda(new InMemory().Visit(expression))
            .Compile()
            .DynamicInvoke();
    }

    private Reader<T> Read<T>(Expression expression)
    {
        Opened++;
        return new Reader<T>(this, ((IEnumerable)Run(expression)!).Cast<T>());
    }

    private sealed class InMemory : ExpressionVisitor
    {
        protected override Expression VisitConstant(ConstantExpression node)
        {
            return node.Value is ApiScriptedTable table
                ? Expression.Constant(table.Rows.AsQueryable(), typeof(IQueryable<IRow>))
                : node;
        }
    }

    private sealed class Reader<T>(ApiScriptedProvider provider, IEnumerable<T> values)
        : IEnumerator<T>
    {
        private readonly ApiScriptedProvider _provider = provider;

        private readonly IEnumerator<T> _values = values.GetEnumerator();

        private int _read;

        private bool _closed;

        public T Current => _values.Current;

        object? IEnumerator.Current => Current;

        public bool MoveNext()
        {
            if (_provider.Failure is not null && _read == _provider.FailureAfter)
            {
                throw _provider.Failure;
            }

            _read++;
            return _values.MoveNext();
        }

        public void Reset()
        {
            throw new NotSupportedException();
        }

        public void Dispose()
        {
            if (!_closed)
            {
                _closed = true;
                _provider.Closed++;
            }

            _values.Dispose();
        }
    }

    private sealed class AsynchronousReader<T>(
        Reader<T> reader,
        CancellationToken cancellationToken
    ) : IAsyncEnumerator<T>
    {
        private readonly Reader<T> _reader = reader;

        private readonly CancellationToken _cancellationToken = cancellationToken;

        public T Current => _reader.Current;

        public async ValueTask<bool> MoveNextAsync()
        {
            await Task.Yield();
            _cancellationToken.ThrowIfCancellationRequested();
            return _reader.MoveNext();
        }

        public ValueTask DisposeAsync()
        {
            _reader.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class Query<T>(ApiScriptedProvider provider, Expression expression)
        : IQueryable<T>
    {
        private readonly ApiScriptedProvider _provider = provider;

        public Type ElementType => typeof(T);

        public Expression Expression { get; } = expression;

        public IQueryProvider Provider => _provider;

        public IEnumerator<T> GetEnumerator()
        {
            _provider.SynchronousReads++;
            return _provider.Read<T>(Expression);
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }

    private sealed class AsynchronousQuery<T>(
        ApiScriptedProvider provider,
        Expression expression
    ) : IQueryable<T>, IAsyncEnumerable<T>
    {
        private readonly Query<T> _query = new(provider, expression);

        private readonly ApiScriptedProvider _provider = provider;

        public Type ElementType => typeof(T);

        public Expression Expression => _query.Expression;

        public IQueryProvider Provider => _provider;

        public IEnumerator<T> GetEnumerator()
        {
            return _query.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }

        public IAsyncEnumerator<T> GetAsyncEnumerator(
            CancellationToken cancellationToken = default
        )
        {
            _provider.Tokens.Add(cancellationToken);
            return new AsynchronousReader<T>(
                _provider.Read<T>(Expression),
                cancellationToken
            );
        }
    }
}
