using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using Pure.RelationalSchema.Storage.Samples.SchemaDataSets;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.RowExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Api;

// The datasets given to a projection are the tables a query reads, addressed
// as "schema.table": every dataset is searched (a schema name may repeat
// across datasets), a table the query does not read is never enumerated, and
// an entity no dataset has is an ArgumentException when the projection is
// built.
public sealed class CatalogTests
{
    private static readonly InlineTable Pens = new(
        "a",
        "pens",
        ("id", new LongColumnType()),
        ("name", new StringColumnType())
    );

    private static readonly InlineTable Inks = new(
        "a",
        "inks",
        ("id", new LongColumnType()),
        ("name", new StringColumnType())
    );

    private static readonly InlineTable Pads = new(
        "b",
        "pads",
        ("id", new LongColumnType()),
        ("name", new StringColumnType())
    );

    private static PureQLQuery Names(string entity)
    {
        return new MainPlainQueryWithoutPagination(
            from: new FromEntity(entity, "x"),
            select: [new SelectItemProjection("name", new FieldString("x", "name"))]
        );
    }

    [Fact]
    public void TableIsFoundInTheSecondDataset()
    {
        PureQLProjection projection = new(
            [Pens.With(["1", "pen"]), Pads.With(["1", "pad"])],
            Names("b.pads")
        );

        Assert.Equal(["pad"], ResultColumn.Texts(projection, "name"));
    }

    // Two datasets of the one schema name hold different tables.
    [Fact]
    public void TablesOfTheSameSchemaNameInTwoDatasetsAreBothFound()
    {
        IStoredSchemaDataSet[] datasets = [Pens.With(["1", "pen"]), Inks.With(["1", "ink"])];

        Assert.Equal(
            ["pen"],
            ResultColumn.Texts(new PureQLProjection(datasets, Names("a.pens")), "name")
        );
        Assert.Equal(
            ["ink"],
            ResultColumn.Texts(new PureQLProjection(datasets, Names("a.inks")), "name")
        );
    }

    [Theory]
    [InlineData("a.nothing")]
    [InlineData("c.pens")]
    [InlineData("pens")]
    [InlineData("A.PENS")]
    public void EntityNoDatasetHasIsRefusedWhenTheProjectionIsBuilt(string entity)
    {
        _ = Assert.Throws<ArgumentException>(() =>
            new PureQLProjection([Pens.With(["1", "pen"])], Names(entity))
        );
    }

    [Fact]
    public void NoDatasetsHaveNoEntity()
    {
        _ = Assert.Throws<ArgumentException>(() =>
            new PureQLProjection([], Names("a.pens"))
        );
    }

    [Fact]
    public void TableTheQueryDoesNotReadIsNeverEnumerated()
    {
        IStoredSchemaDataSet pens = Pens.With(["1", "pen"]);
        IStoredSchemaDataSet pads = Pads.With(["1", "pad"]);
        CountedTable unread = new(pads.Values.Single());
        CountedTable read = new(pens.Values.Single());
        PureQLProjection projection = new(
            [
                new StoredSchemaDataSet(pens.Schema, [read]),
                new StoredSchemaDataSet(pads.Schema, [unread]),
            ],
            Names("a.pens")
        );

        Assert.Equal(["pen"], ResultColumn.Texts(projection, "name"));
        Assert.Equal(1, read.Reads);
        Assert.Equal(0, unread.Reads);
    }

    [Fact]
    public void DatasetsAreNotEnumeratedWhenTheProjectionIsBuilt()
    {
        IStoredSchemaDataSet pens = Pens.With(["1", "pen"]);
        CountedTable table = new(pens.Values.Single());

        PureQLProjection projection = new(
            [new StoredSchemaDataSet(pens.Schema, [table])],
            Names("a.pens")
        );

        Assert.Equal(0, table.Reads);
        Assert.Equal(QueryExecution.NotRun, projection.Execution);
    }

    [Fact]
    public void TableReadTwiceInAQueryIsEnumeratedOncePerRun()
    {
        IStoredSchemaDataSet pens = Pens.With(["1", "pen"], ["2", "pin"]);
        CountedTable table = new(pens.Values.Single());
        PureQLProjection projection = new(
            [new StoredSchemaDataSet(pens.Schema, [table])],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity("a.pens", "x"),
                joins:
                [
                    new JoinEntity(
                        JoinKind.Inner,
                        "a.pens",
                        new EqualDecimalRow(
                            new FieldInteger("x", "id"),
                            new FieldInteger("y", "id")
                        ),
                        "y"
                    ),
                ],
                select: [new SelectItemProjection("name", new FieldString("y", "name"))]
            )
        );

        Assert.Equal(["pen", "pin"], ResultColumn.Texts(projection, "name"));
        Assert.Equal(1, table.Reads);
    }

    [Fact]
    public void QueryOverTablesOfTwoDatasetsJoinsThem()
    {
        PureQLProjection projection = new(
            [Pens.With(["1", "pen"], ["2", "pin"]), Pads.With(["2", "pad"])],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity("a.pens", "x"),
                joins:
                [
                    new JoinEntity(
                        JoinKind.Inner,
                        "b.pads",
                        new EqualDecimalRow(
                            new FieldInteger("x", "id"),
                            new FieldInteger("y", "id")
                        ),
                        "y"
                    ),
                ],
                select:
                [
                    new SelectItemProjection("a", new FieldString("x", "name")),
                    new SelectItemProjection("b", new FieldString("y", "name")),
                ]
            )
        );

        Assert.Equal(["pin"], ResultColumn.Texts(projection, "a"));
        Assert.Equal(["pad"], ResultColumn.Texts(projection, "b"));
    }
}
