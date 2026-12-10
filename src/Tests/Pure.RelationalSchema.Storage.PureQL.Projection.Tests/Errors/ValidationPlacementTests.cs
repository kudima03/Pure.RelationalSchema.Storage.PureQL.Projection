using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.GroupExpressions;
using PureQL.CSharp.Model.Keys;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.ProjectionExpressions;
using PureQL.CSharp.Model.RowExpressions;
using PureQL.CSharp.Model.TotalExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Errors;

// "Entities, fields and parameters exist and have the declared types": a
// field that names no column, or declares another type than its column's, is
// rejected when the projection is built wherever the field stands (a where,
// a join condition, a select, an orderBy, a group key, an aggregate, a
// having, a window, a subquery, an input of a set operation, the seed or the
// next of a recursion, deep inside an operand). The same query reading the
// real field is built and run.
public sealed class ValidationPlacementTests
{
    private static readonly IStoredSchemaDataSet Items = new InlineTable(
        "t",
        "items",
        ("id", new LongColumnType()),
        ("name", new StringColumnType())
    ).With(["1", "a"], ["2", "b"], ["3", "a"]);

    public static TheoryData<string> Places =>
        [
            "where",
            "join on",
            "select",
            "order by expression",
            "group key",
            "grouped aggregate",
            "having",
            "total aggregate",
            "count predicate",
            "window partition",
            "window order",
            "subquery where",
            "subquery read by a subquery",
            "first union input",
            "second union input",
            "seed",
            "next",
            "nested operand",
        ];

    [Theory]
    [MemberData(nameof(Places))]
    public void FieldThatNamesNoColumnIsRejectedWhereverItStands(string place)
    {
        _ = Assert.Throws<ArgumentException>(() =>
            new PureQLProjection([Items], Query(place, "nope"))
        );
    }

    [Theory]
    [MemberData(nameof(Places))]
    public void FieldDeclaredWithAnotherTypeThanItsColumnIsRejectedWhereverItStands(
        string place
    )
    {
        _ = Assert.Throws<ArgumentException>(() =>
            new PureQLProjection([Items], Query(place, "name"))
        );
    }

    [Theory]
    [MemberData(nameof(Places))]
    public void FieldOfTheRightNameAndTypeIsBuiltAndRunWhereverItStands(string place)
    {
        PureQLProjection projection = new([Items], Query(place, "id"));

        Assert.NotEmpty(projection.ToArray());
    }

    // The field "column" of the source, declared an integer: "id" is one,
    // "name" is a string column and "nope" is none.
    private static FieldInteger Field(string source, string column)
    {
        return new FieldInteger(source, column);
    }

    private static BooleanRow Condition(string source, string column)
    {
        return new EqualDecimalRow(Field(source, column), new LiteralInteger(0));
    }

    private static SelectItemProjection Id(string source)
    {
        return new SelectItemProjection("id", new FieldInteger(source, "id"));
    }

    private static Query Ids(string source, string column, BooleanRow? where = null)
    {
        return new PlainQueryWithoutPaginationWithoutOrderBy(
            from: source == "t.items"
                ? new FromEntity("t.items")
                : new FromSubquery(source),
            where: where,
            select: [Id(source)]
        );
    }

    private static PureQLQuery Query(string place, string column)
    {
        const string Table = "t.items";
        BooleanRow bad = Condition(Table, column);

        return place switch
        {
            "where" => new MainPlainQueryWithoutPagination(
                from: new FromEntity(Table),
                where: new NotRow(bad),
                select: [Id(Table)]
            ),
            "join on" => new MainPlainQueryWithoutPagination(
                from: new FromEntity(Table),
                joins: [new JoinEntity(JoinKind.Inner, Table, new NotRow(bad), "j")],
                select: [Id(Table)]
            ),
            "select" => new MainPlainQueryWithoutPagination(
                from: new FromEntity(Table),
                select: [new SelectItemProjection("id", Field(Table, column))]
            ),
            "order by expression" => new MainPlainQueryWithoutPagination(
                from: new FromEntity(Table),
                select: [Id(Table)],
                orderBy: [new OrderItemProjectionExpression(Field(Table, column))]
            ),
            "group key" => new MainGroupedQueryWithoutPagination(
                from: new FromEntity(Table),
                groupBy: [new GroupKey("k", Field(Table, column))],
                select: [new SelectItemGroup("n", new CountGroup())]
            ),
            "grouped aggregate" => new MainGroupedQueryWithoutPagination(
                from: new FromEntity(Table),
                groupBy: [new GroupKey("k", new FieldString(Table, "name"))],
                select: [new SelectItemGroup("n", new SumIntegerGroup(Field(Table, column)))]
            ),
            "having" => new MainGroupedQueryWithoutPagination(
                from: new FromEntity(Table),
                groupBy: [new GroupKey("k", new FieldString(Table, "name"))],
                having: new GreaterThanDecimalGroup(
                    new SumIntegerGroup(Field(Table, column)),
                    new LiteralInteger(0)
                ),
                select: [new SelectItemGroup("k", new KeyString("k"))]
            ),
            "total aggregate" => new MainTotalQuery(
                from: new FromEntity(Table),
                aggregate: [new SelectItemTotal("s", new SumIntegerTotal(Field(Table, column)))]
            ),
            "count predicate" => new MainTotalQuery(
                from: new FromEntity(Table),
                aggregate: [new SelectItemTotal("n", new CountTotal(bad))]
            ),
            "window partition" => new MainPlainQueryWithoutPagination(
                from: new FromEntity(Table),
                select:
                [
                    new SelectItemProjection(
                        "r",
                        new RowNumberProjection(
                            new OrderedWindow(
                                [new OrderItemRow(new FieldInteger(Table, "id"))],
                                [Field(Table, column)]
                            )
                        )
                    ),
                ]
            ),
            "window order" => new MainPlainQueryWithoutPagination(
                from: new FromEntity(Table),
                select:
                [
                    new SelectItemProjection(
                        "r",
                        new RankProjection(
                            new OrderedWindow([new OrderItemRow(Field(Table, column))])
                        )
                    ),
                ]
            ),
            "subquery where" => new MainPlainQueryWithoutPagination(
                subqueries: [new SubqueryQuery("q", Ids(Table, column, new NotRow(bad)))],
                from: new FromSubquery("q"),
                select: [Id("q")]
            ),
            "subquery read by a subquery" => new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery("q1", Ids(Table, "id")),
                    new SubqueryQuery("q2", Ids("q1", column, new NotRow(Condition("q1", column)))),
                ],
                from: new FromSubquery("q2"),
                select: [Id("q2")]
            ),
            "first union input" => new MainCombinedQueryUnionAll([
                Ids(Table, column, new NotRow(bad)),
                Ids(Table, "id"),
            ]),
            "second union input" => new MainCombinedQueryUnionAll([
                Ids(Table, "id"),
                Ids(Table, column, new NotRow(bad)),
            ]),
            "seed" => Tree(Ids(Table, column, new NotRow(bad)), Next(Table, "id")),
            "next" => Tree(Ids(Table, "id", new NotRow(Condition(Table, "id"))), Next(Table, column)),
            _ => new MainPlainQueryWithoutPagination(
                from: new FromEntity(Table),
                select:
                [
                    new SelectItemProjection(
                        "id",
                        new CoalesceIntegerProjection([
                            new AddIntegerProjection([
                                new AddIntegerProjection([Field(Table, column), new LiteralInteger(1)]),
                                new LiteralInteger(2),
                            ]),
                            new LiteralInteger(0),
                        ])
                    ),
                ]
            ),
        };
    }

    // The next reads the tree through a join; column is read in its where.
    private static PlainNextQuery Next(string table, string column)
    {
        return new PlainNextQuery(
            from: new FromEntity(table),
            joins:
            [
                new JoinSubquery(
                    JoinKind.Inner,
                    "tree",
                    new EqualDecimalRow(
                        new FieldInteger(table, "id"),
                        new AddIntegerRow([
                            new FieldInteger("tree", "id"),
                            new LiteralInteger(1),
                        ])
                    )
                ),
            ],
            where: Condition(table, column) is { } c ? new NotRow(c) : null,
            select: [new SelectItemRow("id", new FieldInteger(table, "id"))]
        );
    }

    private static PureQLQuery Tree(Query seed, NextQuery next)
    {
        return new MainPlainQueryWithoutPagination(
            subqueries:
            [
                new SubqueryRecursive("tree", new Recursion(seed, next, new RecursionMaxDepth(3L))),
            ],
            from: new FromSubquery("tree"),
            select: [Id("tree")]
        );
    }
}
