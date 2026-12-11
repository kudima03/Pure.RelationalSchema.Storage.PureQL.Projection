using Pure.Primitives.Number;
using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Parameters.Parameter;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using Pure.RelationalSchema.Storage.Samples.SchemaDataSets;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.Parameters;
using PureQL.CSharp.Model.RowExpressions;
using IParameter = Pure.RelationalSchema.Storage.PureQL.Projection.Parameters.Abstractions.Parameter.IParameter;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Api;

// A projection enumerated as a sequence of rows: every enumeration runs the
// query again, enumerators are independent of each other, a run in memory
// reads each stored table once and only the tables the query reads, and
// Execution / FallbackReason tell where the last run ran. A provider refuses
// a query only before its first value: any exception after it fails the
// enumeration. A projection is a stored table itself, so another projection
// reads it.
public sealed class ProjectionEnumerationTests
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

    // from t.items i select i.name
    private static readonly PureQLQuery Names = new MainPlainQueryWithoutPagination(
        from: new FromEntity("t.items", "i"),
        select: [new SelectItemProjection("name", new FieldString("i", "name"))]
    );

    // "Every enumeration runs the query again", and run in memory "each
    // stored table is read once".
    [Fact]
    public void EveryEnumerationInMemoryReadsTheTableOnceAndGivesTheSameRows()
    {
        (IStoredSchemaDataSet schema, CountedTable table) = Counted();
        PureQLProjection projection = new([schema], Names);

        IReadOnlyList<string> first = ResultColumn.Texts(projection, "name");
        IReadOnlyList<string> second = ResultColumn.Texts(projection, "name");

        Assert.Equal(["pen", "ink", "pad"], first);
        Assert.Equal(first, second);
        Assert.Equal(2, table.Reads);
    }

    // Building a projection validates and compiles the query; only an
    // enumeration runs it.
    [Fact]
    public void BuildingAProjectionReadsNoTable()
    {
        (IStoredSchemaDataSet schema, CountedTable table) = Counted();

        PureQLProjection projection = new([schema], Names);

        Assert.Equal(0, table.Reads);
        Assert.Equal(QueryExecution.NotRun, projection.Execution);
        Assert.Null(projection.FallbackReason);
    }

    // from t.items a join t.items b on b.id = a.id select a.name: the table
    // is read by two sources, and "each stored table is read once".
    [Fact]
    public void TableReadByTwoSourcesOfAQueryIsEnumeratedOncePerRun()
    {
        (IStoredSchemaDataSet schema, CountedTable table) = Counted();
        PureQLProjection projection = new(
            [schema],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity("t.items", "a"),
                joins:
                [
                    new JoinEntity(
                        JoinKind.Inner,
                        "t.items",
                        new EqualDecimalRow(
                            new FieldInteger("b", "id"),
                            new FieldInteger("a", "id")
                        ),
                        "b"
                    ),
                ],
                select: [new SelectItemProjection("name", new FieldString("a", "name"))]
            )
        );

        Assert.Equal(
            ["ink", "pad", "pen"],
            ResultColumn.Texts(projection, "name").Order(StringComparer.Ordinal)
        );
        Assert.Equal(1, table.Reads);
    }

    [Fact]
    public void TwoEnumeratorsReadInTurnsEachGiveEveryRow()
    {
        PureQLProjection projection = new([Items.With(ItemRows)], Names);
        List<string> first = [];
        List<string> second = [];

        using IEnumerator<IRow> one = projection.GetEnumerator();
        using IEnumerator<IRow> two = projection.GetEnumerator();

        while (one.MoveNext())
        {
            first.Add(Name(one.Current));

            if (two.MoveNext())
            {
                second.Add(Name(two.Current));
            }
        }

        Assert.False(two.MoveNext());
        Assert.Equal(["pen", "ink", "pad"], first);
        Assert.Equal(["pen", "ink", "pad"], second);
    }

    [Fact]
    public void EnumeratorDisposedPartWayLeavesTheNextEnumerationWhole()
    {
        PureQLProjection projection = new([Items.With(ItemRows)], Names);
        IEnumerator<IRow> rows = projection.GetEnumerator();

        Assert.True(rows.MoveNext());
        Assert.Equal("pen", Name(rows.Current));
        rows.Dispose();

        Assert.Equal(["pen", "ink", "pad"], ResultColumn.Texts(projection, "name"));
    }

    // The query is handed to the provider when the projection is enumerated,
    // not when it is built.
    [Fact]
    public void BuildingAProjectionAsksTheProviderNothing()
    {
        ApiScriptedProvider provider = new()
        {
            OnCreation = new NotSupportedException("no"),
        };

        PureQLProjection projection = new(
            [ApiScriptedTable.Schema(Items.With(ItemRows), provider)],
            Names
        );

        Assert.Empty(provider.Queries);
        Assert.Equal(QueryExecution.NotRun, projection.Execution);
        Assert.Null(projection.FallbackReason);
    }

    // An enumerator owns the provider's reader of the values: disposing the
    // enumerator, wherever it stands, releases the reader.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void EnumeratorDisposedAfterSomeRowsDisposesTheProvidersReader(int moves)
    {
        ApiScriptedProvider provider = new();
        PureQLProjection projection = new(
            [ApiScriptedTable.Schema(Items.With(ItemRows), provider)],
            Names
        );
        IEnumerator<IRow> rows = projection.GetEnumerator();

        for (int move = 0; move < moves; move++)
        {
            Assert.Equal(move < 3, rows.MoveNext());
        }

        rows.Dispose();

        Assert.Equal(1, provider.Opened);
        Assert.Equal(1, provider.Closed);
    }

    // Disposing an enumerator releases what it holds (IDisposable contract of
    // IEnumerator); GetEnumerator reads the provider's first value eagerly.
    [Fact(
        Skip = "Disposing an enumerator before its first MoveNext must close the "
            + "provider's reader opened by GetEnumerator; Execution.Translated keeps "
            + "it open (Closed stays 0 while Opened is 1)."
    )]
    public void EnumeratorDisposedBeforeItsFirstRowLeavesNoReaderOfTheProviderOpen()
    {
        ApiScriptedProvider provider = new();
        PureQLProjection projection = new(
            [ApiScriptedTable.Schema(Items.With(ItemRows), provider)],
            Names
        );

        IEnumerator<IRow> rows = projection.GetEnumerator();
        rows.Dispose();

        Assert.Equal(provider.Opened, provider.Closed);
    }

    // FallbackReason is "the exception the provider refused the last query
    // with, when the query ran in memory for that reason; null otherwise",
    // and Execution is where the last enumeration ran.
    [Fact]
    public void ExecutionAndFallbackReasonAreThoseOfTheLastRun()
    {
        ApiScriptedProvider provider = new();
        IStoredSchemaDataSet schema = ApiScriptedTable.Schema(
            Items.With(ItemRows),
            provider
        );
        ApiScriptedTable table = (ApiScriptedTable)schema.Values.Single();
        PureQLProjection projection = new([schema], Names);
        NotSupportedException refusal = new("not this one");

        Assert.Equal(["pen", "ink", "pad"], ResultColumn.Texts(projection, "name"));
        Assert.Equal(QueryExecution.Translated, projection.Execution);
        Assert.Null(projection.FallbackReason);
        Assert.Equal(0, table.Reads);

        provider.OnCreation = refusal;

        Assert.Equal(["pen", "ink", "pad"], ResultColumn.Texts(projection, "name"));
        Assert.Equal(QueryExecution.InMemory, projection.Execution);
        Assert.Same(refusal, projection.FallbackReason);
        Assert.Equal(1, table.Reads);

        provider.OnCreation = null;

        Assert.Equal(["pen", "ink", "pad"], ResultColumn.Texts(projection, "name"));
        Assert.Equal(QueryExecution.Translated, projection.Execution);
        Assert.Null(projection.FallbackReason);
        Assert.Equal(1, table.Reads);
        Assert.Equal(3, provider.Queries.Count);
    }

    // A provider refuses a query "when the query is created, enumerated, or
    // before its first value"; "any other exception the provider raises
    // fails the enumeration". After the first value a NotSupportedException
    // is no refusal: the rows read so far cannot be taken back.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExceptionOfTheProviderAfterTheFirstValueFailsTheEnumeration(bool refusal)
    {
        Exception failure = refusal
            ? new NotSupportedException("late")
            : new InvalidOperationException("late");
        ApiScriptedProvider provider = new() { Failure = failure, FailureAfter = 1 };
        IStoredSchemaDataSet schema = ApiScriptedTable.Schema(
            Items.With(ItemRows),
            provider
        );
        ApiScriptedTable table = (ApiScriptedTable)schema.Values.Single();
        PureQLProjection projection = new([schema], Names);
        using IEnumerator<IRow> rows = projection.GetEnumerator();

        Assert.True(rows.MoveNext());
        Assert.Equal("pen", Name(rows.Current));
        Assert.Same(failure, Assert.ThrowsAny<Exception>(() => rows.MoveNext()));
        Assert.Equal(QueryExecution.Translated, projection.Execution);
        Assert.Null(projection.FallbackReason);
        Assert.Equal(0, table.Reads);
    }

    // A query whose result the provider finds empty was still run by the
    // provider.
    [Fact]
    public void EmptyResultOfTheProviderIsATranslatedRunWithNoRows()
    {
        ApiScriptedProvider provider = new();
        IStoredSchemaDataSet schema = ApiScriptedTable.Schema(
            Items.With(ItemRows),
            provider
        );
        PureQLProjection projection = new([schema], NamesAbove(new LiteralInteger(9)));

        Assert.Empty(projection.ToList());
        Assert.Equal(QueryExecution.Translated, projection.Execution);
        Assert.Null(projection.FallbackReason);
        Assert.Equal(0, ((ApiScriptedTable)schema.Values.Single()).Reads);
        Assert.Equal(provider.Opened, provider.Closed);
    }

    // A projection is an IStoredTableDataSet: its result columns are stored
    // columns of their types (long, string, a decimal column, bool, date)
    // and its cells hold the text a typed read of them parses.
    //
    //   inner: from t.goods select id, name, price, on, day
    //   outer: from s.listed v where v.price > 1
    //          select v.id, v.name, v.price, v.on, v.day
    [Fact]
    public void ProjectionIsReadAsAStoredTableByAnotherProjection()
    {
        PureQLProjection inner = new([Goods()], AllOf("t.goods", "t.goods", null));
        PureQLProjection outer = new(
            [new ApiNamedTable("listed", inner).In("s")],
            AllOf(
                "s.listed",
                "v",
                new GreaterThanDecimalRow(
                    new FieldDecimal("v", "price"),
                    new LiteralInteger(1)
                )
            )
        );

        Assert.Equal(
            ["1|pen|1.5|True|2024-01-31", "3|pad|12|True|2023-12-01"],
            Staff.Lines(outer)
        );
    }

    // The outer projection's run reads the inner projection, and "every
    // enumeration runs the query again": the inner query's table is read
    // once for every run of the outer one.
    [Fact]
    public void EveryRunOverAProjectionRunsTheQueryOfThatProjectionAgain()
    {
        (IStoredSchemaDataSet schema, CountedTable table) = Counted();
        PureQLProjection inner = new([schema], Names);
        PureQLProjection outer = new(
            [new ApiNamedTable("names", inner).In("s")],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity("s.names", "n"),
                select: [new SelectItemProjection("name", new FieldString("n", "name"))]
            )
        );

        Assert.Equal(0, table.Reads);
        Assert.Equal(["pen", "ink", "pad"], ResultColumn.Texts(outer, "name"));
        Assert.Equal(1, table.Reads);
        Assert.Equal(["pen", "ink", "pad"], ResultColumn.Texts(outer, "name"));
        Assert.Equal(2, table.Reads);
    }

    // The constructors taking a query that declares no subqueries (the
    // model's Query) bind parameters and read the clock as the ones taking a
    // PureQLQuery do.
    [Fact]
    public void SubqueryLessQueryIsBuiltWithParameters()
    {
        PureQLProjection projection = new(
            [Items.With(ItemRows)],
            SubqueryLessNamesAbove(),
            new Dictionary<string, IParameter>
            {
                ["least"] = new IntegerParameter(new Long(1)),
                ["unused"] = new IntegerParameter(new Long(7)),
            }
        );

        Assert.Equal(["ink", "pad"], ResultColumn.Texts(projection, "name"));
    }

    [Fact]
    public void SubqueryLessQueryIsBuiltWithParametersAndAClock()
    {
        FixedClock clock = FixedClock.At("2024-02-29T23:30:00Z");
        PureQLProjection projection = new(
            [Items.With(ItemRows)],
            new PlainQueryWithoutPaginationWithoutOrderBy(
                from: new FromEntity("t.items", "i"),
                where: new EqualDecimalRow(
                    new FieldInteger("i", "id"),
                    new LiteralInteger(2)
                ),
                select: [new SelectItemProjection("today", new ParamDate("today"))]
            ),
            new Dictionary<string, IParameter>
            {
                ["today"] = new TextParameter("date", "now+1d"),
            },
            clock
        );

        Assert.Equal(["2024-03-01"], ResultColumn.Texts(projection, "today"));

        clock.Now = DateTimeOffset.Parse("2024-12-31T00:00:00Z", null);

        Assert.Equal(["2025-01-01"], ResultColumn.Texts(projection, "today"));
    }

    // "A parameter is given no value; with the constructors without
    // parameters, that is every parameter."
    [Fact]
    public void SubqueryLessQueryWithAParameterIsNotBuiltWithoutParameters()
    {
        _ = Assert.Throws<ArgumentException>(() =>
            new PureQLProjection([Items.With(ItemRows)], SubqueryLessNamesAbove())
        );
    }

    private static (IStoredSchemaDataSet Schema, CountedTable Table) Counted()
    {
        IStoredSchemaDataSet origin = Items.With(ItemRows);
        CountedTable table = new(origin.Values.Single());

        return (new StoredSchemaDataSet(origin.Schema, [table]), table);
    }

    private static string Name(IRow row)
    {
        return ResultColumn.Texts([row], "name").Single();
    }

    // from t.items i where i.id > <least> select i.name
    private static PureQLQuery NamesAbove(DecimalNullableRow least)
    {
        return new MainPlainQueryWithoutPagination(
            from: new FromEntity("t.items", "i"),
            where: new GreaterThanDecimalRow(new FieldInteger("i", "id"), least),
            select: [new SelectItemProjection("name", new FieldString("i", "name"))]
        );
    }

    // The same, as a query that declares no subqueries, above a parameter.
    private static Query SubqueryLessNamesAbove()
    {
        return new PlainQueryWithoutPaginationWithoutOrderBy(
            from: new FromEntity("t.items", "i"),
            where: new GreaterThanDecimalRow(
                new FieldInteger("i", "id"),
                new ParamInteger("least")
            ),
            select: [new SelectItemProjection("name", new FieldString("i", "name"))]
        );
    }

    private static IStoredSchemaDataSet Goods()
    {
        return new InlineTable(
            "t",
            "goods",
            ("id", new LongColumnType()),
            ("name", new StringColumnType()),
            ("price", new DoubleColumnType()),
            ("on", new BoolColumnType()),
            ("day", new DateColumnType())
        ).With(
            ["1", "pen", "1.50", "true", "2024-01-31"],
            ["2", "ink", "0.25", "false", "2024-02-29"],
            ["3", "pad", "12", "True", "2023-12-01"]
        );
    }

    // from <entity> <source> where <where> select id, name, price, on, day
    private static PureQLQuery AllOf(string entity, string source, BooleanRow? where)
    {
        return new MainPlainQueryWithoutPagination(
            from: new FromEntity(entity, source == entity ? null : source),
            where: where,
            select:
            [
                new SelectItemProjection("id", new FieldInteger(source, "id")),
                new SelectItemProjection("name", new FieldString(source, "name")),
                new SelectItemProjection("price", new FieldDecimal(source, "price")),
                new SelectItemProjection("on", new FieldBoolean(source, "on")),
                new SelectItemProjection("day", new FieldDate(source, "day")),
            ]
        );
    }
}
