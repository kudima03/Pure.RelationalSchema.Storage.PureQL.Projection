using System.Collections;
using System.Linq.Expressions;
using Pure.RelationalSchema.Abstractions.Table;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.Samples.SchemaDataSets;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;

// A stored table an ApiScriptedProvider reads: a query over it is answered
// by the provider, and enumerating the table itself (a read of the whole
// table) is counted.
internal sealed class ApiScriptedTable(
    IStoredTableDataSet table,
    ApiScriptedProvider provider
) : IStoredTableDataSet
{
    private readonly IStoredTableDataSet _table = table;

    private readonly ApiScriptedProvider _provider = provider;

    public int Reads { get; private set; }

    public IEnumerable<IRow> Rows => _table.AsEnumerable();

    public ITable TableSchema => _table.TableSchema;

    public Type ElementType => typeof(IRow);

    public Expression Expression => Expression.Constant(this, typeof(IQueryable<IRow>));

    public IQueryProvider Provider => _provider;

    // Every table of a schema dataset, read through the provider.
    public static IStoredSchemaDataSet Schema(
        IStoredSchemaDataSet dataset,
        ApiScriptedProvider provider
    )
    {
        return new StoredSchemaDataSet(
            dataset.Schema,
            [.. dataset.Values.Select(table => new ApiScriptedTable(table, provider))]
        );
    }

    public IEnumerator<IRow> GetEnumerator()
    {
        Reads++;
        return _table.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    public IAsyncEnumerator<IRow> GetAsyncEnumerator(
        CancellationToken cancellationToken = default
    )
    {
        Reads++;
        return _table.GetAsyncEnumerator(cancellationToken);
    }
}
