using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Api;

// The projection as an IAsyncEnumerable<IRow>: a token cancelled before the
// start or while the rows are read stops the read (the token is checked
// before each value), disposal releases the provider's reader, every
// enumeration runs the query again, and an exception of the provider after
// its first value is not a refusal: it fails the enumeration.
public sealed class AsyncExecutionEdgeTests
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

    private static readonly PureQLQuery Names = new MainPlainQueryWithoutPagination(
        from: new FromEntity("t.items", "i"),
        select: [new SelectItemProjection("name", new FieldString("i", "name"))]
    );

    // "the token checked before each value" when the tables are in memory.
    [Fact]
    public async Task TokenCancelledBeforeTheStartStopsAnInMemoryRead()
    {
        PureQLProjection projection = new([Items.With(ItemRows)], Names);
        using CancellationTokenSource source = new();
        await source.CancelAsync();

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (IRow row in projection.WithCancellation(source.Token))
            {
                _ = row;
            }
        });
    }

    [Fact]
    public async Task TokenCancelledAfterTheFirstRowStopsAnInMemoryRead()
    {
        PureQLProjection projection = new([Items.With(ItemRows)], Names);
        using CancellationTokenSource source = new();
        List<IRow> rows = [];

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (IRow row in projection.WithCancellation(source.Token))
            {
                rows.Add(row);
                await source.CancelAsync();
            }
        });

        _ = Assert.Single(rows);
    }

    [Fact]
    public async Task TokenCancelledBeforeTheStartStopsAProviderRead()
    {
        ApiScriptedProvider provider = new(asynchronous: true);
        PureQLProjection projection = new(
            [ApiScriptedTable.Schema(Items.With(ItemRows), provider)],
            Names
        );
        using CancellationTokenSource source = new();
        await source.CancelAsync();

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (IRow row in projection.WithCancellation(source.Token))
            {
                _ = row;
            }
        });

        Assert.Equal(provider.Opened, provider.Closed);
        Assert.Equal(0, provider.SynchronousReads);
    }

    // A cancellation is not a refusal: the query is not run again in memory.
    [Fact]
    public async Task CancellationOfAProviderReadDoesNotFallBackToMemory()
    {
        ApiScriptedProvider provider = new(asynchronous: true);
        IStoredSchemaDataSet schema = ApiScriptedTable.Schema(
            Items.With(ItemRows),
            provider
        );
        PureQLProjection projection = new([schema], Names);
        using CancellationTokenSource source = new();
        await source.CancelAsync();

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (IRow row in projection.WithCancellation(source.Token))
            {
                _ = row;
            }
        });

        Assert.Null(projection.FallbackReason);
        Assert.Equal(0, ((ApiScriptedTable)schema.Values.Single()).Reads);
    }

    [Fact]
    public async Task TokenGivenToWithCancellationReachesTheProvider()
    {
        ApiScriptedProvider provider = new(asynchronous: true);
        PureQLProjection projection = new(
            [ApiScriptedTable.Schema(Items.With(ItemRows), provider)],
            Names
        );
        using CancellationTokenSource source = new();

        await foreach (IRow row in projection.WithCancellation(source.Token))
        {
            _ = row;
        }

        Assert.Equal(source.Token, Assert.Single(provider.Tokens));
    }

    // "IAsyncEnumerator disposal": a reader left open by a consumer that stops.
    [Fact]
    public async Task DisposalMidStreamClosesTheProvidersReader()
    {
        ApiScriptedProvider provider = new(asynchronous: true);
        PureQLProjection projection = new(
            [ApiScriptedTable.Schema(Items.With(ItemRows), provider)],
            Names
        );

        await foreach (IRow row in projection)
        {
            _ = row;
            break;
        }

        Assert.Equal(1, provider.Opened);
        Assert.Equal(1, provider.Closed);
    }

    [Fact]
    public async Task EnumeratorDisposedWithoutMovingClosesTheProvidersReader()
    {
        ApiScriptedProvider provider = new(asynchronous: true);
        PureQLProjection projection = new(
            [ApiScriptedTable.Schema(Items.With(ItemRows), provider)],
            Names
        );

        IAsyncEnumerator<IRow> rows = projection.GetAsyncEnumerator();
        await rows.DisposeAsync();

        Assert.Equal(provider.Opened, provider.Closed);
    }

    [Fact]
    public async Task EnumeratorCanBeDisposedTwice()
    {
        PureQLProjection projection = new([Items.With(ItemRows)], Names);

        IAsyncEnumerator<IRow> rows = projection.GetAsyncEnumerator();
        _ = await rows.MoveNextAsync();
        await rows.DisposeAsync();
        await rows.DisposeAsync();

        Assert.True(true);
    }

    [Fact]
    public async Task EveryAsynchronousEnumerationRunsTheQueryAgain()
    {
        ApiScriptedProvider provider = new(asynchronous: true);
        PureQLProjection projection = new(
            [ApiScriptedTable.Schema(Items.With(ItemRows), provider)],
            Names
        );

        IReadOnlyList<IRow> first = await Collect(projection);
        IReadOnlyList<IRow> second = await Collect(projection);

        Assert.Equal(["pen", "ink", "pad"], ResultColumn.Texts(first, "name"));
        Assert.Equal(["pen", "ink", "pad"], ResultColumn.Texts(second, "name"));
        Assert.Equal(2, provider.Queries.Count);
        Assert.Equal(2, provider.Tokens.Count);
    }

    [Fact]
    public async Task ConcurrentAsynchronousEnumerationsEachGiveAllRows()
    {
        ApiScriptedProvider provider = new(asynchronous: true);
        PureQLProjection projection = new(
            [ApiScriptedTable.Schema(Items.With(ItemRows), provider)],
            Names
        );

        IReadOnlyList<IRow>[] runs = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => Collect(projection))
        );

        Assert.All(
            runs,
            rows => Assert.Equal(["pen", "ink", "pad"], ResultColumn.Texts(rows, "name"))
        );
        Assert.Equal(8, provider.Opened);
        Assert.Equal(8, provider.Closed);
    }

    [Fact]
    public async Task InterleavedAsynchronousEnumeratorsAreIndependent()
    {
        PureQLProjection projection = new([Items.With(ItemRows)], Names);
        IAsyncEnumerator<IRow> a = projection.GetAsyncEnumerator();
        IAsyncEnumerator<IRow> b = projection.GetAsyncEnumerator();

        Assert.True(await a.MoveNextAsync());
        Assert.True(await a.MoveNextAsync());
        Assert.True(await b.MoveNextAsync());
        Assert.Equal("ink", ResultColumn.Texts([a.Current], "name").Single());
        Assert.Equal("pen", ResultColumn.Texts([b.Current], "name").Single());

        await a.DisposeAsync();
        await b.DisposeAsync();
    }

    // A refusal is only before the first value: after it, any exception of
    // the provider fails the enumeration, and the rows are not read twice.
    [Fact]
    public async Task ProviderFailingAfterItsFirstValueFailsTheAsynchronousRead()
    {
        InvalidOperationException failure = new("lost");
        ApiScriptedProvider provider = new(asynchronous: true)
        {
            Failure = failure,
            FailureAfter = 1,
        };
        IStoredSchemaDataSet schema = ApiScriptedTable.Schema(
            Items.With(ItemRows),
            provider
        );
        PureQLProjection projection = new([schema], Names);
        List<IRow> rows = [];

        InvalidOperationException thrown =
            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                await foreach (IRow row in projection)
                {
                    rows.Add(row);
                }
            });

        Assert.Same(failure, thrown);
        _ = Assert.Single(rows);
        Assert.Equal(provider.Opened, provider.Closed);
        Assert.Equal(0, ((ApiScriptedTable)schema.Values.Single()).Reads);
    }

    // Refused while its first value is read: that is still "before the first
    // value", so the query runs in memory.
    [Fact]
    public async Task ProviderRefusingTheFirstValueOfAnAsynchronousReadFallsBack()
    {
        ApiScriptedProvider provider = new(asynchronous: true)
        {
            Failure = new NotSupportedException("no"),
            FailureAfter = 0,
        };
        IStoredSchemaDataSet schema = ApiScriptedTable.Schema(
            Items.With(ItemRows),
            provider
        );
        PureQLProjection projection = new([schema], Names);

        IReadOnlyList<IRow> rows = await Collect(projection);

        Assert.Equal(["pen", "ink", "pad"], ResultColumn.Texts(rows, "name"));
        Assert.Equal(QueryExecution.InMemory, projection.Execution);
        Assert.Equal("no", projection.FallbackReason!.Message);
    }

    // A provider whose typed query is not an IAsyncEnumerable is read
    // synchronously and gives the same rows.
    [Fact]
    public async Task ProviderWhoseQueryIsNotAsynchronousIsReadSynchronously()
    {
        ApiScriptedProvider provider = new();
        PureQLProjection projection = new(
            [ApiScriptedTable.Schema(Items.With(ItemRows), provider)],
            Names
        );

        IReadOnlyList<IRow> rows = await Collect(projection);

        Assert.Equal(["pen", "ink", "pad"], ResultColumn.Texts(rows, "name"));
        Assert.Equal(1, provider.SynchronousReads);
        Assert.Equal(QueryExecution.Translated, projection.Execution);
    }

    [Fact]
    public async Task CancelledTokenStopsASynchronousProviderReadToo()
    {
        ApiScriptedProvider provider = new();
        PureQLProjection projection = new(
            [ApiScriptedTable.Schema(Items.With(ItemRows), provider)],
            Names
        );
        using CancellationTokenSource source = new();
        await source.CancelAsync();

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (IRow row in projection.WithCancellation(source.Token))
            {
                _ = row;
            }
        });
    }

    private static async Task<IReadOnlyList<IRow>> Collect(PureQLProjection projection)
    {
        List<IRow> rows = [];

        await foreach (IRow row in projection)
        {
            rows.Add(row);
        }

        return rows;
    }
}
