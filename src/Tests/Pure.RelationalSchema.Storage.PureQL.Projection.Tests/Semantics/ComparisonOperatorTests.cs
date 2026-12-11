using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.GroupExpressions;
using PureQL.CSharp.Model.Keys;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.Parameters;
using PureQL.CSharp.Model.ProjectionExpressions;
using PureQL.CSharp.Model.RowExpressions;
using PureQL.CSharp.Model.TotalExpressions;
using IParameter = Pure.RelationalSchema.Storage.PureQL.Projection.Parameters.Abstractions.Parameter.IParameter;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Semantics;

// equal, notEqual and the four ordering comparisons for every type, each
// expected value derived from the specification ("Null semantics",
// "Ordering and equality", "Implicit conversions"): values compare by the
// order of their type; one null operand makes equal and every ordering
// comparison false; two nulls are equal, so they are also at least and at
// most each other. An outcome is written as six letters, T or F, for equal,
// notEqual, lessThan, lessThanOrEqual, greaterThan and greaterThanOrEqual.
public sealed class ComparisonOperatorTests
{
    private const string Less = "FTTTFF";

    private const string Same = "TFFTFT";

    private const string More = "FTFFTT";

    private const string OneNull = "FTFFFF";

    private const string T = "t.pairs";

    private static readonly string[] Names = ["eq", "ne", "lt", "le", "gt", "ge"];

    // The pair of each type that is the same value, some written in two ways:
    // a decimal with another scale, a datetime with another offset, a uuid in
    // upper case.
    private static readonly (string Left, string Right)[] Equal =
    [
        ("-3", "-3"),
        ("2.50", "2.5"),
        ("abc", "abc"),
        ("true", "true"),
        ("2024-02-29", "2024-02-29"),
        ("10:00:00", "10:00:00"),
        ("2024-03-10T12:00:00+02:00", "2024-03-10T10:00:00Z"),
        ("ABCDEF00-0000-0000-0000-00000000000A", "abcdef00-0000-0000-0000-00000000000a"),
    ];

    // Row 1 holds a left value below the right one, row 2 the same value on
    // both sides, row 3 a left value above the right one, rows 4 and 5 a null
    // on the left and on the right, row 6 two nulls. The first datetime pair
    // is 23:30 and 23:45 UTC, although the left one reads later; the uuid
    // pairs differ where a signed comparison of their parts would turn.
    private static readonly IStoredSchemaDataSet Pairs = new InlineTable(
        "t",
        "pairs",
        ("id", new LongColumnType()),
        ("li", new LongColumnType()),
        ("ri", new LongColumnType()),
        ("ld", new DoubleColumnType()),
        ("rd", new DoubleColumnType()),
        ("ls", new StringColumnType()),
        ("rs", new StringColumnType()),
        ("lb", new BoolColumnType()),
        ("rb", new BoolColumnType()),
        ("lday", new DateColumnType()),
        ("rday", new DateColumnType()),
        ("ltime", new TimeColumnType()),
        ("rtime", new TimeColumnType()),
        ("lat", new DateTimeColumnType()),
        ("rat", new DateTimeColumnType()),
        ("lu", new UuidColumnType()),
        ("ru", new UuidColumnType())
    ).With(
        Row(
            "1",
            ("1", "2"),
            ("1.5", "1.50000001"),
            ("ab", "abc"),
            ("false", "true"),
            ("2024-02-28", "2024-02-29"),
            ("09:59:59", "10:00:00"),
            ("2024-01-01T00:30:00+01:00", "2023-12-31T23:45:00Z"),
            ("7fffffff-ffff-ffff-ffff-ffffffffffff", "80000000-0000-0000-0000-000000000000")
        ),
        Row("2", Equal),
        Row(
            "3",
            ("5", "-7"),
            ("-0.1", "-0.2"),
            ("b", "abc"),
            ("true", "false"),
            ("2025-01-01", "2024-12-31"),
            ("10:00:00.000001", "10:00:00"),
            ("2024-03-10T10:00:01Z", "2024-03-10T10:00:00Z"),
            ("00000000-0000-0000-0000-000000000100", "00000000-0000-0000-0000-0000000000ff")
        ),
        Row("4", [.. Equal.Select(pair => ("", pair.Right))]),
        Row("5", [.. Equal.Select(pair => (pair.Left, ""))]),
        Row("6", [.. Equal.Select(pair => ("", ""))])
    );

    private static readonly IStoredSchemaDataSet One = new InlineTable(
        "t",
        "one",
        ("id", new LongColumnType())
    ).With(["1"]);

    // "Ordering and equality": the table of the orders and the table of the
    // comparisons with null, over stored values of every type.
    [Theory]
    [InlineData("integer")]
    [InlineData("decimal")]
    [InlineData("string")]
    [InlineData("boolean")]
    [InlineData("date")]
    [InlineData("time")]
    [InlineData("datetime")]
    [InlineData("uuid")]
    public void StoredValuesCompareByTheOrderOfTheirType(string type)
    {
        Assert.Equal(
            [Less, Same, More, OneNull, OneNull, Same],
            Outcomes(Pairs, T, Stored(type))
        );
    }

    // "Implicit conversions": integer and decimal values meet in equal and the
    // comparisons, and "Ordering and equality": they compare by numeric value,
    // which no binary floating point number holds for the largest integers or
    // for tenths.
    [Theory]
    [InlineData("2 and 2.0", Same)]
    [InlineData("0 and 1e-28", Less)]
    [InlineData("1 and 1.000000000000000000000000001", Less)]
    [InlineData("greatest integer and it plus a half", Less)]
    [InlineData("least integer and it minus a half", More)]
    [InlineData("greatest integer and the one below it", More)]
    [InlineData("0.1 + 0.2 and 0.3", Same)]
    [InlineData("10 / 4 and 2.5", Same)]
    [InlineData("integer parameter 3 and decimal parameter 3.5", Less)]
    [InlineData("decimal parameter 3 and 3", Same)]
    public void IntegerAndDecimalCompareByNumericValue(string example, string expected)
    {
        ExprProjection[] operators = example switch
        {
            "2 and 2.0" => Numbers(new LiteralInteger(2), new LiteralDecimal(2.0m)),
            "0 and 1e-28" => Numbers(
                new LiteralInteger(0),
                new LiteralDecimal(0.0000000000000000000000000001m)
            ),
            "1 and 1.000000000000000000000000001" => Numbers(
                new LiteralInteger(1),
                new LiteralDecimal(1.000000000000000000000000001m)
            ),
            "greatest integer and it plus a half" => Numbers(
                new LiteralInteger(long.MaxValue),
                new LiteralDecimal(9223372036854775807.5m)
            ),
            "least integer and it minus a half" => Numbers(
                new LiteralInteger(long.MinValue),
                new LiteralDecimal(-9223372036854775808.5m)
            ),
            "greatest integer and the one below it" => Numbers(
                new LiteralInteger(long.MaxValue),
                new LiteralInteger(long.MaxValue - 1)
            ),
            "0.1 + 0.2 and 0.3" => Numbers(
                new AddDecimalProjection([
                    new LiteralDecimal(0.1m),
                    new LiteralDecimal(0.2m),
                ]),
                new LiteralDecimal(0.3m)
            ),
            "10 / 4 and 2.5" => Numbers(
                new DivideDecimalProjection([
                    new LiteralInteger(10),
                    new LiteralInteger(4),
                ]),
                new LiteralDecimal(2.5m)
            ),
            "integer parameter 3 and decimal parameter 3.5" => Numbers(
                new ParamInteger("whole"),
                new ParamDecimal("half")
            ),
            "decimal parameter 3 and 3" => Numbers(
                new ParamDecimal("three"),
                new LiteralInteger(3)
            ),
            _ => throw new ArgumentException(example),
        };

        Assert.Equal(
            expected,
            Assert.Single(
                Outcomes(
                    One,
                    "t.one",
                    operators,
                    new Dictionary<string, IParameter>
                    {
                        ["whole"] = new TextParameter("integer", "3"),
                        ["half"] = new TextParameter("decimal", "3.5"),
                        ["three"] = new TextParameter("decimal", "3"),
                    }
                )
            )
        );
    }

    // "Null semantics": null == null is true, an ordering comparison with one
    // null operand is false, and with two it holds exactly when it holds for
    // two equal values. A null is the same whether a literal or a parameter
    // holds it: a null literal against a null parameter, the null parameter
    // against a value, and the value against the null literal.
    [Theory]
    [InlineData("integer")]
    [InlineData("decimal")]
    [InlineData("string")]
    [InlineData("boolean")]
    [InlineData("date")]
    [InlineData("time")]
    [InlineData("datetime")]
    [InlineData("uuid")]
    public void NullLiteralsAndNullParametersCompareAsNulls(string type)
    {
        Dictionary<string, IParameter> parameters = new()
        {
            ["p"] = new TextParameter(new TextParameterType(type, true), ""),
        };

        Assert.Equal(
            [Same, OneNull, OneNull],
            [
                Assert.Single(Outcomes(One, "t.one", Nulls(type, 0, 1), parameters)),
                Assert.Single(Outcomes(One, "t.one", Nulls(type, 1, 2), parameters)),
                Assert.Single(Outcomes(One, "t.one", Nulls(type, 2, 0), parameters)),
            ]
        );
    }

    // "Ordering and equality": a string is its code points, so nothing is
    // trimmed, padded, folded or read as a number, and the empty string is a
    // value, not null.
    [Theory]
    [InlineData("a", "a ", Less)]
    [InlineData("a", "A", More)]
    [InlineData("", "a", Less)]
    [InlineData("", "", Same)]
    [InlineData("10", "9", Less)]
    [InlineData("", null, OneNull)]
    [InlineData(null, "", OneNull)]
    public void StringsCompareAsTheyAreWritten(string? left, string? right, string expected)
    {
        Assert.Equal(
            expected,
            Assert.Single(Outcomes(One, "t.one", Strings(Text(left), Text(right))))
        );
    }

    // "Ordering and equality": a datetime is an instant, so 12:00 at +02:00 is
    // 10:00 at UTC and 00:30 at +01:00 comes before 23:45 UTC of the day
    // before.
    [Fact]
    public void DatetimeLiteralsCompareByInstant()
    {
        LiteralDatetime noon = new(
            new DateTimeOffset(2024, 3, 10, 12, 0, 0, TimeSpan.FromHours(2))
        );
        LiteralDatetime ten = new(new DateTimeOffset(2024, 3, 10, 10, 0, 0, TimeSpan.Zero));
        LiteralDatetime early = new(
            new DateTimeOffset(2024, 1, 1, 0, 30, 0, TimeSpan.FromHours(1))
        );
        LiteralDatetime late = new(
            new DateTimeOffset(2023, 12, 31, 23, 45, 0, TimeSpan.Zero)
        );

        Assert.Equal(
            [Same, Less],
            [
                Assert.Single(Outcomes(One, "t.one", Datetimes(noon, ten))),
                Assert.Single(Outcomes(One, "t.one", Datetimes(early, late))),
            ]
        );
    }

    // "Ordering and equality": an inclusive bound that is itself null keeps
    // the rows whose value is null, and an exclusive one keeps none; a bound
    // that is a value keeps no row without a value.
    [Theory]
    [InlineData(null, true, "4,6")]
    [InlineData(null, false, "")]
    [InlineData("1", true, "1,2,5")]
    [InlineData("1", false, "2,5")]
    public void BoundThatIsNullKeepsTheRowsWithoutAValueOnlyWhenInclusive(
        string? bound,
        bool inclusive,
        string kept
    )
    {
        FieldIntegerNullable value = new(T, "li");
        ParamIntegerNullable limit = new("limit");
        PureQLProjection projection = new(
            [Pairs],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(T),
                where: inclusive
                    ? new LessThanOrEqualDecimalRow(value, limit)
                    : new LessThanDecimalRow(value, limit),
                select: [new SelectItemProjection("id", new FieldInteger(T, "id"))]
            ),
            new Dictionary<string, IParameter>
            {
                ["limit"] = bound is null
                    ? new TextParameter(new TextParameterType("integer", true), "")
                    : new TextParameter("integer", bound),
            }
        );

        Assert.Equal(kept, string.Join(",", ResultColumn.Texts(projection, "id")));
    }

    // "Null semantics": the comparisons hold "in every clause, join.on
    // included", so a join on greaterThanOrEqual or on equal pairs the rows
    // whose keys are both null, and on greaterThan it does not. Left keys by
    // id: 1, -3, 5, null, -3, null; right keys: 2, -3, -7, -3, null, null.
    [Theory]
    [InlineData("ge", "1-2,1-3,1-4,2-2,2-3,2-4,3-1,3-2,3-3,3-4,4-5,4-6,5-2,5-3,5-4,6-5,6-6")]
    [InlineData("gt", "1-2,1-3,1-4,2-3,3-1,3-2,3-3,3-4,5-3")]
    [InlineData("eq", "2-2,2-4,4-5,4-6,5-2,5-4,6-5,6-6")]
    [InlineData("ne", "1-1,1-2,1-3,1-4,1-5,1-6,2-1,2-3,2-5,2-6,3-1,3-2,3-3,3-4,3-5,"
        + "3-6,4-1,4-2,4-3,4-4,5-1,5-3,5-5,5-6,6-1,6-2,6-3,6-4")]
    public void JoinOnComparesNullKeysAsEveryOtherClauseDoes(string on, string pairs)
    {
        FieldIntegerNullable left = new("a", "li");
        FieldIntegerNullable right = new("b", "ri");
        BooleanRow condition = on switch
        {
            "ge" => new GreaterThanOrEqualDecimalRow(left, right),
            "gt" => new GreaterThanDecimalRow(left, right),
            "eq" => new EqualDecimalRow(left, right),
            "ne" => new NotEqualDecimalRow(left, right),
            _ => throw new ArgumentException(on),
        };
        PureQLProjection projection = new(
            [Pairs],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(T, "a"),
                joins: [new JoinEntity(JoinKind.Inner, T, condition, "b")],
                select:
                [
                    new SelectItemProjection("a", new FieldInteger("a", "id")),
                    new SelectItemProjection("b", new FieldInteger("b", "id")),
                ]
            )
        );

        Assert.Equal(
            pairs,
            string.Join(
                ",",
                projection
                    .ToList()
                    .Select(row => $"{Cell(row, "a")}-{Cell(row, "b")}")
                    .Order(StringComparer.Ordinal)
            )
        );
    }

    // "Null semantics" in the group context: a group key that is null is at
    // least an aggregate that is null. The keys are 1, -3, 5 and null; the
    // least right value below -5 of their groups is null, null, -7 and null.
    [Fact]
    public void HavingComparesANullGroupKeyWithANullAggregate()
    {
        PureQLProjection projection = new(
            [Pairs],
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity(T),
                groupBy: [new GroupKey("k", new FieldIntegerNullable(T, "li"))],
                having: new GreaterThanOrEqualDecimalGroup(
                    new KeyIntegerNullable("k"),
                    new MinIntegerNullableGroup(
                        new FieldIntegerNullable(T, "ri"),
                        new LessThanDecimalRow(
                            new FieldIntegerNullable(T, "ri"),
                            new LiteralInteger(-5)
                        )
                    )
                ),
                select: [new SelectItemGroup("k", new KeyIntegerNullable("k"))]
            )
        );

        Assert.Equal(
            ["", "5"],
            ResultColumn.Texts(projection, "k").Order(StringComparer.Ordinal)
        );
    }

    // "Null": an aggregate of a total query can be null, since the query
    // returns its row even over no rows; two such nulls are equal, at least
    // and at most each other, and neither is above the other.
    [Fact]
    public void TotalQueryOverNoRowsComparesItsNullAggregatesAsEqual()
    {
        MaxIntegerNullableTotal left = new(new FieldIntegerNullable(T, "li"));
        MaxIntegerNullableTotal right = new(new FieldIntegerNullable(T, "ri"));
        PureQLProjection projection = new(
            [Pairs],
            new MainTotalQuery(
                from: new FromEntity(T),
                where: new EqualDecimalRow(
                    new FieldInteger(T, "id"),
                    new LiteralInteger(0)
                ),
                aggregate:
                [
                    new SelectItemTotal("eq", new EqualDecimalTotal(left, right)),
                    new SelectItemTotal("ne", new NotEqualDecimalTotal(left, right)),
                    new SelectItemTotal("lt", new LessThanDecimalTotal(left, right)),
                    new SelectItemTotal(
                        "le",
                        new LessThanOrEqualDecimalTotal(left, right)
                    ),
                    new SelectItemTotal("gt", new GreaterThanDecimalTotal(left, right)),
                    new SelectItemTotal(
                        "ge",
                        new GreaterThanOrEqualDecimalTotal(left, right)
                    ),
                ]
            )
        );

        Assert.Equal(Same, Letters(Assert.Single(projection.ToList())));
    }

    private static string[] Row(string id, params (string Left, string Right)[] pairs)
    {
        return [id, .. pairs.SelectMany(pair => new[] { pair.Left, pair.Right })];
    }

    private static ExprProjection[] Stored(string type)
    {
        return type switch
        {
            "integer" => Numbers(
                new FieldIntegerNullable(T, "li"),
                new FieldIntegerNullable(T, "ri")
            ),
            "decimal" => Numbers(
                new FieldDecimalNullable(T, "ld"),
                new FieldDecimalNullable(T, "rd")
            ),
            "string" => Strings(
                new FieldStringNullable(T, "ls"),
                new FieldStringNullable(T, "rs")
            ),
            "boolean" => Booleans(
                new FieldBooleanNullable(T, "lb"),
                new FieldBooleanNullable(T, "rb")
            ),
            "date" => Dates(
                new FieldDateNullable(T, "lday"),
                new FieldDateNullable(T, "rday")
            ),
            "time" => Times(
                new FieldTimeNullable(T, "ltime"),
                new FieldTimeNullable(T, "rtime")
            ),
            "datetime" => Datetimes(
                new FieldDatetimeNullable(T, "lat"),
                new FieldDatetimeNullable(T, "rat")
            ),
            "uuid" => Uuids(
                new FieldUuidNullable(T, "lu"),
                new FieldUuidNullable(T, "ru")
            ),
            _ => throw new ArgumentException(type),
        };
    }

    // The operators over two of three operands of a type: a null literal, a
    // null parameter and a value.
    private static ExprProjection[] Nulls(string type, int left, int right)
    {
        switch (type)
        {
            case "integer":
            {
                DecimalNullableProjection[] operands =
                [
                    new LiteralIntegerNullable(),
                    new ParamIntegerNullable("p"),
                    new LiteralInteger(7),
                ];

                return Numbers(operands[left], operands[right]);
            }
            case "decimal":
            {
                DecimalNullableProjection[] operands =
                [
                    new LiteralDecimalNullable(),
                    new ParamDecimalNullable("p"),
                    new LiteralDecimal(7.5m),
                ];

                return Numbers(operands[left], operands[right]);
            }
            case "string":
            {
                StringNullableProjection[] operands =
                [
                    new LiteralStringNullable(),
                    new ParamStringNullable("p"),
                    new LiteralString("a"),
                ];

                return Strings(operands[left], operands[right]);
            }
            case "boolean":
            {
                BooleanNullableProjection[] operands =
                [
                    new LiteralBooleanNullable(),
                    new ParamBooleanNullable("p"),
                    new LiteralBoolean(false),
                ];

                return Booleans(operands[left], operands[right]);
            }
            case "date":
            {
                DateNullableProjection[] operands =
                [
                    new LiteralDateNullable(),
                    new ParamDateNullable("p"),
                    new LiteralDate(new DateOnly(2024, 2, 29)),
                ];

                return Dates(operands[left], operands[right]);
            }
            case "time":
            {
                TimeNullableProjection[] operands =
                [
                    new LiteralTimeNullable(),
                    new ParamTimeNullable("p"),
                    new LiteralTime(new TimeOnly(0, 0, 0)),
                ];

                return Times(operands[left], operands[right]);
            }
            case "datetime":
            {
                DatetimeNullableProjection[] operands =
                [
                    new LiteralDatetimeNullable(),
                    new ParamDatetimeNullable("p"),
                    new LiteralDatetime(
                        new DateTimeOffset(2024, 3, 10, 10, 0, 0, TimeSpan.Zero)
                    ),
                ];

                return Datetimes(operands[left], operands[right]);
            }
            case "uuid":
            {
                UuidNullableProjection[] operands =
                [
                    new LiteralUuidNullable(),
                    new ParamUuidNullable("p"),
                    new LiteralUuid(Guid.Empty),
                ];

                return Uuids(operands[left], operands[right]);
            }
            default:
                throw new ArgumentException(type);
        }
    }

    private static StringNullableProjection Text(string? text)
    {
        return text is null ? new LiteralStringNullable() : new LiteralString(text);
    }

    private static ExprProjection[] Numbers(
        DecimalNullableProjection left,
        DecimalNullableProjection right
    )
    {
        return
        [
            new EqualDecimalProjection(left, right),
            new NotEqualDecimalProjection(left, right),
            new LessThanDecimalProjection(left, right),
            new LessThanOrEqualDecimalProjection(left, right),
            new GreaterThanDecimalProjection(left, right),
            new GreaterThanOrEqualDecimalProjection(left, right),
        ];
    }

    private static ExprProjection[] Strings(
        StringNullableProjection left,
        StringNullableProjection right
    )
    {
        return
        [
            new EqualStringProjection(left, right),
            new NotEqualStringProjection(left, right),
            new LessThanStringProjection(left, right),
            new LessThanOrEqualStringProjection(left, right),
            new GreaterThanStringProjection(left, right),
            new GreaterThanOrEqualStringProjection(left, right),
        ];
    }

    private static ExprProjection[] Booleans(
        BooleanNullableProjection left,
        BooleanNullableProjection right
    )
    {
        return
        [
            new EqualBooleanProjection(left, right),
            new NotEqualBooleanProjection(left, right),
            new LessThanBooleanProjection(left, right),
            new LessThanOrEqualBooleanProjection(left, right),
            new GreaterThanBooleanProjection(left, right),
            new GreaterThanOrEqualBooleanProjection(left, right),
        ];
    }

    private static ExprProjection[] Dates(
        DateNullableProjection left,
        DateNullableProjection right
    )
    {
        return
        [
            new EqualDateProjection(left, right),
            new NotEqualDateProjection(left, right),
            new LessThanDateProjection(left, right),
            new LessThanOrEqualDateProjection(left, right),
            new GreaterThanDateProjection(left, right),
            new GreaterThanOrEqualDateProjection(left, right),
        ];
    }

    private static ExprProjection[] Times(
        TimeNullableProjection left,
        TimeNullableProjection right
    )
    {
        return
        [
            new EqualTimeProjection(left, right),
            new NotEqualTimeProjection(left, right),
            new LessThanTimeProjection(left, right),
            new LessThanOrEqualTimeProjection(left, right),
            new GreaterThanTimeProjection(left, right),
            new GreaterThanOrEqualTimeProjection(left, right),
        ];
    }

    private static ExprProjection[] Datetimes(
        DatetimeNullableProjection left,
        DatetimeNullableProjection right
    )
    {
        return
        [
            new EqualDatetimeProjection(left, right),
            new NotEqualDatetimeProjection(left, right),
            new LessThanDatetimeProjection(left, right),
            new LessThanOrEqualDatetimeProjection(left, right),
            new GreaterThanDatetimeProjection(left, right),
            new GreaterThanOrEqualDatetimeProjection(left, right),
        ];
    }

    private static ExprProjection[] Uuids(
        UuidNullableProjection left,
        UuidNullableProjection right
    )
    {
        return
        [
            new EqualUuidProjection(left, right),
            new NotEqualUuidProjection(left, right),
            new LessThanUuidProjection(left, right),
            new LessThanOrEqualUuidProjection(left, right),
            new GreaterThanUuidProjection(left, right),
            new GreaterThanOrEqualUuidProjection(left, right),
        ];
    }

    // The outcome of the six operators for every row of the entity.
    private static IReadOnlyList<string> Outcomes(
        IStoredSchemaDataSet data,
        string entity,
        ExprProjection[] operators,
        IReadOnlyDictionary<string, IParameter>? parameters = null
    )
    {
        MainPlainQueryWithoutPagination query = new(
            from: new FromEntity(entity),
            select:
            [
                .. operators.Select(
                    (expression, index) =>
                        new SelectItemProjection(Names[index], expression)
                ),
            ]
        );
        PureQLProjection projection = parameters is null
            ? new PureQLProjection([data], query)
            : new PureQLProjection([data], query, parameters);

        return [.. projection.ToList().Select(Letters)];
    }

    private static string Letters(IRow row)
    {
        return string.Concat(
            Names.Select(name =>
                Cell(row, name) switch
                {
                    "True" => "T",
                    "False" => "F",
                    string other => $"<{other}>",
                    _ => throw new NotImplementedException(),
                }
            )
        );
    }

    private static string Cell(IRow row, string column)
    {
        return row
            .Cells.Single(cell => cell.Key.Name.TextValue == column)
            .Value.Value.TextValue;
    }
}
