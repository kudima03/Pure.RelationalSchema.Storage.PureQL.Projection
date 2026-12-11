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
using PureQL.CSharp.Model.TotalExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Errors;

// "Referenced subquery columns exist with the declared types" and "A
// subquery's columns are its select (or aggregate) aliases, each with the
// type its expression declares": a column read as a field or as the list of
// in is checked against the subquery whatever the subquery is (a plain,
// paged, grouped, total, combined, inline or recursive one). Also the
// references to subqueries that do not exist, in every clause that can name
// one, and the rules of a recursion in the forms the earlier tests leave
// out (a grouped next, a combined seed, a seed that reads itself by the list
// of in).
public sealed class ValidationSubqueryTests
{
    private const string Table = "t.items";

    private static readonly IStoredSchemaDataSet Items = new InlineTable(
        "t",
        "items",
        ("id", new LongColumnType()),
        ("name", new StringColumnType())
    ).With(["1", "a"], ["2", "b"], ["3", "a"]);

    public static TheoryData<string> Kinds =>
        ["plain", "paged", "grouped", "total", "combined", "inline", "recursive"];

    // ---- A column read as a field.

    [Theory]
    [MemberData(nameof(Kinds))]
    public void FieldOfAColumnTheSubqueryDoesNotHaveIsRejected(string kind)
    {
        Rejected(ReadingField(kind, new FieldInteger("q", "w")));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void FieldOfAnotherTypeThanTheColumnsIsRejected(string kind)
    {
        Rejected(ReadingField(kind, new FieldString("q", "v")));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void FieldOfAnotherNullabilityThanTheColumnsIsRejected(string kind)
    {
        Rejected(ReadingField(kind, new FieldIntegerNullable("q", "v")));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void FieldOfTheColumnAsItIsDeclaredIsBuilt(string kind)
    {
        Built(ReadingField(kind, new FieldInteger("q", "v")));
    }

    // ---- A column read as the list of in.

    [Theory]
    [MemberData(nameof(Kinds))]
    public void ListOfAColumnTheSubqueryDoesNotHaveIsRejected(string kind)
    {
        Rejected(ReadingList(kind, InIds(new ListSubqueryColumnInteger("q", "w"))));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void ListOfAnotherTypeThanTheColumnsIsRejected(string kind)
    {
        Rejected(ReadingList(
                kind,
                new InStringRow(
                    new FieldString(Table, "name"),
                    new ListSubqueryColumnString("q", "v")
                )
            ));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void ListOfAnotherNullabilityThanTheColumnsIsRejected(string kind)
    {
        Rejected(ReadingList(kind, InIds(new ListSubqueryColumnIntegerNullable("q", "v"))));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void ListOfTheColumnAsItIsDeclaredIsBuilt(string kind)
    {
        Built(ReadingList(kind, InIds(new ListSubqueryColumnInteger("q", "v"))));
    }

    [Fact]
    public void GroupKeyAliasIsNoColumnOfAGroupedSubquery()
    {
        // The columns are the select's aliases: "k" is a key, "v" the column.
        Rejected(ReadingField("grouped", new FieldString("q", "k")));
    }

    [Fact]
    public void ColumnOfASourceOfTheSubqueryIsNoColumnOfIt()
    {
        Rejected(ReadingField("plain", new FieldString("q", "name")));
    }

    // ---- References to subqueries that are not declared.

    [Theory]
    [InlineData("main from")]
    [InlineData("main join")]
    [InlineData("subquery from")]
    [InlineData("subquery join")]
    [InlineData("seed")]
    [InlineData("next join")]
    [InlineData("in list of a subquery")]
    public void SubqueryThatIsNotDeclaredIsRejectedWhereverItIsRead(string place)
    {
        Rejected(Reading(place, "nobody"));
    }

    [Theory]
    [InlineData("main from")]
    [InlineData("main join")]
    [InlineData("subquery from")]
    [InlineData("subquery join")]
    [InlineData("seed")]
    [InlineData("next join")]
    [InlineData("in list of a subquery")]
    public void SubqueryThatIsDeclaredIsBuiltWhereverItIsRead(string place)
    {
        Built(Reading(place, "base"));
    }

    [Fact]
    public void SubqueryNobodyReadsIsStillChecked()
    {
        Rejected(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "unused",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromEntity("t.nobody"),
                            select: [Id("t.nobody")]
                        )
                    ),
                ],
                from: new FromEntity(Table),
                select: [Id(Table)]
            )
        );
        Rejected(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryRows(
                        "unused",
                        [
                            [new RowItem("a", new LiteralInteger(1))],
                            [new RowItem("b", new LiteralInteger(1))],
                        ]
                    ),
                ],
                from: new FromEntity(Table),
                select: [Id(Table)]
            )
        );
    }

    // ---- Recursion, in the forms the earlier tests leave out.

    [Fact]
    public void GroupedNextThatReadsTheSubqueryOnceIsBuiltAndRun()
    {
        Built(Tree(GroupedNext(joinTree: false)));
    }

    [Fact]
    public void GroupedNextThatDoesNotReadTheSubqueryIsRejected()
    {
        Rejected(
            Tree(
                new GroupedNextQuery(
                    from: new FromEntity(Table),
                    groupBy: [new GroupKey("k", new FieldInteger(Table, "id"))],
                    select: [new SelectItemGroup("v", new KeyInteger("k"))]
                )
            )
        );
    }

    [Fact]
    public void GroupedNextThatReadsTheSubqueryTwiceIsRejected()
    {
        Rejected(Tree(GroupedNext(joinTree: true)));
    }

    [Fact]
    public void GroupedNextWhoseColumnIsAnotherAliasThanTheSeedsIsRejected()
    {
        Rejected(
            Tree(
                new GroupedNextQuery(
                    from: new FromSubquery("tree"),
                    groupBy: [new GroupKey("k", new FieldInteger("tree", "v"))],
                    select: [new SelectItemGroup("w", new KeyInteger("k"))]
                )
            )
        );
    }

    [Fact]
    public void SeedThatReadsTheSubqueryByTheListOfInIsRejected()
    {
        Rejected(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryRecursive(
                        "tree",
                        new Recursion(
                            seed: new PlainQueryWithoutPaginationWithoutOrderBy(
                                from: new FromEntity(Table),
                                where: new InDecimalRow(
                                    new FieldInteger(Table, "id"),
                                    new ListSubqueryColumnInteger("tree", "v")
                                ),
                                select: [V(Table)]
                            ),
                            next: PlainNext(),
                            maxDepth: new RecursionMaxDepth(3L)
                        )
                    ),
                ],
                from: new FromSubquery("tree"),
                select: [Id("tree")]
            )
        );
    }

    [Fact]
    public void CombinedSeedWhoseSecondInputReadsTheSubqueryIsRejected()
    {
        Rejected(
            Tree(
                PlainNext(),
                new CombinedQueryUnionAll([
                    Plain(Table, V(Table)),
                    new PlainQueryWithoutPaginationWithoutOrderBy(
                        from: new FromSubquery("tree"),
                        select: [V("tree")]
                    ),
                ])
            )
        );
    }

    [Fact]
    public void CombinedSeedOfTwoEntityInputsIsBuiltAndRun()
    {
        Built(
            Tree(
                PlainNext(),
                new CombinedQueryUnion([Plain(Table, V(Table)), Plain(Table, V(Table))])
            )
        );
    }

    [Fact]
    public void RecursiveSubqueryIsReadByALaterSubqueryAndTheMainQueryTwice()
    {
        Built(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    Recursive(PlainNext(), null),
                    new SubqueryQuery(
                        "later",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromSubquery("tree"),
                            select: [V("tree")]
                        )
                    ),
                ],
                from: new FromSubquery("later"),
                joins:
                [
                    new JoinSubquery(
                        JoinKind.Inner,
                        "tree",
                        new EqualDecimalRow(
                            new FieldInteger("later", "v"),
                            new FieldInteger("tree", "v")
                        )
                    ),
                ],
                select: [new SelectItemProjection("id", new FieldInteger("later", "v"))]
            )
        );
    }

    [Fact]
    public void NextThatReadsAnEarlierSubqueryBesidesItselfIsBuiltAndRun()
    {
        Built(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery("base", Plain(Table, V(Table))),
                    Recursive(
                        new PlainNextQuery(
                            from: new FromSubquery("base"),
                            joins:
                            [
                                new JoinSubquery(
                                    JoinKind.Inner,
                                    "tree",
                                    new EqualDecimalRow(
                                        new FieldInteger("base", "v"),
                                        new AddIntegerRow([
                                            new FieldInteger("tree", "v"),
                                            new LiteralInteger(1),
                                        ])
                                    )
                                ),
                            ],
                            select: [new SelectItemRow("v", new FieldInteger("base", "v"))]
                        ),
                        null
                    ),
                ],
                from: new FromSubquery("tree"),
                select: [Id("tree")]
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

    // The id of the table, or the column v of a subquery, as the column id.
    private static SelectItemProjection Id(string source)
    {
        return new SelectItemProjection(
            "id",
            new FieldInteger(source, source == Table ? "id" : "v")
        );
    }

    private static SelectItemProjection V(string source)
    {
        return new SelectItemProjection("v", new FieldInteger(source, source == Table ? "id" : "v"));
    }

    private static Query Plain(string table, SelectItemProjection select)
    {
        return new PlainQueryWithoutPaginationWithoutOrderBy(
            from: new FromEntity(table),
            select: [select]
        );
    }

    // The subquery q of a kind, with one non-null integer column v.
    private static Subquery Declared(string kind)
    {
        Query query = kind switch
        {
            "paged" => new PlainQueryWithPagination(
                from: new FromEntity(Table),
                select: [V(Table)],
                orderBy: [new OrderItemProjectionColumn("v")],
                pagination: new Pagination(take: 3L)
            ),
            "grouped" => new GroupedQueryWithoutPaginationWithoutOrderBy(
                from: new FromEntity(Table),
                groupBy: [new GroupKey("k", new FieldString(Table, "name"))],
                select: [new SelectItemGroup("v", new CountGroup())]
            ),
            "total" => new TotalQuery(
                from: new FromEntity(Table),
                aggregate: [new SelectItemTotal("v", new CountTotal())]
            ),
            "combined" => new CombinedQueryUnionAll([
                Plain(Table, V(Table)),
                Plain(Table, V(Table)),
            ]),
            _ => Plain(Table, V(Table)),
        };

        return kind switch
        {
            "inline" => new SubqueryRows(
                "q",
                [
                    [new RowItem("v", new LiteralInteger(1))],
                    [new RowItem("v", new LiteralInteger(2))],
                ]
            ),
            "recursive" => Recursive(PlainNext("q"), null, "q"),
            _ => new SubqueryQuery("q", query),
        };
    }

    private static PureQLQuery ReadingField(string kind, ExprProjection field)
    {
        return new MainPlainQueryWithoutPagination(
            subqueries: [Declared(kind)],
            from: new FromSubquery("q"),
            select: [new SelectItemProjection("x", field)]
        );
    }

    private static BooleanRow InIds(ListDecimal list)
    {
        return new InDecimalRow(new FieldInteger(Table, "id"), list);
    }

    private static PureQLQuery ReadingList(string kind, BooleanRow condition)
    {
        return new MainPlainQueryWithoutPagination(
            subqueries: [Declared(kind)],
            from: new FromEntity(Table),
            where: condition,
            select: [new SelectItemProjection("id", new FieldInteger(Table, "id"))]
        );
    }

    // The subquery "base" (id of the table as v) is read as place says; the
    // name read is given.
    private static PureQLQuery Reading(string place, string name)
    {
        Subquery baseQuery = new SubqueryQuery("base", Plain(Table, V(Table)));
        Join JoinOf(string alias)
        {
            return new JoinSubquery(
                JoinKind.Inner,
                name,
                new EqualDecimalRow(
                    new FieldInteger(Table, "id"),
                    new FieldInteger(alias, "v")
                ),
                alias
            );
        }

        return place switch
        {
            "main from" => new MainPlainQueryWithoutPagination(
                                subqueries: [baseQuery],
                                from: new FromSubquery(name),
                                select: [new SelectItemProjection("id", new FieldInteger(name, "v"))]
                            ),
            "main join" => new MainPlainQueryWithoutPagination(
                                subqueries: [baseQuery],
                                from: new FromEntity(Table),
                                joins: [JoinOf("j")],
                                select: [Id(Table)]
                            ),
            "subquery from" => new MainPlainQueryWithoutPagination(
                                subqueries:
                                [
                                    baseQuery,
                        new SubqueryQuery(
                            "later",
                            new PlainQueryWithoutPaginationWithoutOrderBy(
                                from: new FromSubquery(name),
                                select: [V(name)]
                            )
                        ),
                                ],
                                from: new FromSubquery("later"),
                                select: [Id("later")]
                            ),
            "subquery join" => new MainPlainQueryWithoutPagination(
                                subqueries:
                                [
                                    baseQuery,
                        new SubqueryQuery(
                            "later",
                            new PlainQueryWithoutPaginationWithoutOrderBy(
                                from: new FromEntity(Table),
                                joins: [JoinOf("j")],
                                select: [V(Table)]
                            )
                        ),
                                ],
                                from: new FromSubquery("later"),
                                select: [Id("later")]
                            ),
            "seed" => new MainPlainQueryWithoutPagination(
                                subqueries:
                                [
                                    baseQuery,
                        Recursive(
                            PlainNext(),
                            new PlainQueryWithoutPaginationWithoutOrderBy(
                                from: new FromSubquery(name),
                                select: [V(name)]
                            )
                        ),
                                ],
                                from: new FromSubquery("tree"),
                                select: [Id("tree")]
                            ),
            "next join" => new MainPlainQueryWithoutPagination(
                                subqueries:
                                [
                                    baseQuery,
                        Recursive(
                            new PlainNextQuery(
                                from: new FromEntity(Table),
                                joins: [TreeJoin(), JoinOf("j")],
                                select: [new SelectItemRow("v", new FieldInteger(Table, "id"))]
                            ),
                            null
                        ),
                                ],
                                from: new FromSubquery("tree"),
                                select: [Id("tree")]
                            ),
            _ => new MainPlainQueryWithoutPagination(
                                subqueries:
                                [
                                    baseQuery,
                        new SubqueryQuery(
                            "later",
                            new PlainQueryWithoutPaginationWithoutOrderBy(
                                from: new FromEntity(Table),
                                where: new InDecimalRow(
                                    new FieldInteger(Table, "id"),
                                    new ListSubqueryColumnInteger(name, "v")
                                ),
                                select: [V(Table)]
                            )
                        ),
                                ],
                                from: new FromSubquery("later"),
                                select: [Id("later")]
                            ),
        };
    }

    private static Join TreeJoin(string tree = "tree")
    {
        return new JoinSubquery(
            JoinKind.Inner,
            tree,
            new EqualDecimalRow(
                new FieldInteger(Table, "id"),
                new AddIntegerRow([new FieldInteger(tree, "v"), new LiteralInteger(1)])
            )
        );
    }

    // from t.items join tree on items.id = tree.v + 1: v is the item's id.
    private static PlainNextQuery PlainNext(string tree = "tree")
    {
        return new PlainNextQuery(
            from: new FromEntity(Table),
            joins: [TreeJoin(tree)],
            select: [new SelectItemRow("v", new FieldInteger(Table, "id"))]
        );
    }

    private static GroupedNextQuery GroupedNext(bool joinTree)
    {
        return new GroupedNextQuery(
            from: new FromSubquery("tree"),
            joins: joinTree
                ?
                [
                    new JoinSubquery(
                        JoinKind.Inner,
                        "tree",
                        new EqualDecimalRow(
                            new FieldInteger("tree", "v"),
                            new FieldInteger("t2", "v")
                        ),
                        "t2"
                    ),
                ]
                : null,
            where: new GreaterThanDecimalRow(
                new FieldInteger("tree", "v"),
                new LiteralInteger(100)
            ),
            groupBy: [new GroupKey("k", new FieldInteger("tree", "v"))],
            select: [new SelectItemGroup("v", new KeyInteger("k"))]
        );
    }

    private static Subquery Recursive(NextQuery next, Query? seed, string name = "tree")
    {
        return new SubqueryRecursive(
            name,
            new Recursion(
                seed: seed ?? SeedOfOne(),
                next: next,
                maxDepth: new RecursionMaxDepth(3L)
            )
        );
    }

    // The item of the id 1, as the column v.
    private static Query SeedOfOne()
    {
        return new PlainQueryWithoutPaginationWithoutOrderBy(
            from: new FromEntity(Table),
            where: new EqualDecimalRow(
                new FieldInteger(Table, "id"),
                new LiteralInteger(1)
            ),
            select: [V(Table)]
        );
    }

    private static PureQLQuery Tree(NextQuery next, Query? seed = null)
    {
        return new MainPlainQueryWithoutPagination(
            subqueries: [Recursive(next, seed)],
            from: new FromSubquery("tree"),
            select: [new SelectItemProjection("id", new FieldInteger("tree", "v"))]
        );
    }
}
