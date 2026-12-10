using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.RowExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Api;

// How a projection is read asynchronously (issue #300). When the typed query
// the provider creates, CreateQuery<T> of the query's element type (a value
// tuple), is an IAsyncEnumerable<T>, the projection reads it asynchronously,
// with the caller's token, and never synchronously; the untyped CreateQuery
// of the fake provider is synchronous only, as the PostgreSQL provider's is.
// A refusal before the first value still runs the tree in memory, and the
// rows are those of a synchronous run. A filtered table read on its own is
// read the same way.
public sealed class AsyncExecutionTests
{
    private static readonly InlineTable Items = new(
        "t",
        "items",
        ("id", new LongColumnType()),
        ("name", new StringColumnType())
    );

    private static readonly string[][] ItemRows =
    [
        ["1", "pen"],
        ["2", "ink"],
        ["3", "pad"],
    ];

    // from t.items where id > 1 select name
    private static readonly PureQLQuery NamesAboveOne =
        new MainPlainQueryWithoutPagination(
            from: new FromEntity("t.items", "i"),
            where: new GreaterThanDecimalRow(
                new FieldInteger("i", "id"),
                new LiteralInteger(1)
            ),
            select: [new SelectItemProjection("name", new FieldString("i", "name"))]
        );

    [Fact]
    public async Task QueryOfAnAsynchronousProviderIsReadAsynchronouslyWithTheToken()
    {
        RecordingProvider provider = new(asynchronous: true);
        IStoredSchemaDataSet schema = ProvidedTable.Schema(
            Items.With(ItemRows),
            provider
        );
        ProvidedTable table = (ProvidedTable)schema.Values.Single();
        PureQLProjection projection = new([schema], NamesAboveOne);
        using CancellationTokenSource cancellation = new();

        IReadOnlyList<IRow> rows = await Read(projection, cancellation.Token);

        Assert.Equal(["ink", "pad"], ResultColumn.Texts(rows, "name"));
        Assert.Equal(QueryExecution.Translated, projection.Execution);
        Assert.Null(projection.FallbackReason);
        _ = Assert.Single(provider.Queries);
        Assert.Equal(cancellation.Token, Assert.Single(provider.Tokens));
        Assert.True(Assert.Single(provider.AsynchronousElementTypes).IsValueType);
        Assert.Equal(0, provider.SynchronousReads);
        Assert.Equal(0, table.Reads);
    }

    [Fact]
    public async Task TokenCanceledWhileTheQueryIsReadStopsTheRead()
    {
        RecordingProvider provider = new(asynchronous: true);
        PureQLProjection projection = new(
            [ProvidedTable.Schema(Items.With(ItemRows), provider)],
            NamesAboveOne
        );
        using CancellationTokenSource cancellation = new();
        IAsyncEnumerator<IRow> rows = projection.GetAsyncEnumerator(cancellation.Token);

        Assert.True(await rows.MoveNextAsync());
        await cancellation.CancelAsync();

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await rows.MoveNextAsync()
        );
        await rows.DisposeAsync();
        Assert.Equal(0, provider.SynchronousReads);
    }

    [Fact]
    public async Task QueryOfASynchronousProviderIsReadAsBefore()
    {
        RecordingProvider provider = new();
        PureQLProjection projection = new(
            [ProvidedTable.Schema(Items.With(ItemRows), provider)],
            NamesAboveOne
        );

        IReadOnlyList<IRow> rows = await Read(projection, CancellationToken.None);

        Assert.Equal(["ink", "pad"], ResultColumn.Texts(rows, "name"));
        Assert.Equal(QueryExecution.Translated, projection.Execution);
        Assert.Equal(1, provider.SynchronousReads);
        Assert.Empty(provider.Tokens);
    }

    [Theory]
    [InlineData(Refusal.OnCreation)]
    [InlineData(Refusal.OnEnumeration)]
    [InlineData(Refusal.OnFirstValue)]
    public async Task QueryTheAsynchronousProviderRefusesRunsInMemory(Refusal refusal)
    {
        RecordingProvider provider = new(refusal, asynchronous: true);
        IStoredSchemaDataSet schema = ProvidedTable.Schema(
            Items.With(ItemRows),
            provider
        );
        ProvidedTable table = (ProvidedTable)schema.Values.Single();
        PureQLProjection projection = new([schema], NamesAboveOne);

        IReadOnlyList<IRow> rows = await Read(projection, CancellationToken.None);

        Assert.Equal(["ink", "pad"], ResultColumn.Texts(rows, "name"));
        Assert.Equal(QueryExecution.InMemory, projection.Execution);
        Assert.Contains(
            refusal.ToString(),
            projection.FallbackReason!.Message,
            StringComparison.Ordinal
        );
        _ = Assert.Single(provider.Queries);
        Assert.Equal(0, provider.SynchronousReads);
        Assert.Equal(1, table.Reads);
    }

    [Fact]
    public async Task AsynchronousProviderFailureThatIsNotARefusalFailsTheQuery()
    {
        RecordingProvider provider = new(
            failure: new InvalidOperationException("down"),
            asynchronous: true
        );
        IStoredSchemaDataSet schema = ProvidedTable.Schema(
            Items.With(ItemRows),
            provider
        );
        ProvidedTable table = (ProvidedTable)schema.Values.Single();
        PureQLProjection projection = new([schema], NamesAboveOne);

        InvalidOperationException failure =
            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await Read(projection, CancellationToken.None)
            );

        Assert.Equal("down", failure.Message);
        Assert.Equal(QueryExecution.NotRun, projection.Execution);
        Assert.Equal(0, table.Reads);
    }

    [Fact]
    public async Task TablesHeldInMemoryAreReadAsynchronouslyInMemory()
    {
        PureQLProjection projection = new([Items.With(ItemRows)], NamesAboveOne);

        IReadOnlyList<IRow> rows = await Read(projection, CancellationToken.None);

        Assert.Equal(["ink", "pad"], ResultColumn.Texts(rows, "name"));
        Assert.Equal(QueryExecution.InMemory, projection.Execution);
        Assert.Null(projection.FallbackReason);
    }

    [Fact]
    public async Task FilteredTableOfAnAsynchronousProviderIsReadAsynchronously()
    {
        RecordingProvider provider = new(asynchronous: true);
        IStoredSchemaDataSet schema = ProvidedTable.Schema(Staff.Schema(), provider);
        IStoredTableDataSet people = Staff.Filtered(schema, ("people", Staff.RedTeam))[
            Staff.Table(schema, "people")
        ];
        using CancellationTokenSource cancellation = new();
        List<IRow> rows = [];

        await foreach (IRow row in people.WithCancellation(cancellation.Token))
        {
            rows.Add(row);
        }

        IReadOnlyList<string> lines = Staff.Lines(people.TableSchema, rows);

        Assert.Equal(["1|Ann|red|True", "4|Dee|red|False"], lines);
        Assert.Equal(cancellation.Token, Assert.Single(provider.Tokens));
        Assert.Equal(typeof(IRow), Assert.Single(provider.AsynchronousElementTypes));
        Assert.Equal(0, provider.SynchronousReads);
        Assert.Equal(Staff.Lines(people), lines);
        Assert.All(schema.Values, table => Assert.Equal(0, ((ProvidedTable)table).Reads));
    }

    private static async Task<IReadOnlyList<IRow>> Read(
        IAsyncEnumerable<IRow> rows,
        CancellationToken cancellationToken
    )
    {
        List<IRow> read = [];

        await foreach (IRow row in rows.WithCancellation(cancellationToken))
        {
            read.Add(row);
        }

        return read;
    }
}
