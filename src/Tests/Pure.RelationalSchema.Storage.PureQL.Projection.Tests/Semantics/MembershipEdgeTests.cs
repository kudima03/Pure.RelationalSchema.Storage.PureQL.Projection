using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.GroupExpressions;
using PureQL.CSharp.Model.Keys;
using PureQL.CSharp.Model.Lists;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.ProjectionExpressions;
using PureQL.CSharp.Model.RowExpressions;
using IParameter = Pure.RelationalSchema.Storage.PureQL.Projection.Parameters.Abstractions.Parameter.IParameter;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// in ("Boolean and comparison", "Null semantics", "Ordering and equality"):
// the operand and the list are compared with equal, so decimals compare by
// value, datetimes by instant and strings code point by code point; the result
// is never null, and a null operand is in a list exactly when the list
// holds a null, which only a nullable subquery column can.
public sealed class MembershipEdgeTests
{
    private const string M = "t.main";

    private const string C = "t.codes";

    // Row 1 holds a lower-case string, the decimal 2.50, an instant written
    // with an offset and an upper-case uuid; row 2 values that differ from
    // those; row 3 only nulls.
    private static readonly IStoredSchemaDataSet Main = new InlineTable(
        "t",
        "main",
        ("id", new LongColumnType()),
        ("s", new StringColumnType()),
        ("d", new DoubleColumnType()),
        ("day", new DateColumnType()),
        ("tm", new TimeColumnType()),
        ("at", new DateTimeColumnType()),
        ("u", new UuidColumnType()),
        ("b", new BoolColumnType())
    ).With(
        [
            "1",
            "a",
            "2.50",
            "2024-02-29",
            "10:00:00",
            "2024-03-10T12:00:00+02:00",
            "ABCDEF00-0000-0000-0000-00000000000A",
            "false",
        ],
        [
            "2",
            "A",
            "3",
            "2024-03-01",
            "10:00:01",
            "2024-03-10T12:00:00Z",
            "00000000-0000-0000-0000-000000000001",
            "true",
        ],
        ["3", "", "", "", "", "", "", ""]
    );

    // Four numbers for the subquery tests: 1.0, 2.5, 2 and null.
    private static readonly IStoredSchemaDataSet Numbers = new InlineTable(
        "t",
        "numbers",
        ("id", new LongColumnType()),
        ("n", new DoubleColumnType())
    ).With(["1", "1.0"], ["2", "2.5"], ["3", "2"], ["4", ""]);

    // The codes 1 and 2, written non-null.
    private static readonly IStoredSchemaDataSet Plain = new InlineTable(
        "t",
        "plain",
        ("id", new LongColumnType()),
        ("code", new LongColumnType())
    ).With(["1", "1"], ["2", "2"]);

    // The codes 1, 2 and null.
    private static readonly IStoredSchemaDataSet Codes = new InlineTable(
        "t",
        "codes",
        ("id", new LongColumnType()),
        ("code", new LongColumnType())
    ).With(["1", "1"], ["2", "2"], ["3", ""]);

    // A list literal of each type holds the value of row 1 in another spelling
    // or scale (2.5 for 2.50, 10:00Z for 12:00+02:00, lower case for upper),
    // and none of row 2 and 3: a null is in no list literal.
    [Theory]
    [InlineData("string", "True,False,False")]
    [InlineData("decimal", "True,False,False")]
    [InlineData("integer list for a decimal", "False,True,False")]
    [InlineData("date", "True,False,False")]
    [InlineData("time", "True,False,False")]
    [InlineData("datetime", "True,False,False")]
    [InlineData("uuid", "True,False,False")]
    [InlineData("boolean", "True,False,False")]
    public void ValueIsInAListLiteralOfItsType(string type, string expected)
    {
        ExprProjection expression = type switch
        {
            "string" => new InStringProjection(
                new FieldStringNullable(M, "s"),
                new ListLiteralString(["a", "b"])
            ),
            "decimal" => new InDecimalProjection(
                new FieldDecimalNullable(M, "d"),
                new ListLiteralDecimal([2.5m, 7m])
            ),
            "integer list for a decimal" => new InDecimalProjection(
                new FieldDecimalNullable(M, "d"),
                new ListLiteralInteger([3, 4])
            ),
            "date" => new InDateProjection(
                new FieldDateNullable(M, "day"),
                new ListLiteralDate([new DateOnly(2024, 2, 29)])
            ),
            "time" => new InTimeProjection(
                new FieldTimeNullable(M, "tm"),
                new ListLiteralTime([new TimeOnly(10, 0, 0)])
            ),
            "datetime" => new InDatetimeProjection(
                new FieldDatetimeNullable(M, "at"),
                new ListLiteralDatetime(
                    [new DateTimeOffset(2024, 3, 10, 10, 0, 0, TimeSpan.Zero)]
                )
            ),
            "uuid" => new InUuidProjection(
                new FieldUuidNullable(M, "u"),
                new ListLiteralUuid([Guid.Parse("abcdef00-0000-0000-0000-00000000000a")])
            ),
            "boolean" => new InBooleanProjection(
                new FieldBooleanNullable(M, "b"),
                new ListLiteralBoolean([false])
            ),
            _ => throw new ArgumentException(type),
        };

        Assert.Equal(expected, string.Join(",", Select(Main, M, expression)));
    }

    // Strings are equal code point by code point: "A" is not in ["a"].
    [Fact]
    public void StringMembershipIsCaseSensitive()
    {
        Assert.Equal(
            "False,True,False",
            string.Join(
                ",",
                Select(
                    Main,
                    M,
                    new InStringProjection(
                        new FieldStringNullable(M, "s"),
                        new ListLiteralString(["A"])
                    )
                )
            )
        );
    }

    // "A null value is in a list exactly when the list contains null": the
    // codes hold 1, 2 and null, so a null number is in them, and the result of
    // in is never null, so not(in) is true for a value that is not listed.
    [Fact]
    public void NullIsInANullableSubqueryColumnAndNotInIsNeverNull()
    {
        Assert.Equal(
            "True,False,True,True",
            string.Join(",", InCodes(false, ListOfCodes(true), All()))
        );
        Assert.Equal(
            "False,True,False,False",
            string.Join(",", InCodes(true, ListOfCodes(true), All()))
        );
    }

    // A column declared non-null, holding 1 and 2: a null operand is in no
    // list.
    [Fact]
    public void NullIsNotInASubqueryColumnWithoutANull()
    {
        Assert.Equal(
            "True,False,True,False",
            string.Join(",", InCodes(false, ListOfCodes(false), All(), true))
        );
    }

    // A subquery that returns no row holds nothing, not even null.
    [Fact]
    public void NothingIsInAnEmptySubquery()
    {
        BooleanRow none = new EqualDecimalRow(
            new FieldInteger(C, "id"),
            new LiteralInteger(0)
        );

        Assert.Equal(
            "False,False,False,False",
            string.Join(",", InCodes(false, ListOfCodes(true), none))
        );
        Assert.Equal(
            "True,True,True,True",
            string.Join(",", InCodes(true, ListOfCodes(true), none))
        );
    }

    // where reads in as a condition, a null operand with a null in the list
    // included.
    [Fact]
    public void WhereKeepsTheRowsWhoseValueIsInTheSubquery()
    {
        PureQLProjection projection = new(
            [Numbers, Codes],
            new MainPlainQueryWithoutPagination(
                subqueries: [CodesSubquery(All())],
                from: new FromEntity("t.numbers"),
                where: new InDecimalRow(
                    new FieldDecimalNullable("t.numbers", "n"),
                    new ListSubqueryColumnIntegerNullable("codes", "code")
                ),
                select: [new SelectItemProjection("id", new FieldInteger("t.numbers", "id"))]
            )
        );

        Assert.Equal(["1", "3", "4"], ResultColumn.Texts(projection, "id"));
    }

    // join.on reads in too: only the rows whose number is 1 or 2 (ids 1 and 3;
    // 2.5 and the null are not listed) pair, each with all four rows.
    [Fact]
    public void JoinOnAListLiteralKeepsTheValuesInIt()
    {
        PureQLProjection projection = new(
            [Numbers],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity("t.numbers", "a"),
                joins:
                [
                    new JoinEntity(
                        JoinKind.Inner,
                        "t.numbers",
                        new InDecimalRow(
                            new FieldDecimalNullable("a", "n"),
                            new ListLiteralDecimal([1m, 2m])
                        ),
                        "b"
                    ),
                ],
                select:
                [
                    new SelectItemProjection("a", new FieldInteger("a", "id")),
                    new SelectItemProjection("b", new FieldInteger("b", "id")),
                ]
            )
        );

        Assert.Equal(
            ["1", "1", "1", "1", "3", "3", "3", "3"],
            ResultColumn.Texts(projection, "a").Order(StringComparer.Ordinal)
        );
    }

    // Group context: having keeps the groups whose key is in the list. The
    // keys are 1 (1.0), 2.5, 2 and null; the null key is in no literal list.
    [Fact]
    public void HavingKeepsTheGroupsWhoseKeyIsInTheList()
    {
        PureQLProjection projection = new(
            [Numbers],
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity("t.numbers"),
                groupBy: [new GroupKey("k", new FieldDecimalNullable("t.numbers", "n"))],
                having: new InDecimalGroup(
                    new KeyDecimalNullable("k"),
                    new ListLiteralInteger([1, 2])
                ),
                select: [new SelectItemGroup("k", new KeyDecimalNullable("k"))]
            )
        );

        Assert.Equal(
            ["1", "2"],
            ResultColumn.Texts(projection, "k").Order(StringComparer.Ordinal)
        );
    }

    // A list parameter of datetimes compares instants; its items are UTC.
    [Fact]
    public void DatetimeIsInAListParameterByInstant()
    {
        PureQLProjection projection = new(
            [Main],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(M),
                select:
                [
                    new SelectItemProjection(
                        "v",
                        new InDatetimeProjection(
                            new FieldDatetimeNullable(M, "at"),
                            new ListParamDatetime("l")
                        )
                    ),
                ]
            ),
            new Dictionary<string, IParameter>
            {
                ["l"] = new TextListParameter(
                    "datetimeList",
                    new TextParameter("datetime", "2024-03-10T12:00:00Z"),
                    new TextParameter("datetime", "2024-03-10T09:00:00Z")
                ),
            }
        );

        Assert.Equal(
            "False,True,False",
            string.Join(",", ResultColumn.Texts(projection, "v"))
        );
    }

    private static BooleanRow All()
    {
        return new GreaterThanDecimalRow(new FieldInteger(C, "id"), new LiteralInteger(0));
    }

    private static ListDecimal ListOfCodes(bool nullable)
    {
        return nullable
            ? new ListSubqueryColumnIntegerNullable("codes", "code")
            : new ListSubqueryColumnInteger("codes", "code");
    }

    private static SubqueryQuery CodesSubquery(BooleanRow where, bool plain = false)
    {
        string entity = plain ? "t.plain" : C;
        BooleanRow? filter = null;
        if (!plain)
        {
            filter = where;
        }

        SelectItemProjection column = new(
            "code",
            plain ? new FieldInteger(entity, "code") : new FieldIntegerNullable(entity, "code")
        );
        return new SubqueryQuery(
            "codes",
            new PlainQueryWithoutPaginationWithoutOrderBy(
                from: new FromEntity(entity),
                where: filter,
                select: [column]
            )
        );
    }

    // in (or not in) the subquery column for the numbers 1.0, 2.5, 2, null.
    private static IReadOnlyList<string> InCodes(
        bool negated,
        ListDecimal list,
        BooleanRow subqueryWhere,
        bool plain = false
    )
    {
        InDecimalProjection member = new(new FieldDecimalNullable("t.numbers", "n"), list);
        ExprProjection expression = member;
        if (negated)
        {
            expression = new NotProjection(member);
        }

        PureQLProjection projection = new(
            [Numbers, Codes, Plain],
            new MainPlainQueryWithoutPagination(
                subqueries: [CodesSubquery(subqueryWhere, plain)],
                from: new FromEntity("t.numbers"),
                select:
                [
                    new SelectItemProjection("v", expression),
                ]
            )
        );

        return ResultColumn.Texts(projection, "v");
    }

    private static IReadOnlyList<string> Select(
        IStoredSchemaDataSet data,
        string entity,
        ExprProjection expression
    )
    {
        PureQLProjection projection = new(
            [data],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(entity),
                select: [new SelectItemProjection("v", expression)]
            )
        );

        return ResultColumn.Texts(projection, "v");
    }
}
