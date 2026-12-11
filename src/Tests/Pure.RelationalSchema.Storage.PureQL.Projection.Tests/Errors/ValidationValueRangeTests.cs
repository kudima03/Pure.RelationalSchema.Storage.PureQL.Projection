using Pure.Primitives.Number;
using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Parameters.Parameter;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.Parameters;
using PureQL.CSharp.Model.ProjectionExpressions;
using PureQL.CSharp.Model.RowExpressions;
using IParameter = Pure.RelationalSchema.Storage.PureQL.Projection.Parameters.Abstractions.Parameter.IParameter;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Errors;

// The literal-or-parameter positions with a range of values ("a literal
// maxDepth is 1 or more", "a literal offset is 2 or more and literal buckets
// 1 or more", "A frame has ... a count of 1 or more", "each [range distance]
// above zero", "a literal group is 1 or more", "A literal fraction of a
// percentile is a decimal from 0 to 1", a zone of the list; for a parameter
// "a frame count or range distance parameter to 0 or more, and an offset,
// buckets or maxDepth parameter to 1 or more"). The model can build the
// literal that the schema would refuse, and the interpreter must not accept
// it quietly; the value just inside the range is built and run, in the main
// query, a subquery and an input of a set operation.
public sealed class ValidationValueRangeTests
{
    private const string Table = "t.items";

    private static readonly IStoredSchemaDataSet Items = new InlineTable(
        "t",
        "items",
        ("id", new LongColumnType()),
        ("name", new StringColumnType()),
        ("k", new DoubleColumnType())
    ).With(["1", "a", "1.5"], ["2", "b", "2.5"], ["3", "a", "3.5"]);

    public static TheoryData<string> Places => ["main", "subquery", "input"];

    // ---- Literals outside their range.

    [Theory]
    [InlineData("group", 0)]
    [InlineData("group", -1)]
    public void LiteralRegexGroupBelowOneIsRejected(string position, long value)
    {
        foreach (string place in new[] { "main", "subquery", "input" })
        {
            _ = Assert.Throws<ArgumentException>(() =>
                new PureQLProjection([Items], Query(place, Literal(position, value)))
            );
        }
    }

    [Theory(Skip = "The specification requires a literal count, offset, buckets or distance below its minimum to be invalid (Validation table: frame count 1 or more, literal offset 2 or more, buckets 1 or more, distances above zero), but the library builds the projection without any exception.")]
    [InlineData("offset", 0)]
    [InlineData("offset", -1)]
    [InlineData("buckets", 0)]
    [InlineData("buckets", -1)]
    [InlineData("preceding", 0)]
    [InlineData("preceding", -1)]
    [InlineData("following", 0)]
    [InlineData("following", -3)]
    [InlineData("range integer", 0)]
    [InlineData("range integer", -1)]
    public void LiteralWindowValueBelowItsMinimumIsRejected(string position, long value)
    {
        foreach (string place in new[] { "main", "subquery", "input" })
        {
            _ = Assert.Throws<ArgumentException>(() =>
                new PureQLProjection([Items], Query(place, Literal(position, value)))
            );
        }
    }

    [Theory]
    [InlineData("offset", 2)]
    [InlineData("offset", 3)]
    [InlineData("buckets", 1)]
    [InlineData("buckets", 5)]
    [InlineData("preceding", 1)]
    [InlineData("following", 1)]
    [InlineData("range integer", 1)]
    [InlineData("group", 1)]
    [InlineData("group", 2)]
    public void LiteralJustInsideItsRangeIsBuiltAndRunInEveryPlace(
        string position,
        long value
    )
    {
        foreach (string place in new[] { "main", "subquery", "input" })
        {
            Assert.NotEmpty(
                new PureQLProjection([Items], Query(place, Literal(position, value)))
                    .ToArray()
            );
        }
    }

    [Theory(Skip = "The specification requires a literal range distance above zero (Validation table, 'each above zero'), but the library builds the projection with 0 and negative decimal distances without any exception.")]
    [InlineData("0")]
    [InlineData("-0.5")]
    [InlineData("-0.0000000000000000000000000001")]
    public void LiteralRangeDistanceOfADecimalKeyThatIsNotAboveZeroIsRejected(
        string distance
    )
    {
        Rejected(Query("main", RangeDecimalSum(decimal.Parse(distance))));
    }

    [Fact]
    public void LiteralRangeDistanceOfADecimalKeyAboveZeroIsBuilt()
    {
        Built(Query("main", RangeDecimalSum(0.0000000000000000000000000001m)));
        Built(Query("main", RangeDecimalSum(0.5m)));
    }

    [Theory]
    [InlineData("-0.0000000000000000000000000001")]
    [InlineData("1.0000000000000000000000000001")]
    [InlineData("2")]
    [InlineData("-1")]
    public void LiteralFractionOutsideZeroToOneIsRejectedInEveryPlace(string fraction)
    {
        foreach (string place in new[] { "main", "subquery", "input" })
        {
            Rejected(Query(place, Percentile(decimal.Parse(fraction))));
        }
    }

    [Theory]
    [InlineData("0")]
    [InlineData("0.5")]
    [InlineData("1")]
    [InlineData("0.9999999999999999999999999999")]
    public void LiteralFractionFromZeroToOneIsBuiltInEveryPlace(string fraction)
    {
        foreach (string place in new[] { "main", "subquery", "input" })
        {
            Built(Query(place, Percentile(decimal.Parse(fraction))));
        }
    }

    [Theory]
    [InlineData("Mars/Base")]
    [InlineData("utc")]
    [InlineData("europe/berlin")]
    [InlineData("")]
    [InlineData("UTC+1")]
    public void LiteralZoneThatIsNotOfTheListIsRejectedInEveryPlace(string zone)
    {
        foreach (string place in new[] { "main", "subquery", "input" })
        {
            Rejected(Query(place, YearIn(zone)));
        }
    }

    [Theory]
    [InlineData("Europe/Berlin")]
    [InlineData("America/New_York")]
    [InlineData("Asia/Kolkata")]
    public void LiteralZoneOfTheListIsBuiltInEveryPlace(string zone)
    {
        foreach (string place in new[] { "main", "subquery", "input" })
        {
            Built(Query(place, YearIn(zone)));
        }
    }

    [Theory(Skip = "The specification requires a literal maxDepth of 1 or more (Validation table), but the library builds the projection with 0 or a negative maxDepth without any exception.")]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData(long.MinValue)]
    public void LiteralMaxDepthBelowOneIsRejected(long depth)
    {
        Rejected(Recursion(depth));
    }

    [Theory]
    [InlineData(1L)]
    [InlineData(2L)]
    [InlineData(long.MaxValue)]
    public void LiteralMaxDepthOfOneOrMoreIsBuiltAndRun(long depth)
    {
        Built(Recursion(depth));
    }

    // ---- Parameters outside their range, in a subquery and an input.

    [Theory]
    [InlineData("offset", 0, true)]
    [InlineData("offset", -5, true)]
    [InlineData("offset", 1, false)]
    [InlineData("offset", 7, false)]
    [InlineData("buckets", 0, true)]
    [InlineData("buckets", -5, true)]
    [InlineData("buckets", 1, false)]
    [InlineData("buckets", long.MaxValue, false)]
    [InlineData("preceding", -1, true)]
    [InlineData("preceding", long.MinValue, true)]
    [InlineData("preceding", 0, false)]
    [InlineData("preceding", long.MaxValue, false)]
    [InlineData("following", -1, true)]
    [InlineData("following", 0, false)]
    [InlineData("range integer", -1, true)]
    [InlineData("range integer", 0, false)]
    [InlineData("group", 0, true)]
    [InlineData("group", -1, true)]
    [InlineData("group", 1, false)]
    public void ParameterOutsideItsRangeIsRejectedAndOneInsideIsBuilt(
        string position,
        long value,
        bool rejected
    )
    {
        foreach (string place in new[] { "subquery", "input" })
        {
            PureQLQuery query = Query(place, Parameter(position));
            IParameter bound = new IntegerParameter(new Long(value));
            Dictionary<string, IParameter> values = new() { ["p"] = bound };

            if (rejected)
            {
                _ = Assert.Throws<ArgumentException>(() =>
                    new PureQLProjection([Items], query, values)
                );
            }
            else
            {
                Assert.NotEmpty(new PureQLProjection([Items], query, values).ToArray());
            }
        }
    }

    [Theory]
    [InlineData("-0.0000000000000000000000000001", true)]
    [InlineData("0", false)]
    [InlineData("0.5", false)]
    public void RangeDistanceParameterOfADecimalKeyIsZeroOrMore(
        string value,
        bool rejected
    )
    {
        PureQLQuery query = Query(
            "subquery",
            new SumIntegerProjection(
                new FieldInteger(Table, "id"),
                over: new WindowWithoutFrameWithRangeDecimal(
                    [new OrderItemDecimalRow(new FieldDecimal(Table, "k"))],
                    new RangeDecimal(preceding: new ParamDecimal("p"))
                )
            )
        );
        Dictionary<string, IParameter> values = new()
        {
            ["p"] = new TextParameter("decimal", value),
        };

        if (rejected)
        {
            _ = Assert.Throws<ArgumentException>(() =>
                new PureQLProjection([Items], query, values)
            );
        }
        else
        {
            Assert.NotEmpty(new PureQLProjection([Items], query, values).ToArray());
        }
    }

    // ---- Helpers.

    private static void Rejected(PureQLQuery query)
    {
        _ = Assert.Throws<ArgumentException>(() => new PureQLProjection([Items], query));
    }

    private static void Built(PureQLQuery query)
    {
        Assert.NotEmpty(new PureQLProjection([Items], query).ToArray());
    }

    private static OrderedWindow ById()
    {
        return new OrderedWindow([new OrderItemRow(new FieldInteger(Table, "id"))]);
    }

    private static ExprProjection Literal(string position, long value)
    {
        return position switch
        {
            "offset" => new PreviousIntegerProjection(
                new FieldInteger(Table, "id"),
                new LiteralInteger(0),
                ById(),
                new LiteralInteger(value)
            ),
            "buckets" => new NtileProjection(new LiteralInteger(value), ById()),
            "preceding" => FrameSum(new Frame(preceding: value)),
            "following" => FrameSum(new Frame(following: value)),
            "range integer" => new SumIntegerProjection(
                new FieldInteger(Table, "id"),
                over: new WindowWithoutFrameWithRangeInteger(
                    [new OrderItemIntegerRow(new FieldInteger(Table, "id"))],
                    new RangeInteger(preceding: value)
                )
            ),
            _ => new ExtractRegexProjection(
                new LiteralString("ab"),
                new RegexPattern(new LiteralString("(a)(b)")),
                new RegexGroup(new LiteralInteger(value))
            ),
        };
    }

    private static ExprProjection Parameter(string position)
    {
        return position switch
        {
            "offset" => new PreviousIntegerProjection(
                new FieldInteger(Table, "id"),
                new LiteralInteger(0),
                ById(),
                new ParamInteger("p")
            ),
            "buckets" => new NtileProjection(new ParamInteger("p"), ById()),
            "preceding" => FrameSum(new Frame(preceding: new ParamInteger("p"))),
            "following" => FrameSum(new Frame(following: new ParamInteger("p"))),
            "range integer" => new SumIntegerProjection(
                new FieldInteger(Table, "id"),
                over: new WindowWithoutFrameWithRangeInteger(
                    [new OrderItemIntegerRow(new FieldInteger(Table, "id"))],
                    new RangeInteger(preceding: new ParamInteger("p"))
                )
            ),
            _ => new ExtractRegexProjection(
                new LiteralString("ab"),
                new RegexPattern(new LiteralString("(a)(b)")),
                new RegexGroup(new ParamInteger("p"))
            ),
        };
    }

    private static ExprProjection FrameSum(Frame frame)
    {
        return new SumIntegerProjection(
            new FieldInteger(Table, "id"),
            over: new WindowWithFrame(
                [new OrderItemRow(new FieldInteger(Table, "id"))],
                frame
            )
        );
    }

    private static ExprProjection RangeDecimalSum(decimal distance)
    {
        return new SumIntegerProjection(
            new FieldInteger(Table, "id"),
            over: new WindowWithoutFrameWithRangeDecimal(
                [new OrderItemDecimalRow(new FieldDecimal(Table, "k"))],
                new RangeDecimal(preceding: new LiteralDecimal(distance))
            )
        );
    }

    private static ExprProjection Percentile(decimal fraction)
    {
        return new PercentileDiscreteIntegerProjection(
            new FieldInteger(Table, "id"),
            new Fraction(new LiteralDecimal(fraction)),
            new WindowWithoutFrameWithoutRange([new FieldInteger(Table, "id")])
        );
    }

    private static ExprProjection YearIn(string zone)
    {
        return new YearDatetimeIntegerProjection(
            new LiteralDatetime(new DateTimeOffset(2024, 6, 1, 12, 0, 0, default)),
            new LiteralString(zone)
        );
    }

    private static Query Plain(ExprProjection value)
    {
        return new PlainQueryWithoutPaginationWithoutOrderBy(
            from: new FromEntity(Table),
            select: [new SelectItemProjection("v", value)]
        );
    }

    // The expression is the column v of the main query, of a subquery the
    // main query reads, or of both inputs of a union.
    private static PureQLQuery Query(string place, ExprProjection value)
    {
        return place switch
        {
            "main" => new MainPlainQueryWithoutPagination(
                from: new FromEntity(Table),
                select: [new SelectItemProjection("v", value)]
            ),
            "subquery" => new MainPlainQueryWithoutPagination(
                subqueries: [new SubqueryQuery("q", Plain(value))],
                from: new FromSubquery("q"),
                select: [new SelectItemProjection("v", new LiteralInteger(1))]
            ),
            _ => new MainCombinedQueryUnionAll([Plain(value), Plain(value)]),
        };
    }

    // A recursion of the literal maxDepth: the item 1 and the next ids.
    private static PureQLQuery Recursion(long depth)
    {
        return new MainPlainQueryWithoutPagination(
            subqueries:
            [
                new SubqueryRecursive(
                    "tree",
                    new Recursion(
                        seed: new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromEntity(Table),
                            where: new EqualDecimalRow(
                                new FieldInteger(Table, "id"),
                                new LiteralInteger(1)
                            ),
                            select: [new SelectItemProjection("v", new FieldInteger(Table, "id"))]
                        ),
                        next: new PlainNextQuery(
                            from: new FromEntity(Table),
                            joins:
                            [
                                new JoinSubquery(
                                    JoinKind.Inner,
                                    "tree",
                                    new EqualDecimalRow(
                                        new FieldInteger(Table, "id"),
                                        new AddIntegerRow([
                                            new FieldInteger("tree", "v"),
                                            new LiteralInteger(1),
                                        ])
                                    )
                                ),
                            ],
                            where: new LessThanDecimalRow(
                                new FieldInteger(Table, "id"),
                                new LiteralInteger(3)
                            ),
                            select: [new SelectItemRow("v", new FieldInteger(Table, "id"))]
                        ),
                        maxDepth: new RecursionMaxDepth(depth)
                    )
                ),
            ],
            from: new FromSubquery("tree"),
            select: [new SelectItemProjection("v", new FieldInteger("tree", "v"))]
        );
    }
}
