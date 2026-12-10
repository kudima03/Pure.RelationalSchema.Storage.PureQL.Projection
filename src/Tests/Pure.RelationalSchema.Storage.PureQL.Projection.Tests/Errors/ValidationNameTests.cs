using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.GroupExpressions;
using PureQL.CSharp.Model.Keys;
using PureQL.CSharp.Model.Lists;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.RowExpressions;
using PureQL.CSharp.Model.TotalExpressions;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Errors;

// The name rules of the Validation table that the interpreter checks, in
// every place a query stands (the main query, a subquery, each input of a
// set operation, the seed and the next of a recursion): unique source names
// and the reference of an aliased source by its alias, unique select and
// group key aliases, group key references that name no key or repeat
// another type, distinctBy and orderBy columns that are no select alias,
// unique subquery names and the order they are declared in, and no
// correlated reference. Each rejected query has a twin that keeps the rule
// and is built.
public sealed class ValidationNameTests
{
    private const string Table = "t.items";

    private static readonly IStoredSchemaDataSet Items = new InlineTable(
        "t",
        "items",
        ("id", new LongColumnType()),
        ("name", new StringColumnType())
    ).With(["1", "a"], ["2", "b"], ["3", "a"]);

    public static TheoryData<string> Places =>
        ["main", "subquery", "first input", "second input", "seed", "next"];

    public static TheoryData<string> PlacesWithoutNext =>
        ["main", "subquery", "first input", "second input", "seed"];

    // ---- Source names: "These names are unique within the query".

    [Theory]
    [MemberData(nameof(Places))]
    public void EntityJoinedTwiceWithoutAnAliasIsRejected(string place)
    {
        Rejected(Embedded(place, [Self(null)], null, ["id"], Table));
    }

    [Theory]
    [MemberData(nameof(Places))]
    public void JoinAliasEqualToTheEntityNameOfFromIsRejected(string place)
    {
        Rejected(Embedded(place, [Self(Table)], null, ["id"], Table));
    }

    [Theory]
    [MemberData(nameof(Places))]
    public void TwoSourcesWithTheSameAliasAreRejected(string place)
    {
        Rejected(Embedded(place, [Self("a")], null, ["id"], "a", "a"));
    }

    [Theory]
    [MemberData(nameof(Places))]
    public void TwoAliasedSourcesOfOneEntityAreBuilt(string place)
    {
        Built(Embedded(place, [Self("j")], null, ["id"], Table));
        Built(Embedded(place, [Self("b")], null, ["id"], "a", "a"));
    }

    [Theory]
    [MemberData(nameof(Places))]
    public void AliasedSourceReadByItsEntityNameInAWhereIsRejected(string place)
    {
        Rejected(
            Embedded(
                place,
                [],
                new NotRow(Eq(Table, "id", 0)),
                ["id"],
                "a",
                "a"
            )
        );
    }

    [Theory]
    [MemberData(nameof(Places))]
    public void AliasedSourceReadByItsAliasInAWhereIsBuilt(string place)
    {
        Built(Embedded(place, [], new NotRow(Eq("a", "id", 0)), ["id"], "a", "a"));
    }

    [Fact]
    public void SubqueryJoinedToItselfWithoutAnAliasIsRejected()
    {
        Rejected(
            Reading(
                [new SubqueryQuery("q", Ids())],
                new FromSubquery("q"),
                [new JoinSubquery(JoinKind.Inner, "q", Eq("q", "id", 1))]
            )
        );
    }

    [Fact]
    public void SubqueryReadWithAnAliasCannotBeReadByItsName()
    {
        Rejected(
            Reading(
                [new SubqueryQuery("q", Ids())],
                new FromSubquery("q", "r"),
                [],
                new NotRow(Eq("q", "id", 0))
            )
        );
        Built(
            Reading(
                [new SubqueryQuery("q", Ids())],
                new FromSubquery("q", "r"),
                [],
                new NotRow(Eq("r", "id", 0)),
                "r"
            )
        );
    }

    [Fact]
    public void SubqueryJoinedToItselfWithAnAliasIsBuilt()
    {
        Built(
            Reading(
                [new SubqueryQuery("q", Ids())],
                new FromSubquery("q"),
                [new JoinSubquery(JoinKind.Inner, "q", Eq("r", "id", 1), "r")]
            )
        );
    }

    [Fact]
    public void ReadingASourceOfTheQueryThatReadsTheSubqueryIsRejected()
    {
        // "A subquery references only its own sources ... (a correlated
        // reference is an error)".
        Rejected(
            Reading(
                [
                    new SubqueryQuery(
                        "q",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromEntity(Table, "inner"),
                            where: new NotRow(Eq("outer", "id", 0)),
                            select: [Id("inner")]
                        )
                    ),
                ],
                new FromEntity(Table, "outer"),
                [new JoinSubquery(JoinKind.Inner, "q", Eq("q", "id", 1))],
                null,
                "outer"
            )
        );
    }

    [Fact]
    public void SubqueryWithTheSourceNameOfTheQueryThatReadsItIsBuilt()
    {
        Built(
            Reading(
                [
                    new SubqueryQuery(
                        "q",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromEntity(Table, "a"),
                            where: new NotRow(Eq("a", "id", 0)),
                            select: [Id("a")]
                        )
                    ),
                ],
                new FromEntity(Table, "a"),
                [new JoinSubquery(JoinKind.Inner, "q", Eq("q", "id", 1))],
                null,
                "a"
            )
        );
    }

    // ---- "Column aliases are unique within a select (and within an
    // aggregate)".

    [Theory]
    [MemberData(nameof(PlacesWithoutNext))]
    public void RepeatedSelectAliasIsRejectedInEveryPlace(string place)
    {
        Rejected(Embedded(place, [], null, ["id", "id"], Table));
    }

    [Theory]
    [InlineData("main")]
    [InlineData("subquery")]
    public void SelectAliasesThatDifferOnlyInCaseAreBuilt(string place)
    {
        Built(Embedded(place, [], null, ["id", "ID"], Table));
    }

    [Fact]
    public void RepeatedAliasOfATotalOrGroupedSubqueryIsRejected()
    {
        Rejected(
            Reading(
                [
                    new SubqueryQuery(
                        "q",
                        new TotalQuery(
                            from: new FromEntity(Table),
                            aggregate:
                            [
                                new SelectItemTotal("id", new CountTotal()),
                                new SelectItemTotal("id", new CountTotal()),
                            ]
                        )
                    ),
                ],
                new FromSubquery("q"),
                [],
                null,
                "q"
            )
        );
        Rejected(
            Reading(
                [
                    new SubqueryQuery(
                        "q",
                        new GroupedQueryWithoutPaginationWithoutOrderBy(
                            from: new FromEntity(Table),
                            groupBy: [new GroupKey("k", new FieldString(Table, "name"))],
                            select:
                            [
                                new SelectItemGroup("id", new CountGroup()),
                                new SelectItemGroup("id", new KeyString("k")),
                            ]
                        )
                    ),
                ],
                new FromSubquery("q"),
                [],
                null,
                "q"
            )
        );
    }

    // ---- "groupBy aliases are unique; a group key reference names one of
    // them and repeats the type of its expression".

    [Fact]
    public void RepeatedGroupKeyAliasOfASubqueryIsRejected()
    {
        Rejected(
            Reading(
                [
                    new SubqueryQuery(
                        "q",
                        new GroupedQueryWithoutPaginationWithoutOrderBy(
                            from: new FromEntity(Table),
                            groupBy:
                            [
                                new GroupKey("k", new FieldString(Table, "name")),
                                new GroupKey("k", new FieldString(Table, "name")),
                            ],
                            select: [new SelectItemGroup("id", new CountGroup())]
                        )
                    ),
                ],
                new FromSubquery("q"),
                [],
                null,
                "q"
            )
        );
    }

    [Theory]
    [InlineData("select", "other")]
    [InlineData("having", "other")]
    [InlineData("order by", "other")]
    public void GroupKeyReferenceThatNamesNoKeyIsRejectedWhereverItStands(
        string place,
        string key
    )
    {
        Rejected(Grouped(place, key, integer: true));
    }

    [Theory]
    [InlineData("select")]
    [InlineData("having")]
    [InlineData("order by")]
    public void GroupKeyReferenceThatRepeatsAnotherTypeIsRejectedWhereverItStands(
        string place
    )
    {
        // The key "k" is the integer id: a reference declaring a string is
        // another type.
        Rejected(Grouped(place, "k", integer: false));
    }

    [Theory]
    [InlineData("select")]
    [InlineData("having")]
    [InlineData("order by")]
    public void GroupKeyReferenceOfItsKeyAndTypeIsBuiltWhereverItStands(string place)
    {
        Built(Grouped(place, "k", integer: true));
    }

    // ---- "Each distinctBy entry, and each column of an orderBy, is an alias
    // of the query's select".

    [Theory]
    [MemberData(nameof(PlacesWithoutNext))]
    public void DistinctByThatIsNoAliasIsRejectedInEveryPlace(string place)
    {
        Rejected(Distinct(place, "name"));
    }

    [Theory]
    [MemberData(nameof(PlacesWithoutNext))]
    public void DistinctByThatIsAnAliasIsBuiltInEveryPlace(string place)
    {
        Built(Distinct(place, "id"));
    }

    [Fact]
    public void DistinctByIsCaseSensitive()
    {
        Rejected(Distinct("main", "ID"));
    }

    [Fact]
    public void OrderByColumnThatIsNoAliasOfAPagedSubqueryIsRejected()
    {
        Rejected(PagedSubquery("name"));
        Built(PagedSubquery("id"));
    }

    // ---- "Subquery names are unique; a subquery reads only from earlier
    // ones".

    [Fact]
    public void SubqueryNameDeclaredTwiceWithAnotherBetweenIsRejected()
    {
        Rejected(
            Reading(
                [
                    new SubqueryQuery("a", Ids()),
                    new SubqueryQuery("b", Ids()),
                    new SubqueryQuery("a", Ids()),
                ],
                new FromSubquery("b"),
                [],
                null,
                "b"
            )
        );
    }

    [Fact]
    public void SubqueryNamesThatDifferInCaseAreBuilt()
    {
        Built(
            Reading(
                [new SubqueryQuery("a", Ids()), new SubqueryQuery("A", Ids())],
                new FromSubquery("a"),
                [new JoinSubquery(JoinKind.Inner, "A", Eq("A", "id", 1))],
                null,
                "a"
            )
        );
    }

    [Fact]
    public void SubqueryThatReadsItselfWithoutRecursionIsRejected()
    {
        Rejected(
            Reading(
                [
                    new SubqueryQuery(
                        "q",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromSubquery("q"),
                            select: [Id("q")]
                        )
                    ),
                ],
                new FromSubquery("q"),
                [],
                null,
                "q"
            )
        );
    }

    [Fact]
    public void SubqueryReadByAJoinOfAnEarlierSubqueryBeforeItsDeclarationIsRejected()
    {
        Rejected(
            Reading(
                [
                    new SubqueryQuery(
                        "a",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromEntity(Table),
                            joins: [new JoinSubquery(JoinKind.Inner, "b", Eq("b", "id", 1))],
                            select: [Id(Table)]
                        )
                    ),
                    new SubqueryQuery("b", Ids()),
                ],
                new FromSubquery("a"),
                [],
                null,
                "a"
            )
        );
    }

    [Fact]
    public void SubqueryReadOnlyByTheListOfInOfAnUndeclaredSubqueryIsRejected()
    {
        Rejected(
            new MainPlainQueryWithoutPagination(
                subqueries:
                [
                    new SubqueryQuery(
                        "a",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromEntity(Table),
                            where: new InDecimalRow(
                                new FieldInteger(Table, "id"),
                                new ListSubqueryColumnInteger(
                                    "later",
                                    "id"
                                )
                            ),
                            select: [Id(Table)]
                        )
                    ),
                    new SubqueryQuery("later", Ids()),
                ],
                from: new FromSubquery("a"),
                select: [Id("a")]
            )
        );
    }

    [Fact]
    public void MainQueryReadsEverySubqueryAndASubqueryTheEarlierOnes()
    {
        Built(
            Reading(
                [
                    new SubqueryQuery("a", Ids()),
                    new SubqueryQuery(
                        "b",
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from: new FromSubquery("a"),
                            joins: [new JoinSubquery(JoinKind.Inner, "a", Eq("c", "id", 1), "c")],
                            select: [Id("a")]
                        )
                    ),
                ],
                new FromSubquery("b"),
                [new JoinSubquery(JoinKind.Inner, "a", Eq("a", "id", 1))],
                null,
                "b"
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

    private static BooleanRow Eq(string source, string column, long value)
    {
        return new EqualDecimalRow(
            new FieldInteger(source, column),
            new LiteralInteger(value)
        );
    }

    private static SelectItemProjection Id(string source)
    {
        return new SelectItemProjection("id", new FieldInteger(source, "id"));
    }

    private static Query Ids()
    {
        return new PlainQueryWithoutPaginationWithoutOrderBy(
            from: new FromEntity(Table),
            select: [Id(Table)]
        );
    }

    // A join of the table on its id being a row of the first source (the
    // source named first), with an alias.
    private static Join Self(string? alias)
    {
        return new JoinEntity(
            JoinKind.Inner,
            Table,
            new EqualDecimalRow(
                new FieldInteger(alias ?? Table, "id"),
                new LiteralInteger(1)
            ),
            alias
        );
    }

    // Reads the sources of the main query: its select is the id of select.
    private static PureQLQuery Reading(
        IEnumerable<Subquery> subqueries,
        From from,
        IEnumerable<Join> joins,
        BooleanRow? where = null,
        string? select = null
    )
    {
        return new MainPlainQueryWithoutPagination(
            subqueries: subqueries,
            from: from,
            joins: joins,
            where: where,
            select: [Id(select ?? (from is FromSubquery s ? s.Subquery : Table))]
        );
    }

    // A plain query of the place, from the table (aliased a when the select
    // source is "a" with a second argument), the given joins and where,
    // selecting the id under each alias.
    private static PureQLQuery Embedded(
        string place,
        IEnumerable<Join> joins,
        BooleanRow? where,
        string[] aliases,
        string source,
        string? fromAlias = null
    )
    {
        FromEntity from = new(Table, fromAlias);
        IEnumerable<Join> all = [.. joins];
        Query Plain()
        {
            return new PlainQueryWithoutPaginationWithoutOrderBy(
                from: from,
                joins: all,
                where: where,
                select: aliases.Select(a => new SelectItemProjection(
                    a,
                    new FieldInteger(source, "id")
                ))
            );
        }

        Query Id1()
        {
            return Ids();
        }

        return place switch
        {
            "main" => new MainPlainQueryWithoutPagination(
                from: from,
                joins: all,
                where: where,
                select: aliases.Select(a => new SelectItemProjection(
                    a,
                    new FieldInteger(source, "id")
                ))
            ),
            "subquery" => new MainPlainQueryWithoutPagination(
                subqueries: [new SubqueryQuery("q", Plain())],
                from: new FromSubquery("q"),
                select: [new SelectItemProjection("id", new FieldInteger("q", aliases[0]))]
            ),
            "first input" => new MainCombinedQueryUnionAll([Plain(), Id1()]),
            "second input" => new MainCombinedQueryUnionAll([Id1(), Plain()]),
            "seed" => Recursive(Plain(), Next()),
            _ => Recursive(
                Id1(),
                new PlainNextQuery(
                    from: from,
                    joins: [TreeJoin(fromAlias ?? Table), .. all],
                    where: where,
                    select: [new SelectItemRow("id", new FieldInteger(source, "id"))]
                )
            ),
        };
    }

    private static Join TreeJoin(string source = Table)
    {
        return new JoinSubquery(
            JoinKind.Inner,
            "tree",
            new EqualDecimalRow(
                new FieldInteger(source, "id"),
                new AddIntegerRow([new FieldInteger("tree", "id"), new LiteralInteger(1)])
            )
        );
    }

    // A clean next: the table joined to the tree.
    private static PlainNextQuery Next()
    {
        return new PlainNextQuery(
            from: new FromEntity(Table),
            joins: [TreeJoin()],
            select: [new SelectItemRow("id", new FieldInteger(Table, "id"))]
        );
    }

    private static PureQLQuery Recursive(Query seed, NextQuery next)
    {
        return new MainPlainQueryWithoutPagination(
            subqueries:
            [
                new SubqueryRecursive(
                    "tree",
                    new Recursion(seed, next, new RecursionMaxDepth(3L))
                ),
            ],
            from: new FromSubquery("tree"),
            select: [Id("tree")]
        );
    }

    // Grouped by the integer id as k, the reference of key declaring an
    // integer or a string.
    private static PureQLQuery Grouped(string place, string key, bool integer)
    {
        FieldInteger id = new(Table, "id");
        return place switch
        {
            "select" => new MainGroupedQueryWithoutPagination(
                from: new FromEntity(Table),
                groupBy: [new GroupKey("k", id)],
                select:
                [
                    integer
                        ? new SelectItemGroup("k", new KeyInteger(key))
                        : new SelectItemGroup("k", new KeyString(key)),
                ]
            ),
            "having" => new MainGroupedQueryWithoutPagination(
                from: new FromEntity(Table),
                groupBy: [new GroupKey("k", id)],
                having: integer
                    ? new GreaterThanDecimalGroup(new KeyInteger(key), new LiteralInteger(0))
                    : new GreaterThanDecimalGroup(
                        new LengthIntegerGroup(new KeyString(key)),
                        new LiteralInteger(0)
                    ),
                select: [new SelectItemGroup("n", new CountGroup())]
            ),
            _ => new MainGroupedQueryWithoutPagination(
                from: new FromEntity(Table),
                groupBy: [new GroupKey("k", id)],
                select: [new SelectItemGroup("n", new CountGroup())],
                orderBy:
                [
                    new OrderItemGroupExpression(
                        integer ? new KeyInteger(key) : new KeyString(key)
                    ),
                ]
            ),
        };
    }

    private static PureQLQuery Distinct(string place, string column)
    {
        Query Plain()
        {
            return new PlainQueryWithoutPaginationWithoutOrderBy(
                from: new FromEntity(Table),
                select: [Id(Table)],
                distinctBy: [column]
            );
        }

        return place switch
        {
            "main" => new MainPlainQueryWithoutPagination(
                from: new FromEntity(Table),
                select: [Id(Table)],
                distinctBy: [column]
            ),
            "subquery" => Reading(
                [new SubqueryQuery("q", Plain())],
                new FromSubquery("q"),
                [],
                null,
                "q"
            ),
            "first input" => new MainCombinedQueryUnionAll([Plain(), Ids()]),
            "second input" => new MainCombinedQueryUnionAll([Ids(), Plain()]),
            _ => Recursive(
                Plain(),
                new PlainNextQuery(
                    from: new FromEntity(Table),
                    joins: [TreeJoin()],
                    select: [new SelectItemRow("id", new FieldInteger(Table, "id"))]
                )
            ),
        };
    }

    private static PureQLQuery PagedSubquery(string column)
    {
        return Reading(
            [
                new SubqueryQuery(
                    "q",
                    new PlainQueryWithPagination(
                        from: new FromEntity(Table),
                        select: [Id(Table)],
                        orderBy: [new OrderItemProjectionColumn(column)],
                        pagination: new Pagination(take: 2L)
                    )
                ),
            ],
            new FromSubquery("q"),
            [],
            null,
            "q"
        );
    }
}
