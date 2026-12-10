using System.Collections;
using System.Linq.Expressions;
using Pure.RelationalSchema.Storage.Abstractions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;

// When a provider refuses a query, with NotSupportedException: never, when
// the query is created, when it is enumerated, or when its first value is
// read.
public enum Refusal
{
    Never,
    OnCreation,
    OnEnumeration,
    OnFirstValue,
}

// A LINQ provider over ProvidedTables that records every query it is given
// and answers it with LINQ to Objects over the tables' rows, as a translating
// provider answers it from a database; or refuses it, as a translating
// provider refuses a query it cannot translate; or fails it with any other
// exception, as a database error does. An asynchronous provider creates a
// typed query, CreateQuery<T>, that is also an IAsyncEnumerable<T>, as
// Pure.RelationalSchema.Storage.PostgreSQL.Querying does; an untyped query,
// CreateQuery, is still read only synchronously. It records how each query
// is read: the element type and token of every asynchronous enumeration and
// the number of synchronous ones.
internal sealed class RecordingProvider(
    Refusal refusal = Refusal.Never,
    Exception? failure = null,
    bool asynchronous = false
) : IQueryProvider
{
    private readonly Refusal _refusal = refusal;

    private readonly Exception? _failure = failure;

    private readonly bool _asynchronous = asynchronous;

    public List<Expression> Queries { get; } = [];

    // The element type of every query read asynchronously.
    public List<Type> AsynchronousElementTypes { get; } = [];

    // The token of every asynchronous enumeration of a query.
    public List<CancellationToken> Tokens { get; } = [];

    public int SynchronousReads { get; private set; }

    public IQueryable CreateQuery(Expression expression)
    {
        Record(expression, Refusal.OnCreation);
        return new Query<object>(this, expression);
    }

    public IQueryable<TElement> CreateQuery<TElement>(Expression expression)
    {
        Record(expression, Refusal.OnCreation);
        return _asynchronous
            ? new AsynchronousQuery<TElement>(this, expression)
            : new Query<TElement>(this, expression);
    }

    public object? Execute(Expression expression)
    {
        Record(expression, Refusal.OnCreation);
        return Run(expression);
    }

    public TResult Execute<TResult>(Expression expression)
    {
        return (TResult)Execute(expression)!;
    }

    private void Record(Expression expression, Refusal stage)
    {
        Queries.Add(expression);
        Refuse(stage);
    }

    private void Refuse(Refusal stage)
    {
        if (_refusal == stage)
        {
            throw new NotSupportedException($"The query is refused {stage}.");
        }
    }

    private object? Run(Expression expression)
    {
        Refuse(Refusal.OnEnumeration);

        if (_failure is not null)
        {
            throw _failure;
        }

        object? result = Expression
            .Lambda(new InMemory().Visit(expression))
            .Compile()
            .DynamicInvoke();

        return _refusal == Refusal.OnFirstValue && result is IEnumerable values
            ? Refused(values)
            : result;
    }

    // The values, refused before the first is read.
    private static IEnumerable Refused(IEnumerable values)
    {
        foreach (object? value in values)
        {
            throw new NotSupportedException(
                $"The query is refused {Refusal.OnFirstValue}."
            );
        }

        yield break;
    }

    // A provided table is its rows, as LINQ to Objects queries them, and a
    // decimal +, -, * and / is computed as the specification defines it
    // (PureQLMath), as a store with exact decimals computes it, rather than
    // with System.Decimal's rounding to 29 digits.
    private sealed class InMemory : ExpressionVisitor
    {
        protected override Expression VisitConstant(ConstantExpression node)
        {
            return node.Value is ProvidedTable table
                ? Expression.Constant(table.Rows.AsQueryable(), typeof(IQueryable<IRow>))
                : node;
        }

        protected override Expression VisitBinary(BinaryExpression node)
        {
            Expression left = Visit(node.Left);
            Expression right = Visit(node.Right);
            string? name =
                (Nullable.GetUnderlyingType(left.Type) ?? left.Type) != typeof(decimal)
                    ? null
                : node.NodeType == ExpressionType.Add ? nameof(PureQLMath.Add)
                : node.NodeType == ExpressionType.Subtract ? nameof(PureQLMath.Subtract)
                : node.NodeType == ExpressionType.Multiply ? nameof(PureQLMath.Multiply)
                : node.NodeType == ExpressionType.Divide ? nameof(PureQLMath.Divide)
                : null;

            return name is null
                ? node.Update(left, node.Conversion, right)
                : Expression.MakeBinary(
                    node.NodeType,
                    left,
                    right,
                    node.IsLiftedToNull,
                    typeof(PureQLMath).GetMethod(name, [typeof(decimal), typeof(decimal)])
                );
        }
    }

    private sealed class Query<T>(RecordingProvider provider, Expression expression)
        : IQueryable<T>
    {
        private readonly RecordingProvider _provider = provider;

        public Type ElementType => typeof(T);

        public Expression Expression { get; } = expression;

        public IQueryProvider Provider => _provider;

        public IEnumerator<T> GetEnumerator()
        {
            _provider.SynchronousReads++;
            return ((IEnumerable)_provider.Run(Expression)!).Cast<T>().GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }

    // A query read synchronously or asynchronously: asynchronously, it is run
    // (and refused at OnEnumeration) when it is enumerated, its values are
    // read one at a time after a yield, and the token is checked before each.
    private sealed class AsynchronousQuery<T>(
        RecordingProvider provider,
        Expression expression
    ) : IQueryable<T>, IAsyncEnumerable<T>
    {
        private readonly Query<T> _query = new(provider, expression);

        private readonly RecordingProvider _provider = provider;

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
            _provider.AsynchronousElementTypes.Add(typeof(T));
            _provider.Tokens.Add(cancellationToken);
            return Values(
                ((IEnumerable)_provider.Run(Expression)!).Cast<T>(),
                cancellationToken
            );
        }

        private static async IAsyncEnumerator<T> Values(
            IEnumerable<T> values,
            CancellationToken cancellationToken
        )
        {
            foreach (T value in values)
            {
                await Task.Yield();
                cancellationToken.ThrowIfCancellationRequested();
                yield return value;
            }
        }
    }
}
