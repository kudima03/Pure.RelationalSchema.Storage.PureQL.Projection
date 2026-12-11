using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.GroupExpressions;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.ProjectionExpressions;
using PureQL.CSharp.Model.RowExpressions;
using PureQL.CSharp.Model.TotalExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Errors;

// The type rules of the Validation table that the interpreter checks and
// the earlier tests leave open: the nullability a field declares after each
// kind of outer join in each clause ("References declare exactly this
// nullability"), the columns of the inputs of every set operation (count,
// aliases, order, types, nullability, combined inputs, a combined subquery)
// and of inline rows. Each rejected query has a twin that is built.
public sealed class ValidationTypeTests
{
    private const string Table = "t.items";

    private static readonly IStoredSchemaDataSet Items = new InlineTable(
        "t",
        "items",
        ("id", new LongColumnType()),
        ("name", new StringColumnType())
    ).With(["1", "a"], ["2", "b"], ["3", "a"]);

    // ---- Outer joins: "the joined source for left, every earlier source for
    // right, both for full" are nullable after the join.

    public static TheoryData<string, string, string> OptionalSides
    {
        get
        {
            TheoryData<string, string, string> data = [];
            foreach (
                string place in new[]
                {
                    "where",
                    "select",
                    "order by",
                    "group key",
                    "count predicate",
                    "next join on",
                }
            )
            {
                data.Add("left", "b", place);
                data.Add("right", "a", place);
                data.Add("full", "a", place);
                data.Add("full", "b", place);
            }

            return data;
        }
    }

    public static TheoryData<string, string, string> NonOptionalSides
    {
        get
        {
            TheoryData<string, string, string> data = [];
            foreach (
                string place in new[] { "where", "select", "order by", "next join on" }
            )
            {
                data.Add("left", "a", place);
                data.Add("right", "b", place);
                data.Add("inner", "a", place);
                data.Add("inner", "b", place);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(OptionalSides))]
    public void NonNullFieldOfAnOptionalSideIsRejectedInEveryClauseAfterTheJoin(
        string kind,
        string source,
        string place
    )
    {
        Rejected(Joined(kind, source, place, nullable: false));
    }

    [Theory]
    [MemberData(nameof(OptionalSides))]
    public void NullableFieldOfAnOptionalSideIsBuiltInEveryClauseAfterTheJoin(
        string kind,
        string source,
        string place
    )
    {
        Built(Joined(kind, source, place, nullable: true));
    }

    [Theory]
    [MemberData(nameof(NonOptionalSides))]
    public void NonNullFieldOfASideThatIsNotOptionalIsBuiltInEveryClauseAfterTheJoin(
        string kind,
        string source,
        string place
    )
    {
        Built(Joined(kind, source, place, nullable: false));
    }

    [Fact]
    public void JoinSeesTheRealRowsOfItsOwnSourcesInItsOwnCondition()
    {
        // "A join's own on precedes the join itself": a right join reads the
        // earlier source a non-null in its own on, nullable after it.
        Built(Joined("right", "a", "select", nullable: true));
        Built(
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(Table, "a"),
                joins:
                [
                    new JoinEntity(
                        JoinKind.Right,
                        Table,
                        new EqualDecimalRow(
                            new FieldInteger("a", "id"),
                            new FieldInteger("b", "id")
                        ),
                        "b"
                    ),
                ],
                select: [new SelectItemProjection("v", new FieldInteger("b", "id"))]
            )
        );
    }

    [Fact]
    public void JoinConditionIsNotAffectedByAJoinThatComesAfterIt()
    {
        // "An on is never affected by joins that come after it": the right
        // join of c makes a nullable only from c's on on.
        Built(
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(Table, "a"),
                joins:
                [
                    new JoinEntity(
                        JoinKind.Inner,
                        Table,
                        new EqualDecimalRow(
                            new FieldInteger("a", "id"),
                            new FieldInteger("b", "id")
                        ),
                        "b"
                    ),
                    new JoinEntity(
                        JoinKind.Right,
                        Table,
                        new EqualDecimalRow(
                            new FieldInteger("a", "id"),
                            new FieldInteger("c", "id")
                        ),
                        "c"
                    ),
                ],
                select: [new SelectItemProjection("v", new FieldIntegerNullable("a", "id"))]
            )
        );
        Rejected(
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(Table, "a"),
                joins:
                [
                    new JoinEntity(
                        JoinKind.Right,
                        Table,
                        new EqualDecimalRow(
                            new FieldInteger("a", "id"),
                            new FieldInteger("c", "id")
                        ),
                        "c"
                    ),
                    new JoinEntity(
                        JoinKind.Inner,
                        Table,
                        new EqualDecimalRow(
                            new FieldInteger("a", "id"),
                            new FieldInteger("b", "id")
                        ),
                        "b"
                    ),
                ],
                select: [new SelectItemProjection("v", new FieldInteger("c", "id"))]
            )
        );
    }

    [Fact]
    public void SubqueryColumnOnTheOptionalSideOfALeftJoinIsDeclaredNullable()
    {
        Rejected(JoinedSubquery(nullable: false));
        Built(JoinedSubquery(nullable: true));
    }

    [Fact]
    public void SubqueryColumnNullableByItsOwnLeftJoinIsNullableWhereItIsRead()
    {
        // The subquery selects the optional side of its own left join, so
        // its column is nullable for every reader.
        Query inner = new PlainQueryWithoutPaginationWithoutOrderBy(
            from: new FromEntity(Table, "a"),
            joins:
            [
                new JoinEntity(
                    JoinKind.Left,
                    Table,
                    new EqualDecimalRow(
                        new FieldInteger("a", "id"),
                        new FieldInteger("b", "id")
                    ),
                    "b"
                ),
            ],
            select: [new SelectItemProjection("v", new FieldIntegerNullable("b", "id"))]
        );

        Rejected(Reading(inner, new FieldInteger("q", "v")));
        Built(Reading(inner, new FieldIntegerNullable("q", "v")));
    }

    // ---- Set operations: "the inputs of a set operation have the same
    // column aliases, each once, and the types of each column agree".

    public static TheoryData<string> Operations => ["unionAll", "union", "intersect", "except"];

    [Theory]
    [MemberData(nameof(Operations))]
    public void InputWithAnotherNumberOfColumnsIsRejected(string operation)
    {
        Rejected(Combine(operation, Cols("id", "name"), Cols("id")));
        Rejected(Combine(operation, Cols("id"), Cols("id", "name")));
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public void InputWithAnotherColumnAliasIsRejected(string operation)
    {
        Rejected(Combine(operation, Cols("id", "name"), Cols("id", "title")));
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public void ThirdInputThatDiffersIsRejected(string operation)
    {
        Rejected(Combine(operation, Cols("id"), Cols("id"), Cols("id", "name")));
        Rejected(Combine(operation, Cols("id"), Cols("id"), Cols("other")));
        Rejected(
            Combine(
                operation,
                Cols("id"),
                Cols("id"),
                Named("id", new FieldString(Table, "name"))
            )
        );
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public void ColumnsInAnotherOrderAreMatchedByAliasAndListedAsTheFirstInputDoes(
        string operation
    )
    {
        PureQLProjection projection = new(
            [Items],
            Combine(operation, Cols("id", "name"), Cols("name", "id"))
        );

        Assert.Equal(
            ["id", "name"],
            projection.TableSchema.Columns.Select(c => c.Name.TextValue)
        );
    }

    [Fact]
    public void CombinedInputOfACombinedQueryIsCheckedAgainstTheOthers()
    {
        // (a union b) except c: the inputs of the inner union are one input.
        Rejected(
            new MainCombinedQueryExcept([
                new CombinedQueryUnion([Cols("id"), Cols("id")]),
                Cols("name"),
            ])
        );
        Rejected(
            new MainCombinedQueryExcept([
                new CombinedQueryUnion([Cols("id"), Cols("name")]),
                Cols("id"),
            ])
        );
        Built(
            new MainCombinedQueryUnionAll([
                new CombinedQueryUnion([Cols("id", "name"), Cols("name", "id")]),
                Cols("id", "name"),
            ])
        );
    }

    [Fact]
    public void CombinedQueryOfASubqueryIsCheckedLikeTheMainOne()
    {
        Rejected(Reading(new CombinedQueryUnionAll([Cols("id"), Cols("name")]), Id("q")));
        Built(Reading(new CombinedQueryUnionAll([Cols("id"), Cols("id")]), Id("q")));
    }

    [Fact]
    public void ColumnNullableInOneInputIsNullableForItsReaders()
    {
        // "nullable if it is nullable in any input", whichever input it is.
        foreach (bool nullableFirst in new[] { true, false })
        {
            Query nullable = Named("id", new AsNullableIntegerNullableProjection(new LiteralInteger(1)));
            Query plain = Named("id", new LiteralInteger(2));
            Query union = new CombinedQueryUnionAll(
                nullableFirst ? [nullable, plain] : [plain, nullable]
            );

            Rejected(Reading(union, new FieldInteger("q", "id")));
            Built(Reading(union, new FieldIntegerNullable("q", "id")));
        }
    }

    [Fact]
    public void ColumnOfAnIntegerAndADecimalInputIsADecimalForItsReaders()
    {
        Query union = new CombinedQueryUnionAll([
            Named("id", new LiteralInteger(1)),
            Named("id", new LiteralDecimal(1.5m)),
        ]);

        Rejected(Reading(union, new FieldInteger("q", "id")));
        Built(Reading(union, new FieldDecimal("q", "id")));
    }

    [Fact]
    public void ColumnOfTwoNonNullInputsIsNonNullForItsReaders()
    {
        Query union = new CombinedQueryUnionAll([Cols("id"), Cols("id")]);

        Rejected(Reading(union, new FieldIntegerNullable("q", "id")));
    }

    // ---- Inline rows: "the rows of an inline subquery have the same column
    // aliases, each once, and the types of each column agree".

    [Fact]
    public void InlineRowWithAnotherAliasIsRejected()
    {
        Rejected(
            Inline(
                [[new RowItem("a", new LiteralInteger(1))], [new RowItem("b", new LiteralInteger(2))]],
                "a"
            )
        );
    }

    [Fact]
    public void InlineRowWithAnotherNumberOfCellsIsRejected()
    {
        Rejected(
            Inline(
                [
                    [new RowItem("a", new LiteralInteger(1))],
                    [new RowItem("a", new LiteralInteger(2)), new RowItem("b", new LiteralInteger(3))],
                ],
                "a"
            )
        );
    }

    [Fact]
    public void InlineRowThatGivesAnAliasTwiceIsRejected()
    {
        Rejected(
            Inline(
                [
                    [new RowItem("a", new LiteralInteger(1)), new RowItem("a", new LiteralInteger(2))],
                ],
                "a"
            )
        );
    }

    [Fact]
    public void InlineCellsThatDoNotMeetAreRejected()
    {
        Rejected(
            Inline(
                [
                    [new RowItem("a", new LiteralDate(new DateOnly(2024, 1, 1)))],
                    [
                        new RowItem(
                            "a",
                            new LiteralDatetime(new DateTimeOffset(2024, 1, 1, 0, 0, 0, default))
                        ),
                    ],
                ],
                "a"
            )
        );
        Rejected(
            Inline(
                [
                    [new RowItem("a", new LiteralInteger(1))],
                    [new RowItem("a", new LiteralInteger(2))],
                    [new RowItem("a", new LiteralString("x"))],
                ],
                "a"
            )
        );
    }

    [Fact]
    public void InlineRowsInAnotherOrderOfCellsAreMatchedByAlias()
    {
        Built(
            Inline(
                [
                    [new RowItem("a", new LiteralInteger(1)), new RowItem("b", new LiteralString("x"))],
                    [new RowItem("b", new LiteralString("y")), new RowItem("a", new LiteralInteger(2))],
                ],
                "a"
            )
        );
    }

    [Fact]
    public void InlineColumnOfAnIntegerAndADecimalCellIsADecimal()
    {
        PureQLQuery rows = InlineReading(
            [
                [new RowItem("a", new LiteralInteger(1))],
                [new RowItem("a", new LiteralDecimal(2.5m))],
            ],
            new FieldInteger("r", "a")
        );

        Rejected(rows);
        Built(
            InlineReading(
                [
                    [new RowItem("a", new LiteralInteger(1))],
                    [new RowItem("a", new LiteralDecimal(2.5m))],
                ],
                new FieldDecimal("r", "a")
            )
        );
    }

    [Fact]
    public void InlineColumnWithATypedNullCellIsNullable()
    {
        Rejected(
            InlineReading(
                [
                    [new RowItem("a", new LiteralInteger(1))],
                    [new RowItem("a", new LiteralIntegerNullable())],
                ],
                new FieldInteger("r", "a")
            )
        );
        Built(
            InlineReading(
                [
                    [new RowItem("a", new LiteralInteger(1))],
                    [new RowItem("a", new LiteralIntegerNullable())],
                ],
                new FieldIntegerNullable("r", "a")
            )
        );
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

    private static DecimalNullableRow Row(string source, bool nullable)
    {
        return nullable ? new FieldIntegerNullable(source, "id") : new FieldInteger(source, "id");
    }

    private static ExprProjection Proj(string source, bool nullable)
    {
        return nullable ? new FieldIntegerNullable(source, "id") : new FieldInteger(source, "id");
    }

    private static ExprRow Key(string source, bool nullable)
    {
        return nullable ? new FieldIntegerNullable(source, "id") : new FieldInteger(source, "id");
    }

    private static JoinKind Kind(string kind)
    {
        return kind switch
        {
            "left" => JoinKind.Left,
            "right" => JoinKind.Right,
            "full" => JoinKind.Full,
            _ => JoinKind.Inner,
        };
    }

    // from t.items a <kind> join t.items b on a.id = b.id, then the field id
    // of source declared nullable or not in the place.
    private static PureQLQuery Joined(string kind, string source, string place, bool nullable)
    {
        Join first = new JoinEntity(
            Kind(kind),
            Table,
            new EqualDecimalRow(new FieldInteger("a", "id"), new FieldInteger("b", "id")),
            "b"
        );
        BooleanRow notZero = new NotRow(
            new EqualDecimalRow(Row(source, nullable), new LiteralInteger(0))
        );
        FromEntity from = new(Table, "a");

        return place switch
        {
            "where" => new MainPlainQueryWithoutPagination(
                from: from,
                joins: [first],
                where: notZero,
                select: [new SelectItemProjection("v", new FieldIntegerNullable("a", "id"))]
            ),
            "select" => new MainPlainQueryWithoutPagination(
                from: from,
                joins: [first],
                select: [new SelectItemProjection("v", Proj(source, nullable))]
            ),
            "order by" => new MainPlainQueryWithoutPagination(
                from: from,
                joins: [first],
                select: [new SelectItemProjection("v", new LiteralInteger(1))],
                orderBy: [new OrderItemProjectionExpression(Proj(source, nullable))]
            ),
            "group key" => new MainGroupedQueryWithoutPagination(
                from: from,
                joins: [first],
                groupBy: [new GroupKey("k", Key(source, nullable))],
                select: [new SelectItemGroup("n", new CountGroup())]
            ),
            "count predicate" => new MainTotalQuery(
                from: from,
                joins: [first],
                aggregate: [new SelectItemTotal("n", new CountTotal(notZero))]
            ),
            _ => new MainPlainQueryWithoutPagination(
                from: from,
                joins:
                [
                    first,
                    new JoinEntity(
                        JoinKind.Left,
                        Table,
                        new EqualDecimalRow(
                            new FieldInteger("c", "id"),
                            Row(source, nullable)
                        ),
                        "c"
                    ),
                ],
                select: [new SelectItemProjection("v", new FieldIntegerNullable("a", "id"))]
            ),
        };
    }

    private static PureQLQuery JoinedSubquery(bool nullable)
    {
        return new MainPlainQueryWithoutPagination(
            subqueries:
            [
                new SubqueryQuery(
                    "q",
                    new PlainQueryWithoutPaginationWithoutOrderBy(
                        from: new FromEntity(Table),
                        select: [new SelectItemProjection("id", new FieldInteger(Table, "id"))]
                    )
                ),
            ],
            from: new FromEntity(Table, "a"),
            joins:
            [
                new JoinSubquery(
                    JoinKind.Left,
                    "q",
                    new EqualDecimalRow(
                        new FieldInteger("a", "id"),
                        new FieldInteger("q", "id")
                    )
                ),
            ],
            select: [new SelectItemProjection("v", Proj("q", nullable))]
        );
    }

    private static Query Cols(params string[] aliases)
    {
        return new PlainQueryWithoutPaginationWithoutOrderBy(
            from: new FromEntity(Table),
            select: aliases.Select(a => new SelectItemProjection(
                a,
                a == "name" ? new FieldString(Table, "name") : new FieldInteger(Table, "id")
            ))
        );
    }

    private static Query Named(string alias, ExprProjection value)
    {
        return new PlainQueryWithoutPaginationWithoutOrderBy(
            from: new FromEntity(Table),
            select: [new SelectItemProjection(alias, value)]
        );
    }

    private static PureQLQuery Combine(string operation, params Query[] inputs)
    {
        return operation switch
        {
            "unionAll" => new MainCombinedQueryUnionAll(inputs),
            "union" => new MainCombinedQueryUnion(inputs),
            "intersect" => new MainCombinedQueryIntersect(inputs),
            _ => new MainCombinedQueryExcept(inputs),
        };
    }

    private static SelectItemProjection Id(string source)
    {
        return new SelectItemProjection("id", new FieldInteger(source, "id"));
    }

    // The main query reads the subquery q and selects the field.
    private static PureQLQuery Reading(Query query, ExprProjection field)
    {
        return new MainPlainQueryWithoutPagination(
            subqueries: [new SubqueryQuery("q", query)],
            from: new FromSubquery("q"),
            select: [new SelectItemProjection("v", field)]
        );
    }

    private static PureQLQuery Reading(Query query, SelectItemProjection select)
    {
        return new MainPlainQueryWithoutPagination(
            subqueries: [new SubqueryQuery("q", query)],
            from: new FromSubquery("q"),
            select: [select]
        );
    }

    private static PureQLQuery Inline(IEnumerable<IEnumerable<RowItem>> rows, string column)
    {
        return InlineReading(rows, new FieldInteger("r", column));
    }

    private static PureQLQuery InlineReading(
        IEnumerable<IEnumerable<RowItem>> rows,
        ExprProjection field
    )
    {
        return new MainPlainQueryWithoutPagination(
            subqueries: [new SubqueryRows("r", rows)],
            from: new FromSubquery("r"),
            select: [new SelectItemProjection("v", field)]
        );
    }
}
