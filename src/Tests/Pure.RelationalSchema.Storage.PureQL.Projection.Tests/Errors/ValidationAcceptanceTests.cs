using Pure.Primitives.Number;
using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Parameters.Parameter;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.GroupExpressions;
using PureQL.CSharp.Model.Keys;
using PureQL.CSharp.Model.Lists;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.Parameters;
using PureQL.CSharp.Model.RowExpressions;
using PureQL.CSharp.Model.TotalExpressions;
using IParameter = Pure.RelationalSchema.Storage.PureQL.Projection.Parameters.Abstractions.Parameter.IParameter;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Errors;

// Valid queries next to the rules of the Validation table: a validator that
// is too eager is a defect too. Names that look like a clash but are not
// ("Names compare exactly, code point by code point"; sources and subqueries
// are unique within their own query and document, not across them), and
// values the rules allow.
public sealed class ValidationAcceptanceTests
{
    private const string Table = "t.items";

    private static readonly IStoredSchemaDataSet Items = new InlineTable(
        "t",
        "items",
        ("id", new LongColumnType()),
        ("name", new StringColumnType())
    ).With(["1", "a"], ["2", "b"], ["3", "a"]);

    [Theory]
    [InlineData("x.y")]
    [InlineData("a b")]
    [InlineData("t.items.id")]
    [InlineData("é")]
    [InlineData("名前")]
    [InlineData("\"quoted\"")]
    [InlineData("select")]
    public void SourceAliasOfAnyTextIsAName(string alias)
    {
        Built(
            3,
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(Table, alias),
                select: [new SelectItemProjection("id", new FieldInteger(alias, "id"))]
            )
        );
    }

    [Theory]
    [InlineData("x.y")]
    [InlineData("a b")]
    [InlineData("É")]
    [InlineData("名前")]
    [InlineData("id.id")]
    public void SelectAliasOfAnyTextIsAColumnOfASubquery(string alias)
    {
        Built(
            3,
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "q",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromEntity(Table),
                            select: [new SelectItemProjection(alias, new FieldInteger(Table, "id"))]
                        )
                    ),
                ],
                from: new FromSubquery("q"),
                select: [new SelectItemProjection("id", new FieldInteger("q", alias))]
            )
        );
    }

    [Fact]
    public void SourceAliasThatIsTheNameOfADeclaredSubqueryIsAnotherName()
    {
        // A subquery name and a source name are not in one namespace.
        Built(
            3,
            new MainPlainQueryWithoutPagination(
                subqueries: [new SubqueryQuery("q", Ids())],
                from: new FromEntity(Table, "q"),
                select: [new SelectItemProjection("id", new FieldInteger("q", "id"))]
            )
        );
    }

    [Fact]
    public void SubqueryNamedAsAnEntityAndReadByItsName()
    {
        Built(
            3,
            new MainPlainQueryWithoutPagination(
                subqueries: [new SubqueryQuery(Table, Ids())],
                from: new FromSubquery(Table),
                select: [new SelectItemProjection("id", new FieldInteger(Table, "id"))]
            )
        );
    }

    [Fact]
    public void SubqueryAndMainQueryMayUseTheSameSourceNames()
    {
        Built(
            3,
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "q",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromEntity(Table, "a"),
                            select: [new SelectItemProjection("id", new FieldInteger("a", "id"))]
                        )
                    ),
                ],
                from: new FromEntity(Table, "a"),
                joins:
                [
                    new JoinSubquery(
                        JoinKind.Inner,
                        "q",
                        new EqualDecimalRow(
                            new FieldInteger("a", "id"),
                            new FieldInteger("q", "id")
                        )
                    ),
                ],
                select: [new SelectItemProjection("id", new FieldInteger("a", "id"))]
            )
        );
    }

    [Fact]
    public void ColumnAliasMayEqualASourceNameOrAGroupKeyAlias()
    {
        Built(
            2,
            new MainGroupedQueryWithoutPagination(
                from: new FromEntity(Table, "name"),
                groupBy: [new GroupKey("id", new FieldString("name", "name"))],
                select:
                [
                    new SelectItemGroup("name", new KeyString("id")),
                    new SelectItemGroup("id", new CountGroup()),
                ]
            )
        );
    }

    [Fact]
    public void JoinConditionSeesTheFromTheEarlierJoinsAndTheJoinedSource()
    {
        Built(
            3,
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
                        JoinKind.Inner,
                        Table,
                        new AndRow([
                            new EqualDecimalRow(
                                new FieldInteger("a", "id"),
                                new FieldInteger("c", "id")
                            ),
                            new EqualDecimalRow(
                                new FieldInteger("b", "id"),
                                new FieldInteger("c", "id")
                            ),
                        ]),
                        "c"
                    ),
                ],
                select: [new SelectItemProjection("id", new FieldInteger("c", "id"))]
            )
        );
    }

    [Fact]
    public void SubqueryThatNobodyReadsIsBuilt()
    {
        Built(
            3,
            new MainPlainQueryWithoutPagination(
                subqueries: [new SubqueryQuery("unused", Ids())],
                from: new FromEntity(Table),
                select: [new SelectItemProjection("id", new FieldInteger(Table, "id"))]
            )
        );
    }

    [Fact]
    public void RecursiveSubqueryOnTheOptionalSideOfAnOuterJoinOfTheMainQueryIsBuilt()
    {
        // Only the next of a recursion may not read it on the optional side.
        Built(
            3,
            new MainPlainQueryWithoutPagination(
                subqueries: [Tree()],
                from: new FromEntity(Table),
                joins:
                [
                    new JoinSubquery(
                        JoinKind.Left,
                        "tree",
                        new EqualDecimalRow(
                            new FieldInteger(Table, "id"),
                            new FieldInteger("tree", "v")
                        )
                    ),
                ],
                select:
                [
                    new SelectItemProjection("id", new FieldInteger(Table, "id")),
                    new SelectItemProjection("v", new FieldIntegerNullable("tree", "v")),
                ]
            )
        );
    }

    [Fact]
    public void ThreeInputsOfDifferentKindsMeetInOneUnion()
    {
        Built(
            3 + 1 + 2,
            new MainCombinedQueryUnionAll([
                new PlainQueryWithoutPaginationWithoutOrderBy(
                    from: new FromEntity(Table),
                    select: [new SelectItemProjection("n", new FieldInteger(Table, "id"))]
                ),
                new TotalQuery(
                    from: new FromEntity(Table),
                    aggregate: [new SelectItemTotal("n", new CountTotal())]
                ),
                new GroupedQueryWithoutPaginationWithoutOrderBy(
                    from: new FromEntity(Table),
                    groupBy: [new GroupKey("k", new FieldString(Table, "name"))],
                    select: [new SelectItemGroup("n", new MaxIntegerGroup(new FieldInteger(Table, "id")))]
                ),
            ])
        );
    }

    // ---- Parameters.

    [Fact]
    public void ValueBoundToAParameterTheQueryDoesNotUseIsIgnored()
    {
        Dictionary<string, IParameter> values = new()
        {
            ["unused"] = new IntegerParameter(new Long(1)),
            ["alsoUnused"] = new TextParameter("integer", "not a number"),
        };

        Assert.Equal(
            3,
            new PureQLProjection(
                [Items],
                new MainPlainQueryWithoutPagination(
                    from: new FromEntity(Table),
                    select: [new SelectItemProjection("id", new FieldInteger(Table, "id"))]
                ),
                values
            ).ToArray().Length
        );
    }

    [Fact]
    public void ListParameterBoundToAnEmptyListIsBuiltAndMatchesNothing()
    {
        Dictionary<string, IParameter> values = new()
        {
            ["ids"] = new TextListParameter("integerList"),
        };

        PureQLProjection projection = new(
            [Items],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(Table),
                where: new InDecimalRow(
                    new FieldInteger(Table, "id"),
                    new ListParamInteger("ids")
                ),
                select: [new SelectItemProjection("id", new FieldInteger(Table, "id"))]
            ),
            values
        );

        Assert.Empty(projection.ToArray());
    }

    [Fact]
    public void IntegerValueBoundToADecimalParameterIsBuilt()
    {
        // "an integer binds a decimal".
        Dictionary<string, IParameter> values = new()
        {
            ["limit"] = new IntegerParameter(new Long(2)),
        };

        PureQLProjection projection = new(
            [Items],
            new MainPlainQueryWithoutPagination(
                from: new FromEntity(Table),
                where: new GreaterThanDecimalRow(
                    new FieldInteger(Table, "id"),
                    new ParamDecimal("limit")
                ),
                select: [new SelectItemProjection("id", new FieldInteger(Table, "id"))]
            ),
            values
        );

        _ = Assert.Single(projection.ToArray());
    }

    [Fact]
    public void ParameterOfTheSameTypeReadByASubqueryAndTheMainQueryIsBuilt()
    {
        Dictionary<string, IParameter> values = new()
        {
            ["limit"] = new IntegerParameter(new Long(1)),
        };

        PureQLProjection projection = new(
            [Items],
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "q",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromEntity(Table),
                            where: new GreaterThanDecimalRow(
                                new FieldInteger(Table, "id"),
                                new ParamInteger("limit")
                            ),
                            select: [new SelectItemProjection("id", new FieldInteger(Table, "id"))]
                        )
                    ),
                ],
                from: new FromSubquery("q"),
                where: new GreaterThanDecimalRow(
                    new FieldInteger("q", "id"),
                    new ParamInteger("limit")
                ),
                select: [new SelectItemProjection("id", new FieldInteger("q", "id"))]
            ),
            values
        );

        Assert.Equal(2, projection.ToArray().Length);
    }

    [Fact]
    public void QueryWithoutParametersIsBuiltWithTheConstructorThatTakesValues()
    {
        Assert.Equal(
            3,
            new PureQLProjection(
                [Items],
                Plain(),
                new Dictionary<string, IParameter>()
            ).ToArray().Length
        );
    }

    // ---- Helpers.

    private static void Built(int rows, PureQLQuery query)
    {
        Assert.Equal(rows, new PureQLProjection([Items], query).ToArray().Length);
    }

    private static PureQLQuery Plain()
    {
        return new MainPlainQueryWithoutPagination(
            from: new FromEntity(Table),
            select: [new SelectItemProjection("id", new FieldInteger(Table, "id"))]
        );
    }

    private static Query Ids()
    {
        return new PlainQueryWithoutPaginationWithoutOrderBy(
            from: new FromEntity(Table),
            select: [new SelectItemProjection("id", new FieldInteger(Table, "id"))]
        );
    }

    private static Subquery Tree()
    {
        return new SubqueryRecursive(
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
                maxDepth: new RecursionMaxDepth(5L)
            )
        );
    }
}
