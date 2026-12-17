using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Parameters.Parameter;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.Parameters;
using PureQL.CSharp.Model.RowExpressions;
using IParameter = Pure.RelationalSchema.Storage.PureQL.Projection.Parameters.Abstractions.Parameter.IParameter;
using String = Pure.Primitives.String.String;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// "Time zones, Local time": reading the local time of an instant cannot fail,
// except at the two ends of the range of dates, where a zone ahead of UTC
// moves the last instants past 9999 and one behind it the first instants
// before 0001. where is evaluated for the rows the joins leave, so a part of
// an instant in such a zone, a calendar part or a clock part, written or
// bound, is not evaluated for a row the join drops. In UTC, which moves no
// date, the condition is still evaluated at the scan of its source.
public sealed class ZonedWhereEdgeTests
{
    private const string A = "t.za";

    private const string B = "t.zb";

    // Rows by id: an instant of 2024, the last second of 9999 and the first
    // instant of 0001.
    private static readonly IStoredSchemaDataSet Left = new InlineTable(
        "t",
        "za",
        ("id", new LongColumnType()),
        ("dt", new DateTimeColumnType())
    ).With(
        ["1", "2024-01-01T00:00:00Z"],
        ["2", "9999-12-31T23:59:59Z"],
        ["3", "0001-01-01T00:00:00Z"]
    );

    // Only the id 1: the join drops the rows at the ends of the calendar.
    private static readonly IStoredSchemaDataSet Right = new InlineTable(
        "t",
        "zb",
        ("id", new LongColumnType())
    ).With(["1"]);

    [Theory]
    [InlineData("Asia/Tokyo", "year")]
    [InlineData("Asia/Tokyo", "hour")]
    [InlineData("America/New_York", "year")]
    [InlineData("America/New_York", "hour")]
    [InlineData("UTC", "year")]
    public void PartInALiteralZoneIsNotEvaluatedForARowTheJoinDrops(
        string zone,
        string part
    )
    {
        Assert.Equal(["1"], Ids(Positive(part, new LiteralString(zone))));
    }

    [Theory]
    [InlineData("Asia/Tokyo")]
    [InlineData("America/New_York")]
    [InlineData("UTC")]
    public void PartInAZoneParameterIsNotEvaluatedForARowTheJoinDrops(string zone)
    {
        Assert.Equal(
            ["1"],
            Ids(
                Positive("minute", new ParamString("zone")),
                new Dictionary<string, IParameter>
                {
                    ["zone"] = new StringParameter(new String(zone)),
                }
            )
        );
    }

    // A null zone makes the part null for every instant, which fails for no
    // row: the condition holds for none.
    [Fact]
    public void PartInANullZoneHoldsForNoRow()
    {
        Assert.Empty(
            Ids(
                new GreaterThanOrEqualDecimalRow(
                    new YearDatetimeIntegerNullableRow(
                        new FieldDatetime(A, "dt"),
                        new LiteralStringNullable()
                    ),
                    new LiteralInteger(0)
                )
            )
        );
    }

    // The ends of the calendar are no error in UTC, so the condition is
    // evaluated at the scan, below the join; in a zone that moves a date out
    // of the calendar it is evaluated after the join.
    [Theory]
    [InlineData("UTC", true)]
    [InlineData("Asia/Tokyo", false)]
    [InlineData("America/New_York", false)]
    public void ConditionInAZoneThatKeepsEveryDateIsEvaluatedAtTheScan(
        string zone,
        bool atScan
    )
    {
        string tree = TreeText.Of(
            Projection(Positive("year", new LiteralString(zone))).Expression
        );
        int where = tree.IndexOf(".Where(", StringComparison.Ordinal);
        int join = tree.IndexOf(".Join(", StringComparison.Ordinal);

        Assert.True(where >= 0 && join >= 0, tree);
        Assert.Equal(atScan, where < join);
    }

    // part(a.dt, zone) >= 0, true for every instant whose part is computed.
    private static BooleanRow Positive(string part, StringRow zone)
    {
        FieldDatetime dt = new(A, "dt");
        LiteralInteger zero = new(0);

        return part switch
        {
            "year" => new GreaterThanOrEqualDecimalRow(
                new YearDatetimeIntegerRow(dt, zone),
                zero
            ),
            "hour" => new GreaterThanOrEqualDecimalRow(
                new HourDatetimeIntegerRow(dt, zone),
                zero
            ),
            _ => new GreaterThanOrEqualDecimalRow(
                new MinuteDatetimeIntegerRow(dt, zone),
                zero
            ),
        };
    }

    private static IReadOnlyList<string> Ids(
        BooleanRow where,
        IReadOnlyDictionary<string, IParameter>? parameters = null
    )
    {
        return
        [
            .. ResultColumn
                .Texts(Projection(where, parameters), "id")
                .Order(StringComparer.Ordinal),
        ];
    }

    // The ids of the left table joined to the right one on id, under where.
    private static PureQLProjection Projection(
        BooleanRow where,
        IReadOnlyDictionary<string, IParameter>? parameters = null
    )
    {
        MainPlainQueryWithoutPagination query = new(
            from: new FromEntity(A),
            joins:
            [
                new JoinEntity(
                    JoinKind.Inner,
                    B,
                    new EqualDecimalRow(
                        new FieldInteger(A, "id"),
                        new FieldInteger(B, "id")
                    )
                ),
            ],
            where: where,
            select: [new SelectItemProjection("id", new FieldInteger(A, "id"))]
        );

        return parameters is null
            ? new PureQLProjection([Left, Right], query)
            : new PureQLProjection([Left, Right], query, parameters);
    }
}
