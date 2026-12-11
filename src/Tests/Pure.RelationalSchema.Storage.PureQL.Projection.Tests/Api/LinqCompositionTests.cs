using System.Linq.Expressions;
using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using Pure.RelationalSchema.Storage.Samples.SchemaDataSets;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Api;

// A projection is an IQueryable<IRow>: ElementType is IRow, its Expression
// and Provider are its own, and LINQ composed over it runs in memory over
// the projection's rows (the tree below the result rows still goes to the
// provider of the stored tables). The standard operators of IQueryable keep
// their usual meaning: First / Single throw on an empty / long sequence,
// FirstOrDefault gives null.
public sealed class LinqCompositionTests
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
        ["4", "cap"],
    ];

    // from t.items i select i.id, i.name
    private static readonly PureQLQuery All = new MainPlainQueryWithoutPagination(
        from: new FromEntity("t.items", "i"),
        select:
        [
            new SelectItemProjection("id", new FieldInteger("i", "id")),
            new SelectItemProjection("name", new FieldString("i", "name")),
        ]
    );

    private static IQueryable<IRow> Projection()
    {
        return new PureQLProjection([Items.With(ItemRows)], All);
    }

    [Fact]
    public void ElementTypeIsTheRowAndTheExpressionAndProviderAreTheProjections()
    {
        PureQLProjection projection = new([Items.With(ItemRows)], All);

        Assert.Equal(typeof(IRow), projection.ElementType);
        Assert.NotNull(projection.Expression);
        Assert.Same(projection.Provider, projection.Provider);
        Assert.Equal(typeof(IQueryable<IRow>), projection.Expression.Type);
    }

    [Fact]
    public void WhereOnACellTextKeepsTheMatchingRowsInOrder()
    {
        IQueryable<IRow> rows = Projection().Where(row => Cell(row, "name") != "ink");

        Assert.Equal(["pen", "pad", "cap"], ResultColumn.Texts(rows, "name"));
    }

    [Fact]
    public void SelectMapsEveryRow()
    {
        IQueryable<string> names = Projection().Select(row => Cell(row, "id"));

        Assert.Equal(["1", "2", "3", "4"], names.ToList());
    }

    [Fact]
    public void CountAndAnyAreScalarsOfTheRows()
    {
        IQueryable<IRow> projection = Projection();

        Assert.Equal(4, projection.Count());
        Assert.Equal(2, projection.Count(row => Cell(row, "id").CompareTo("3") >= 0));
        Assert.True(projection.Any());
        Assert.False(projection.Where(row => Cell(row, "name") == "zzz").Any());
        Assert.True(projection.Any(row => Cell(row, "name") == "cap"));
        Assert.False(projection.All(row => Cell(row, "name") == "cap"));
    }

    [Fact]
    public void FirstGivesTheFirstRowAndFailsOnNoRows()
    {
        IQueryable<IRow> projection = Projection();

        Assert.Equal("pen", Cell(projection.First(), "name"));
        Assert.Equal("cap", Cell(projection.Last(), "name"));
        _ = Assert.Throws<InvalidOperationException>(() =>
            projection.Where(row => Cell(row, "name") == "zzz").First()
        );
    }

    [Fact]
    public void FirstOrDefaultOfNoRowsIsNull()
    {
        Assert.Null(
            Projection().Where(row => Cell(row, "name") == "zzz").FirstOrDefault()
        );
        Assert.NotNull(Projection().FirstOrDefault());
    }

    [Fact]
    public void SingleGivesTheOnlyRowAndFailsOnSeveralOrNone()
    {
        IQueryable<IRow> projection = Projection();

        Assert.Equal(
            "ink",
            Cell(projection.Single(row => Cell(row, "name") == "ink"), "name")
        );
        _ = Assert.Throws<InvalidOperationException>(() => projection.Single());
        _ = Assert.Throws<InvalidOperationException>(() =>
            projection.Single(row => Cell(row, "name") == "zzz")
        );
        Assert.Null(projection.SingleOrDefault(row => Cell(row, "name") == "zzz"));
    }

    [Fact]
    public void SkipAndTakeSelectARangeOfRows()
    {
        IQueryable<IRow> rows = Projection().Skip(1).Take(2);

        Assert.Equal(["ink", "pad"], ResultColumn.Texts(rows, "name"));
        Assert.Empty(Projection().Skip(4));
        Assert.Empty(Projection().Take(0));
        Assert.Equal(4, Projection().Take(100).Count());
    }

    [Fact]
    public void OrderByACellTextOrdersTheRows()
    {
        Assert.Equal(
            ["cap", "ink", "pad", "pen"],
            ResultColumn.Texts(Projection().OrderBy(row => Cell(row, "name")), "name")
        );
        Assert.Equal(
            ["pen", "pad", "ink", "cap"],
            ResultColumn.Texts(
                Projection().OrderByDescending(row => Cell(row, "name")),
                "name"
            )
        );
    }

    [Fact]
    public void CompositionIsNestedAnyDepth()
    {
        IQueryable<IRow> rows = Projection()
            .Where(row => Cell(row, "name") != "pen")
            .OrderBy(row => Cell(row, "name"))
            .Skip(1)
            .Take(2)
            .Where(row => Cell(row, "name") != "pad");

        Assert.Equal(["ink"], ResultColumn.Texts(rows, "name"));
    }

    // The composed query is lazy: it reads the rows when it is enumerated, and
    // each enumeration reads them again.
    [Fact]
    public void ComposedQueryIsLazyAndReadsTheTableOncePerEnumeration()
    {
        IStoredSchemaDataSet origin = Items.With(ItemRows);
        CountedTable table = new(origin.Values.Single());
        PureQLProjection projection = new(
            [new StoredSchemaDataSet(origin.Schema, [table])],
            All
        );

        IQueryable<IRow> composed = AsQuery(projection).Where(row => Cell(row, "id") == "2");

        Assert.Equal(0, table.Reads);
        Assert.Equal(["ink"], ResultColumn.Texts(composed, "name"));
        Assert.Equal(1, table.Reads);
        Assert.Equal(["ink"], ResultColumn.Texts(composed, "name"));
        Assert.Equal(2, table.Reads);
    }

    [Fact]
    public void ProviderCreatesTheTypedAndTheUntypedQueryOverTheExpression()
    {
        IQueryable<IRow> projection = Projection();
        Expression call = Expression.Call(
            typeof(Queryable),
            nameof(Queryable.Take),
            [typeof(IRow)],
            projection.Expression,
            Expression.Constant(2)
        );

        IQueryable<IRow> typed = projection.Provider.CreateQuery<IRow>(call);
        IQueryable untyped = projection.Provider.CreateQuery(call);

        Assert.Equal(2, typed.Count());
        Assert.Equal(typeof(IRow), untyped.ElementType);
        Assert.Equal(2, untyped.Cast<IRow>().Count());
    }

    [Fact]
    public void ProviderExecutesAScalarOperatorGenericallyAndNot()
    {
        IQueryable<IRow> projection = Projection();
        Expression any = Expression.Call(
            typeof(Queryable),
            nameof(Queryable.Any),
            [typeof(IRow)],
            projection.Expression
        );

        Assert.True(projection.Provider.Execute<bool>(any));
        Assert.Equal(true, projection.Provider.Execute(any));
    }

    // The projection's own tree, handed to Execute, gives the rows.
    [Fact]
    public void ProviderExecutesTheProjectionsOwnExpressionToItsRows()
    {
        IQueryable<IRow> projection = Projection();

        IEnumerable<IRow> rows = projection.Provider.Execute<IEnumerable<IRow>>(
            projection.Expression
        );

        Assert.Equal(["pen", "ink", "pad", "cap"], ResultColumn.Texts(rows, "name"));
    }

    // Composition over a projection backed by a provider table: the query below
    // the result rows is the provider's, once per enumeration, and the
    // composition is not.
    [Fact]
    public void CompositionOverAProviderTableAsksTheProviderForTheProjectionOnly()
    {
        ApiScriptedProvider provider = new();
        IStoredSchemaDataSet schema = ApiScriptedTable.Schema(
            Items.With(ItemRows),
            provider
        );
        PureQLProjection projection = new([schema], All);

        IQueryable<IRow> composed = AsQuery(projection)
            .Where(row => Cell(row, "name") != "pen")
            .Take(2);

        Assert.Equal(["ink", "pad"], ResultColumn.Texts(composed, "name"));
        Assert.Equal(QueryExecution.Translated, projection.Execution);
        Assert.Null(projection.FallbackReason);
        _ = Assert.Single(provider.Queries);
        Assert.Equal(0, ((ApiScriptedTable)schema.Values.Single()).Reads);
    }

    [Fact]
    public void CompositionOverARefusingProviderFallsBackAndSaysWhy()
    {
        NotSupportedException refusal = new("no");
        ApiScriptedProvider provider = new() { OnCreation = refusal };
        PureQLProjection projection = new(
            [ApiScriptedTable.Schema(Items.With(ItemRows), provider)],
            All
        );

        IQueryable<IRow> composed = AsQuery(projection).Where(row => Cell(row, "id") == "4");

        Assert.Equal(["cap"], ResultColumn.Texts(composed, "name"));
        Assert.Equal(QueryExecution.InMemory, projection.Execution);
        Assert.Same(refusal, projection.FallbackReason);
    }

    [Fact]
    public void CompositionOverAnEmptyTableGivesNoRows()
    {
        IQueryable<IRow> projection = AsQuery(new PureQLProjection([Items.With()], All));

        Assert.Equal(0, projection.Count());
        Assert.False(projection.Any());
        Assert.Null(projection.FirstOrDefault());
    }

    private static IQueryable<IRow> AsQuery(PureQLProjection projection)
    {
        return projection;
    }

    private static string Cell(IRow row, string column)
    {
        return row.Cells.Single(cell => cell.Key.Name.TextValue == column)
            .Value.Value.TextValue;
    }
}
