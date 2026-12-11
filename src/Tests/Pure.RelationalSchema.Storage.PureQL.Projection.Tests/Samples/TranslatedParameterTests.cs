using Pure.Primitives.Bool;
using Pure.Primitives.Date;
using Pure.Primitives.Number;
using Pure.RelationalSchema.Storage.PureQL.Projection.Parameters.ListParameter;
using Pure.RelationalSchema.Storage.PureQL.Projection.Parameters.Parameter;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Lists;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.Parameters;
using PureQL.CSharp.Model.ProjectionExpressions;
using PureQL.CSharp.Model.RowExpressions;
using PureQL.CSharp.Model.TotalExpressions;
using Decimal = Pure.Primitives.Number.Decimal;
using Guid = Pure.Primitives.Guid.Guid;
using IParameter = Pure.RelationalSchema.Storage.PureQL.Projection.Parameters.Abstractions.Parameter.IParameter;
using String = Pure.Primitives.String.String;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Samples;

// Parameters of a query over rows stored in PostgreSQL: a value of every
// type, a typed null, a list parameter, the date math of the current and
// offset parameters, and a parameter of a pagination, a window, a fraction
// and a recursion. A parameter is a captured value of the tree, so a query
// that reads one is handed over whole when its operators are translated; one
// of a function or a query operator of this library is refused by the
// provider with NotSupportedException and runs in memory over the stored
// rows. Both runs must give the rows the specification defines. Rows are
// written as their cells' texts joined with '|' (a null is empty). Needs
// Docker.
[Collection(TranslatedCoverage.Name)]
public sealed class TranslatedParameterTests(TranslatedCoverageFixtures fixtures)
{
    private const string People = "v.people";

    private const string Moments = "m.moments";

    private const string Events = "v.events";

    private const string Totals = "v.totals";

    private const string Amounts = "v.amounts";

    private readonly TranslatedCoverageFixtures _fixtures = fixtures;

    // ---- Scalars ----

    // An integer parameter in a comparison: the scores of 20 or more, whose
    // null is not one of them.
    [Fact]
    public void AnIntegerParameterIsComparedWithTheStoredColumn()
    {
        _fixtures.AssertRows(
            People_(new GreaterThanOrEqualDecimalRow(Score, new ParamInteger("min"))),
            Bind("min", new IntegerParameter(new Long(20))),
            "3",
            "4",
            "5"
        );
    }

    // A decimal parameter against a decimal column: 2.355 is above 2.35, and
    // 2.345 is not.
    [Fact]
    public void ADecimalParameterIsComparedWithAStoredDecimal()
    {
        _fixtures.AssertRows(
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(Amounts, "t"),
                where: new GreaterThanDecimalRow(
                    new FieldDecimalNullable("t", "x"),
                    new ParamDecimal("limit")
                ),
                select: [new SelectItemProjection("id", RowId)],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            Bind("limit", new DecimalParameter(new Decimal(2.35m))),
            "2",
            "3",
            "5"
        );
    }

    // A parameter bound to a typed null equals the nulls: equal(score,
    // null parameter) holds for the one row without a score.
    [Fact]
    public void ATypedNullParameterEqualsTheNullScore()
    {
        _fixtures.AssertRows(
            People_(new EqualDecimalRow(Score, new ParamIntegerNullable("n"))),
            Bind("n", new NullableIntegerParameter()),
            "2"
        );
    }

    // A comparison with a null parameter is false, whichever the ordering.
    [Fact]
    public void AnOrderingAgainstANullParameterIsFalse()
    {
        _fixtures.AssertRows(
            People_(new GreaterThanDecimalRow(Score, new ParamIntegerNullable("n"))),
            Bind("n", new NullableIntegerParameter())
        );
    }

    // A string parameter is compared as it is written: case matters.
    [Theory]
    [InlineData("A", new[] { "1", "2", "6" })]
    [InlineData("a", new string[0])]
    public void AStringParameterIsComparedExactly(string team, string[] ids)
    {
        _fixtures.AssertRows(
            People_(
                new EqualStringRow(
                    new FieldStringNullable("t", "team"),
                    new ParamString("team")
                )
            ),
            Bind("team", new StringParameter(new String(team))),
            ids
        );
    }

    // contains reads the pattern of a parameter literally, as it does one of
    // a literal: the parameter "%" is found only in the string "100%", the
    // parameter "_" in the strings with an underscore.
    [Theory]
    [InlineData("%", new[] { "1" })]
    [InlineData("_", new[] { "3", "8" })]
    [InlineData("\\", new[] { "5", "6" })]
    public void AContainsPatternOfAParameterIsLiteral(string pattern, string[] ids)
    {
        _fixtures.AssertRows(
            new MainPlainQueryWithoutPagination(
                from: new FromEntity("s.patterns", "t"),
                where: new ContainsRow(
                    new FieldStringNullable("t", "p"),
                    new ParamString("pattern")
                ),
                select: [new SelectItemProjection("id", RowId)],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            Bind("pattern", new StringParameter(new String(pattern))),
            ids
        );
    }

    // A date parameter: the people born after 1990-05-01 (the one of
    // 2000-02-29), and born on it (the rows 1 and 3).
    [Theory]
    [InlineData(true, new[] { "5" })]
    [InlineData(false, new[] { "1", "3" })]
    public void ADateParameterIsComparedWithAStoredDate(bool after, string[] ids)
    {
        DateParameter day = new(new Date(new DateOnly(1990, 5, 1)));
        FieldDateNullable born = new("t", "born");

        _fixtures.AssertRows(
            People_(
                after
                    ? new GreaterThanDateRow(born, new ParamDate("day"))
                    : new EqualDateRow(born, new ParamDate("day"))
            ),
            Bind("day", day),
            ids
        );
    }

    // A uuid parameter and a boolean parameter against stored columns.
    [Fact]
    public void AUuidParameterFindsTheStoredUuid()
    {
        _fixtures.AssertRows(
            Moment(
                new EqualUuidRow(
                    new FieldUuidNullable("t", "u"),
                    new ParamUuid("u")
                )
            ),
            Bind(
                "u",
                new UuidParameter(
                    new Guid(new System.Guid("0000000a-0000-0000-0000-000000000000"))
                )
            ),
            "3"
        );
    }

    [Fact]
    public void ABooleanParameterIsComparedWithAStoredBoolean()
    {
        _fixtures.AssertRows(
            Moment(
                new EqualBooleanRow(
                    new FieldBooleanNullable("t", "f"),
                    new ParamBoolean("b")
                )
            ),
            Bind("b", new BooleanParameter(new True())),
            "1",
            "3",
            "5"
        );
    }

    // A parameter in an arithmetic expression: the score plus 5, null where
    // the score is null.
    [Fact]
    public void AParameterInArithmeticKeepsTheNullOfTheColumn()
    {
        _fixtures.AssertRows(
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(People, "t"),
                select:
                [
                    new SelectItemProjection("id", RowId),
                    new SelectItemProjection(
                        "bonus",
                        new AddIntegerNullableProjection([Score, new ParamInteger("bonus")])
                    ),
                ],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            Bind("bonus", new IntegerParameter(new Long(5))),
            "1|15",
            "2|",
            "3|35",
            "4|25",
            "5|35",
            "6|10"
        );
    }

    // ---- List parameters ----

    // in reads the items of a list parameter: the names Bob and Dee are the
    // rows 2, 5 and 6, and the null name is in no list; a repeated item
    // changes nothing.
    [Theory]
    [InlineData(new[] { "Bob", "Dee" }, new[] { "2", "5", "6" })]
    [InlineData(new[] { "Bob", "Bob" }, new[] { "2", "6" })]
    [InlineData(new string[0], new string[0])]
    public void AListParameterHoldsTheNamesItsItemsAre(string[] names, string[] ids)
    {
        _fixtures.AssertRows(
            People_(
                new InStringRow(
                    new FieldStringNullable("t", "name"),
                    new ListParamString("names")
                )
            ),
            Bind(
                "names",
                new StringListParameter([.. names.Select(name => new String(name))])
            ),
            ids
        );
    }

    // not(in) over a list parameter keeps the null score: the scores not in
    // 30 and 5 are the rows 1, 2 (null) and 4.
    [Fact]
    public void NotInAListParameterKeepsTheNullScore()
    {
        _fixtures.AssertRows(
            People_(
                new NotRow(
                    new InDecimalRow(Score, new ListParamInteger("scores"))
                )
            ),
            Bind(
                "scores",
                new IntegerListParameter([new Long(30), new Long(5)])
            ),
            "1",
            "2",
            "4"
        );
    }

    // An integer list parameter binds a decimal list: the scores in 10.0 and 20.
    [Fact]
    public void AnIntegerListParameterIsAListOfDecimalsToo()
    {
        _fixtures.AssertRows(
            People_(new InDecimalRow(Score, new ListParamDecimal("scores"))),
            Bind("scores", new IntegerListParameter([new Long(10), new Long(20)])),
            "1",
            "4"
        );
    }

    // ---- Pagination ----

    // skip and take read parameters: the ids 3 and 4 after skipping 2; a skip
    // bound to 0 skips nothing.
    [Theory]
    [InlineData(2L, 2L, new[] { "3", "4" })]
    [InlineData(0L, 2L, new[] { "1", "2" })]
    [InlineData(5L, 3L, new[] { "6" })]
    public void PaginationReadsItsParameters(long skip, long take, string[] ids)
    {
        _fixtures.AssertRows(
            new MainPlainQueryWithPagination(
                from: new FromEntity(People, "t"),
                pagination: new Pagination(
                    new PaginationSkip(new ParamInteger("skip")),
                    new PaginationTake(new ParamInteger("take"))
                ),
                select: [new SelectItemProjection("id", RowId)],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            new Dictionary<string, IParameter>
            {
                ["skip"] = new IntegerParameter(new Long(skip)),
                ["take"] = new IntegerParameter(new Long(take)),
            },
            ids
        );
    }

    // ---- Date math ----

    // A date parameter bound to now-30d reads the day the run started on:
    // with the clock at 2024-03-31 it is 2024-03-01, and the days from it on
    // are the ids 4 and 5.
    [Fact]
    public void ADateParameterOfDateMathIsTheDateOfTheClockMoved()
    {
        _fixtures.AssertTranslated(
            datasets => new PureQLProjection(
                datasets,
                new MainPlainQueryWithoutPagination(
                    from: new FromEntity(Totals, "t"),
                    where: new GreaterThanOrEqualDateRow(
                        new FieldDateNullable("t", "day"),
                        new ParamDate("since")
                    ),
                    select: [new SelectItemProjection("id", RowId)],
                    orderBy: [new OrderItemProjectionColumn("id")]
                ),
                Bind("since", new TextParameter("date", "now-30d")),
                FixedClock.At("2024-03-31T12:00:00Z")
            ),
            ["4", "5"],
            ordered: true
        );
    }

    // now-1M of the 31st of March is the 29th of February (the day clamped):
    // the days from it on are the ids 3, 4 and 5.
    [Fact]
    public void AMonthOfDateMathClampsTheDay()
    {
        _fixtures.AssertTranslated(
            datasets => new PureQLProjection(
                datasets,
                new MainPlainQueryWithoutPagination(
                    from: new FromEntity(Totals, "t"),
                    where: new GreaterThanOrEqualDateRow(
                        new FieldDateNullable("t", "day"),
                        new ParamDate("since")
                    ),
                    select: [new SelectItemProjection("id", RowId)],
                    orderBy: [new OrderItemProjectionColumn("id")]
                ),
                Bind("since", new TextParameter("date", "now-1M")),
                FixedClock.At("2024-03-31T12:00:00Z")
            ),
            ["3", "4", "5"],
            ordered: true
        );
    }

    // A datetime parameter bound to now-30m, with the clock at 01:00 UTC: the
    // instants from 00:30 on, that one included, are the rows 2 and 3.
    [Fact]
    public void ADatetimeParameterOfDateMathIsTheInstantOfTheClockMoved()
    {
        _fixtures.AssertTranslated(
            datasets => new PureQLProjection(
                datasets,
                new MainPlainQueryWithoutPagination(
                    from: new FromEntity(Events, "t"),
                    where: new GreaterThanOrEqualDatetimeRow(
                        new FieldDatetimeNullable("t", "at"),
                        new ParamDatetime("since")
                    ),
                    select: [new SelectItemProjection("id", RowId)],
                    orderBy: [new OrderItemProjectionColumn("id")]
                ),
                Bind("since", new TextParameter("datetime", "now-30m")),
                FixedClock.At("2024-10-27T01:00:00Z")
            ),
            ["2", "3"],
            ordered: true
        );
    }

    // A time parameter bound to now+30m at 11:45 UTC is 12:15: the times after
    // it are 23:00 and 18:30:15.25, the rows 1 and 5.
    [Fact]
    public void ATimeParameterOfDateMathIsTheTimeOfTheClockMoved()
    {
        _fixtures.AssertTranslated(
            datasets => new PureQLProjection(
                datasets,
                new MainPlainQueryWithoutPagination(
                    from: new FromEntity(Moments, "t"),
                    where: new GreaterThanTimeRow(
                        new FieldTimeNullable("t", "t"),
                        new ParamTime("after")
                    ),
                    select: [new SelectItemProjection("id", RowId)],
                    orderBy: [new OrderItemProjectionColumn("id")]
                ),
                Bind("after", new TextParameter("time", "now+30m")),
                FixedClock.At("2024-01-01T11:45:00Z")
            ),
            ["1", "5"],
            ordered: true
        );
    }

    // ---- Parameters of functions and query operators of this library ----

    // A fraction of a parameter: the percentile of 0.9 of the values 1 to 4
    // is 3.7, the discrete one of 0.5 is 2.
    [Fact]
    public void AFractionParameterGivesThePercentiles()
    {
        _fixtures.AssertFallsBack(
            new MainTotalQuery(
                from: new FromEntity("v.stats", "t"),
                aggregate:
                [
                    new SelectItemTotal(
                        "c",
                        new PercentileContinuousDecimalNullableTotal(
                            new FieldIntegerNullable("t", "v"),
                            new ParamDecimal("fraction")
                        )
                    ),
                    new SelectItemTotal(
                        "d",
                        new PercentileDiscreteIntegerNullableTotal(
                            new FieldIntegerNullable("t", "v"),
                            new ParamDecimal("half")
                        )
                    ),
                ]
            ),
            new Dictionary<string, IParameter>
            {
                ["fraction"] = new DecimalParameter(new Decimal(0.9m)),
                ["half"] = new DecimalParameter(new Decimal(0.5m)),
            },
            "3.7|2"
        );
    }

    // An offset, buckets and a frame count of parameters, in the partition 1
    // ordered by total and id: previous by 2, ntile of 2 buckets, and a sum
    // over one preceding row.
    [Fact]
    public void WindowParametersAreReadOnce()
    {
        OrderedWindow ordered = new([new OrderItemRow(Total), new OrderItemRow(RowId)]);

        _fixtures.AssertFallsBack(
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(Totals, "t"),
                where: new EqualDecimalRow(
                    new FieldIntegerNullable("t", "g"),
                    new LiteralInteger(1)
                ),
                select:
                [
                    new SelectItemProjection("id", RowId),
                    new SelectItemProjection(
                        "previous",
                        new PreviousIntegerNullableProjection(
                            Total,
                            ordered,
                            new Offset(new ParamInteger("n"))
                        )
                    ),
                    new SelectItemProjection(
                        "ntile",
                        new NtileProjection(new ParamInteger("n"), ordered)
                    ),
                    new SelectItemProjection(
                        "sum",
                        new SumIntegerProjection(
                            Total,
                            null,
                            new WindowWithFrame(
                                [new OrderItemRow(Total), new OrderItemRow(RowId)],
                                new Frame(new ParamInteger("n"))
                            )
                        )
                    ),
                ],
                orderBy: [new OrderItemProjectionColumn("id")]
            ),
            Bind("n", new IntegerParameter(new Long(2))),
            "1||1|10",
            "2||1|30",
            "3|10|1|50",
            "4|20|2|70",
            "5|20|2|90"
        );
    }

    // ---- helpers ----

    private static FieldInteger RowId => new FieldInteger("t", "id");

    private static FieldIntegerNullable Score => new FieldIntegerNullable("t", "score");

    private static FieldIntegerNullable Total => new FieldIntegerNullable("t", "total");

    private static IReadOnlyDictionary<string, IParameter> Bind(
        string name,
        IParameter parameter
    )
    {
        return new Dictionary<string, IParameter> { [name] = parameter };
    }

    // The ids of the people for which where holds.
    private static MainPlainQueryWithoutPagination People_(BooleanRow where)
    {
        return new MainPlainQueryWithoutPagination(
            from: new FromEntity(People, "t"),
            where: where,
            select: [new SelectItemProjection("id", RowId)],
            orderBy: [new OrderItemProjectionColumn("id")]
        );
    }

    private static MainPlainQueryWithoutPagination Moment(BooleanRow where)
    {
        return new MainPlainQueryWithoutPagination(
            from: new FromEntity(Moments, "t"),
            where: where,
            select: [new SelectItemProjection("id", RowId)],
            orderBy: [new OrderItemProjectionColumn("id")]
        );
    }
}
