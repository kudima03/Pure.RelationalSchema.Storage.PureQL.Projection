using System.Globalization;
using System.Reflection;
using Pure.RelationalSchema.Abstractions.ColumnType;
using Pure.RelationalSchema.ColumnType;
using Pure.RelationalSchema.Storage.Abstractions;
using PureQL.CSharp.Model;
using PureQL.CSharp.Model.Fields;
using PureQL.CSharp.Model.GroupExpressions;
using PureQL.CSharp.Model.Literals;
using PureQL.CSharp.Model.ProjectionExpressions;
using PureQL.CSharp.Model.RowExpressions;
using PureQL.CSharp.Model.TotalExpressions;
using IParameter = Pure.RelationalSchema.Storage.PureQL.Projection.Parameters.Abstractions.Parameter.IParameter;

namespace Pure.RelationalSchema.Storage.PureQL.Projection.Tests.Data;

// One expression over a few operand values and the value the specification
// defines for it, checked however the operands arrive (a form) and wherever
// the expression stands (a place).
//
// The expression is written once, apart from the model's records: an
// operator by the name of its record without "Nullable" and without its
// context (AddInteger, SubstringString), over operands named as the record's
// constructor names them. The record is found by reflection for the context
// of the place, and declared nullable exactly when the specification says it
// is: a lifted operator when an operand is, coalesce when every operand is.
//
// A form says where each operand comes from: a literal (folded when the
// projection is built), a stored cell read through a field declared non-null
// or nullable, or a parameter declared non-null or nullable. An operand
// without a value is a null literal, an empty cell or a typed null.
//
// A place puts the expression in a clause and reads its value back: as a
// cell where the clause gives one, by the rows equal(expression, expected)
// keeps and notEqual drops in a condition, and for a sort key and a partition
// key by a second row whose key is the expected literal, which the two rows
// then share.
internal sealed class ParityCase(
    string result,
    string expected,
ParityCase.Node expression,
    params (string Type, string? Text)[] operands
    )
{
    public const string Null = "NULL";

    public const string Error = "error";

    private const string Row = "Row";

    private const string Projection = "Projection";

    private const string Group = "Group";

    private readonly string _result = result;

    private readonly string _expected = expected;

    private readonly Node _expression = expression;

    private readonly (string Type, string? Text)[] _operands = operands;

    // Each form names the source of the first operand, then of the others.
    public static IReadOnlyList<string> Forms { get; } =
        [
            "literals",
            "fields",
            "nullable fields",
            "parameters",
            "nullable parameters",
            "literal then fields",
            "field then literals",
            "parameter then fields",
            "field then parameters",
            "nullable field then literals",
        ];

    public static IReadOnlyList<string> Places { get; } =
        [
            "select",
            "where",
            "group key",
            "join on",
            "group select",
            "having",
            "total",
            "order by",
            "inline rows",
            "recursive seed",
            "partition by",
        ];

    // An operand, from wherever the form reads it.
    public static Node V(int index)
    {
        return new Slot(index, false, false);
    }

    // An operand that is never declared nullable, as a removable of trim.
    public static Node Required(int index)
    {
        return new Slot(index, true, false);
    }

    // An operand that is a literal or a parameter only, as a regular
    // expression is.
    public static Node Fixed(int index)
    {
        return new Slot(index, true, true);
    }

    public static Node Lit(string type, string? text)
    {
        return new Literal(type, text);
    }

    // A lifted operator: nullable exactly when one of its operands is, or
    // one of those named in over (the branches of if).
    public static Node Op(string name, params (string Name, object Value)[] operands)
    {
        return new Operator(name, Rule.Any, false, operands, []);
    }

    public static Node Over(
        string[] over,
        string name,
        params (string Name, object Value)[] operands
    )
    {
        return new Operator(name, Rule.Any, false, operands, over);
    }

    // coalesce: nullable exactly when every operand is.
    public static Node Every(string name, params (string Name, object Value)[] operands)
    {
        return new Operator(name, Rule.Every, false, operands, []);
    }

    // An operator whose record has one name and one nullability whatever its
    // operands declare: a comparison, tryAsInteger, nullIfEqual.
    public static Node Named(
        string name,
        bool nullable,
        params (string Name, object Value)[] operands
    )
    {
        return new Operator(name, Rule.Named, nullable, operands, []);
    }

    // Whether a row of InlineData on a skipped theory of the test class
    // names these values: a deviation that is kept apart, with its reason.
    public static bool Skipped(Type tests, params string[] row)
    {
        return tests
            .GetMethods()
            .Where(method => method.GetCustomAttribute<TheoryAttribute>()?.Skip is not null)
            .SelectMany(method =>
                method
                    .GetCustomAttributes<InlineDataAttribute>()
                    .SelectMany(data => data.GetData(method))
            )
            .Any(data => data.Select(value => $"{value}").SequenceEqual(row));
    }

    // Checks the case in a place in every form that applies there, but for
    // the forms a skipped theory of the test class lists for it.
    public void CheckForms(Type tests, string name, string place = "select")
    {
        foreach (string form in Forms.Where(form => Applies(form, place)))
        {
            if (!Skipped(tests, name, form) && !Skipped(tests, name, place, form))
            {
                Check(form, place);
            }
        }
    }

    // Whether a form differs from the others for this case in this place: a
    // mix needs two operands, the cells of inline rows are literals or
    // parameters, and a nullable field cannot hold an empty string, which is
    // the storage layer's NULL.
    public bool Applies(string form, string place)
    {
        bool mix = form.Contains(" then ", StringComparison.Ordinal);
        bool fields = form.Contains("field", StringComparison.Ordinal);
        bool empty = Enumerable
            .Range(0, _operands.Length)
            .Any(index =>
                _operands[index] == ("string", "") && Sources(form, index) == 'N'
            );

        return !(mix && _operands.Length < 2)
            && !(fields && place == "inline rows")
            && !empty
            && !(_operands.Length == 0 && form != "literals");
    }

    public void Check(string form, string place)
    {
        Run(form, place, _expression, _result, _expected);

        // A result cell holds the empty text for a null and for an empty
        // string alike, so a string is also compared with null.
        if (_result == "string" && _expected != Error && place != "join on")
        {
            Run(
                form,
                place,
                Named("EqualString", false, ("left", _expression), ("right", Lit("string", null))),
                "boolean",
                _expected == Null ? "true" : "false"
            );
        }
    }

    private void Run(string form, string place, Node expression, string result, string expected)
    {
        Builder builder = new(this, form, place);
        string text = result == "string" && expected == Null ? "" : expected;

        foreach (
            (PureQLQuery query, Func<IReadOnlyList<IRow>, string> read) in builder.Probes(
                expression,
                result,
                expected,
                text
            )
        )
        {
            PureQLProjection? projection = null;
            Exception? built = Record.Exception(() =>
                projection =
                    builder.Parameters.Count == 0
                        ? new PureQLProjection(builder.Tables(), query)
                        : new PureQLProjection(builder.Tables(), query, builder.Parameters)
            );

            Assert.True(
                built is null,
                $"{form}, {place}: fails when it is built, not when it runs: {built}"
            );

            if (expected == Error)
            {
                Exception? error = Record.Exception(() => projection!.ToList());

                Assert.True(
                    error
                        is ArithmeticException
                            or ArgumentException
                            or FormatException
                            or TimeZoneNotFoundException,
                    $"{form}, {place}: expected an execution error, got "
                        + (error is null ? "rows" : error.ToString())
                );
            }
            else
            {
                string actual;

                try
                {
                    actual = read([.. projection!]);
                }
                catch (Exception error)
                    when (error is not Xunit.Sdk.XunitException)
                {
                    actual = $"{error.GetType().Name}: {error.Message}";
                }

                Assert.True(
                    text == actual,
                    $"{form}, {place}: expected '{text}', got '{actual}'"
                );
            }
        }
    }

    // L a literal, F a field, N a nullable field, P a parameter, Q a
    // nullable parameter.
    private static char Sources(string form, int index)
    {
        (char first, char others) = form switch
        {
            "literals" => ('L', 'L'),
            "fields" => ('F', 'F'),
            "nullable fields" => ('N', 'N'),
            "parameters" => ('P', 'P'),
            "nullable parameters" => ('Q', 'Q'),
            "literal then fields" => ('L', 'F'),
            "field then literals" => ('F', 'L'),
            "parameter then fields" => ('P', 'F'),
            "field then parameters" => ('F', 'P'),
            "nullable field then literals" => ('N', 'L'),
            _ => throw new ArgumentException($"No form '{form}'."),
        };

        return index == 0 ? first : others;
    }

    private static string Pascal(string type)
    {
        return char.ToUpperInvariant(type[0]) + type[1..];
    }

    private static Type Model(string space, string name)
    {
        return typeof(LiteralInteger).Assembly.GetType(
                $"PureQL.CSharp.Model.{space}.{name}"
            ) ?? throw new InvalidOperationException($"The model has no {space}.{name}.");
    }

    // A record of the model built from operands given by the names of its
    // constructor's parameters; an operand it does not name has its default.
    private static object Create(Type type, params (string Name, object Value)[] operands)
    {
        ConstructorInfo constructor = type.GetConstructors().Single();
        ParameterInfo[] parameters = constructor.GetParameters();

        foreach ((string name, object _) in operands)
        {
            Assert.True(
                parameters.Any(parameter => Is(parameter, name)),
                $"{type.Name} has no operand '{name}'."
            );
        }

        return constructor.Invoke(
            [
                .. parameters.Select(parameter =>
                    operands.Any(operand => Is(parameter, operand.Name))
                        ? As(
                            operands.Single(operand => Is(parameter, operand.Name)).Value,
                            parameter.ParameterType
                        )
                        : parameter.DefaultValue
                ),
            ]
        );
    }

    private static bool Is(ParameterInfo parameter, string name)
    {
        return string.Equals(parameter.Name, name, StringComparison.OrdinalIgnoreCase);
    }

    // A value as a constructor takes it: itself, a list of its items, or
    // the union it is a case of.
    private static object As(object value, Type target)
    {
        Type type = Nullable.GetUnderlyingType(target) ?? target;

        if (type.IsInstanceOfType(value) && value is not object[])
        {
            return value;
        }

        if (value is object[] items)
        {
            Type item = type.GetGenericArguments()[0];
            Array array = Array.CreateInstance(item, items.Length);

            for (int index = 0; index < items.Length; index++)
            {
                array.SetValue(As(items[index], item), index);
            }

            return array;
        }

        ConstructorInfo? union = type.GetConstructor([value.GetType()]);

        Assert.True(union is not null, $"A {value.GetType().Name} is not a {type.Name}.");

        return union.Invoke([value]);
    }

    private static T As<T>(object value)
    {
        return (T)As(value, typeof(T));
    }

    private static object LiteralOf(string type, string? text)
    {
        CultureInfo invariant = CultureInfo.InvariantCulture;

        return text is null ? Create(Model("Literals", $"Literal{Pascal(type)}Nullable"))
            : type switch
            {
                "integer" => new LiteralInteger(long.Parse(text, invariant)),
                "decimal" => new LiteralDecimal(decimal.Parse(text, invariant)),
                "string" => new LiteralString(text),
                "boolean" => new LiteralBoolean(text == "true"),
                "date" => new LiteralDate(DateOnly.ParseExact(text, "yyyy-MM-dd", invariant)),
                "time" => new LiteralTime(TimeOnly.Parse(text, invariant)),
                "datetime" => new LiteralDatetime(
                    DateTimeOffset.Parse(text, invariant, DateTimeStyles.AssumeUniversal)
                ),
                "uuid" => new LiteralUuid(Guid.Parse(text)),
                _ => throw new ArgumentException($"No type '{type}'."),
            };
    }

    private static IColumnType Column(string type)
    {
        return type switch
        {
            "integer" => new LongColumnType(),
            "decimal" => new DoubleColumnType(),
            "string" => new StringColumnType(),
            "boolean" => new BoolColumnType(),
            "date" => new DateColumnType(),
            "time" => new TimeColumnType(),
            "datetime" => new DateTimeColumnType(),
            "uuid" => new UuidColumnType(),
            _ => throw new ArgumentException($"No type '{type}'."),
        };
    }

    // A value of the type that an expression failing with an error is
    // compared with.
    private static string Witness(string type)
    {
        return type switch
        {
            "integer" or "decimal" => "0",
            "string" => "x",
            "boolean" => "true",
            "date" => "2000-01-01",
            "time" => "00:00:00",
            "datetime" => "2000-01-01T00:00:00Z",
            _ => "00000000-0000-0000-0000-000000000000",
        };
    }

    public abstract record Node;

    private sealed record Slot(int Index, bool Required, bool Fixed) : Node;

    private sealed record Literal(string Type, string? Text) : Node;

    private sealed record Operator(
        string Name,
        Rule Rule,
        bool Nullable,
        (string Name, object Value)[] Operands,
        string[] Over
    ) : Node;

    private enum Rule
    {
        Any,
        Every,
        Named,
    }

    // The queries of one case in one form and place.
    private sealed class Builder(ParityCase parity, string form, string place)
    {
        private readonly ParityCase _case = parity;

        private readonly string _form = form;

        private readonly string _place = place;

        private readonly List<GroupKey> _keys = [];

        private readonly List<RowItem> _cells = [];

        public Dictionary<string, IParameter> Parameters { get; } = [];

        // The operands in one stored row, next to the row a sort key or a
        // partition key is compared with (ref), and the expected value in a
        // table of its own, which a join reads.
        public IStoredSchemaDataSet[] Tables()
        {
            (string Type, string? Text)[] operands = _case._operands;
            string[] cells = [.. operands.Select(operand => operand.Text ?? "")];
            bool two = _place is "order by" or "partition by";
            bool known = _case._expected is not (Null or Error);

            return
            [
                new InlineTable(
                    "t",
                    "values",
                    [
                        ("id", new LongColumnType()),
                        ("ref", new BoolColumnType()),
                        .. operands.Select((operand, index) =>
                            ($"v{index}", Column(operand.Type))
                        ),
                    ]
                ).With(
                    two
                        ? [["1", "true", .. cells], ["2", "false", .. cells]]
                        : [["1", "false", .. cells]]
                ),
                new InlineTable(
                    "u",
                    "expected",
                    ("id", new LongColumnType()),
                    ("x", Column(_case._result))
                ).With(["1", known ? _case._expected : ""]),
            ];
        }

        public IEnumerable<(PureQLQuery, Func<IReadOnlyList<IRow>, string>)> Probes(
            Node expression,
            string result,
            string expected,
            string text
        )
        {
            string type = Pascal(result);
            string compared = result == "integer" ? "Decimal" : type;
            bool known = expected is not (Null or Error);
            Node literal = Lit(
                result,
                expected == Null ? null
                    : expected == Error ? Witness(result)
                    : expected
            );
            FromEntity from = new("t.values");
            FieldInteger id = new("t.values", "id");

            Node Compared(string name, Node right)
            {
                return Named(name + compared, false, ("left", expression), ("right", right));
            }

            Node Choice()
            {
                return Over(
                    ["then", "else"],
                    $"If{type}",
                    ("then", literal),
                    ("else", expression),
                    ("condition", new FieldBoolean("t.values", "ref"))
                );
            }

            object Field(string source, string name)
            {
                return Create(
                    Model(
                        "Fields",
                        $"Field{type}{(Nullable(expression, Row) ? "Nullable" : "")}"
                    ),
                    ("source", source),
                    ("field", name)
                );
            }

            string Cell(IReadOnlyList<IRow> rows)
            {
                string cell = Assert.Single(ResultColumn.Texts(rows, "value"));

                return cell.Length == 0 && result != "string" ? Null
                    : result == "boolean" ? cell.ToLowerInvariant()
                    : cell;
            }

            Func<IReadOnlyList<IRow>, string> Count(int count)
            {
                return rows => rows.Count == count ? text : $"{rows.Count} rows";
            }

            Func<IReadOnlyList<IRow>, string> Ids(string ids)
            {
                return rows =>
                {
                    string order = string.Join(",", ResultColumn.Texts(rows, "value"));

                    return order == ids ? text : $"the rows in the order {order}";
                };
            }

            SelectItemProjection[] Selected(Node node)
            {
                return [new SelectItemProjection("value", Built<ExprProjection>(node))];
            }

            SelectItemProjection[] one = [new SelectItemProjection("value", id)];

            switch (_place)
            {
                case "select":
                    yield return (
                        new MainPlainQueryWithoutPagination(from, Selected(expression)),
                        Cell
                    );
                    break;
                case "where":
                    foreach ((string name, int rows) in new[] { ("Equal", 1), ("NotEqual", 0) })
                    {
                        yield return (
                            new MainPlainQueryWithoutPagination(
                                from,
                                one,
                                where: Built<BooleanRow>(Compared(name, literal))
                            ),
                            Count(rows)
                        );
                    }

                    break;
                case "join on":
                    object joined = Create(
                        Model("Fields", $"Field{type}{(known ? "" : "Nullable")}"),
                        ("source", "u.expected"),
                        ("field", "x")
                    );

                    foreach ((string name, int rows) in new[] { ("Equal", 1), ("NotEqual", 0) })
                    {
                        object on = Build(
                            Named(
                                name + compared,
                                false,
                                ("left", expression),
                                ("right", joined)
                            ),
                            Row
                        );

                        yield return (
                            new MainPlainQueryWithoutPagination(
                                from,
                                one,
                                joins:
                                [
                                    new JoinEntity(
                                        JoinKind.Inner,
                                        "u.expected",
                                        As<BooleanRow>(on)
                                    ),
                                ]
                            ),
                            Count(rows)
                        );
                    }

                    break;
                case "group key":
                    object key = Create(
                        Model(
                            "Keys",
                            $"Key{type}{(Nullable(expression, Row) ? "Nullable" : "")}"
                        ),
                        ("key", "k")
                    );

                    yield return (
                        new MainGroupedQueryWithoutPagination(
                            from,
                            [new GroupKey("k", Built<ExprRow>(expression))],
                            [new SelectItemGroup("value", As<ExprGroup>(key))]
                        ),
                        Cell
                    );
                    break;
                case "group select":
                    ExprGroup grouped = As<ExprGroup>(Build(expression, Group));

                    yield return (
                        new MainGroupedQueryWithoutPagination(
                            from,
                            [new GroupKey("id", id), .. _keys],
                            [new SelectItemGroup("value", grouped)]
                        ),
                        Cell
                    );
                    break;
                case "having":
                    foreach ((string name, int rows) in new[] { ("Equal", 1), ("NotEqual", 0) })
                    {
                        _keys.Clear();
                        BooleanGroup having = As<BooleanGroup>(
                            Build(Compared(name, literal), Group)
                        );

                        yield return (
                            new MainGroupedQueryWithoutPagination(
                                from,
                                [new GroupKey("id", id), .. _keys],
                                [new SelectItemGroup("value", new CountGroup())],
                                having: having
                            ),
                            Count(rows)
                        );
                    }

                    break;
                case "total":
                    object max = Create(
                        Model("TotalExpressions", $"Max{type}NullableTotal"),
                        ("selector", Build(expression, Row))
                    );

                    yield return (
                        new MainTotalQuery(
                            from,
                            [new SelectItemTotal("value", As<ExprTotal>(max))]
                        ),
                        Cell
                    );
                    break;
                case "order by":
                    foreach (
                        (SortDirection direction, string ids) in new[]
                        {
                            (SortDirection.Asc, "1,2"),
                            (SortDirection.Desc, "2,1"),
                        }
                    )
                    {
                        yield return (
                            new MainPlainQueryWithoutPagination(
                                from,
                                one,
                                orderBy:
                                [
                                    new OrderItemProjectionExpression(
                                        Built<ExprProjection>(Choice())
                                    ),
                                    new OrderItemProjectionExpression(id, direction),
                                ]
                            ),
                            Ids(ids)
                        );
                    }

                    break;
                case "inline rows":
                    SelectItemProjection[] read = Selected(expression);

                    if (_cells.Count == 0)
                    {
                        _cells.Add(new RowItem("none", new LiteralInteger(0)));
                    }

                    yield return (
                        new MainPlainQueryWithoutPagination(
                            new FromSubquery("cells"),
                            read,
                            subqueries: [new SubqueryRows("cells", [_cells])]
                        ),
                        Cell
                    );
                    break;
                case "recursive seed":
                    Recursion recursion = new(
                        new PlainQueryWithoutPaginationWithoutOrderBy(
                            from,
                            Selected(expression)
                        ),
                        new PlainNextQuery(
                            new FromSubquery("r"),
                            [new SelectItemRow("value", As<ExprRow>(Field("r", "value")))],
                            where: new LiteralBoolean(false)
                        ),
                        1L
                    );

                    yield return (
                        new MainPlainQueryWithoutPagination(
                            new FromSubquery("r"),
                            [
                                new SelectItemProjection(
                                    "value",
                                    As<ExprProjection>(Field("r", "value"))
                                ),
                            ],
                            subqueries: [new SubqueryRecursive("r", recursion)]
                        ),
                        Cell
                    );
                    break;
                case "partition by":
                    yield return (
                        new MainPlainQueryWithoutPagination(
                            from,
                            [
                                new SelectItemProjection(
                                    "value",
                                    new CountProjection(
                                        over: new WindowWithoutFrameWithoutRange([
                                            Built<ExprRow>(Choice()),
                                        ])
                                    )
                                ),
                            ]
                        ),
                        rows =>
                        {
                            string sizes = string.Join(
                                ",",
                                ResultColumn.Texts(rows, "value")
                            );

                            return sizes == "2,2" ? text : $"partitions of {sizes} rows";
                        }
                    );
                    break;
                default:
                    throw new ArgumentException($"No place '{_place}'.");
            }
        }

        private T Built<T>(Node node)
        {
            string context = typeof(T).Name.Contains(Projection, StringComparison.Ordinal)
                ? Projection
                : Row;

            return As<T>(Build(node, context));
        }

        private object Build(Node node, string context)
        {
            return node switch
            {
                Slot slot => Operand(slot, context),
                Literal literal => LiteralOf(literal.Type, literal.Text),
                Operator named => Create(
                    Model(
                        $"{context}Expressions",
                        named.Name
                            + (
                                named.Rule != Rule.Named && Nullable(named, context)
                                    ? "Nullable"
                                    : ""
                            )
                            + context
                    ),
                    [
                        .. named.Operands.Select(operand =>
                            (
                                operand.Name,
                                operand.Value switch
                                {
                                    Node one => Build(one, context),
                                    Node[] list => list.Select(item => Build(item, context))
                                        .ToArray(),
                                    object other => other, _ => throw new NotImplementedException(), }
                            )
                        ),
                    ]
                ),
                _ => throw new ArgumentException($"No node {node}."),
            };
        }

        private bool Nullable(Node node, string context)
        {
            if (node is not Operator named)
            {
                return node is Literal literal
                    ? literal.Text is null
                    : Source((Slot)node) is 'N' or 'Q' or 'Z';
            }

            IEnumerable<bool> operands = named
                .Operands.Where(operand =>
                    named.Over.Length == 0 || named.Over.Contains(operand.Name)
                )
                .SelectMany(operand =>
                    operand.Value is Node one ? [one]
                    : operand.Value is Node[] list ? list
                    : []
                )
                .Select(operand => Nullable(operand, context));

            return named.Rule == Rule.Named ? named.Nullable
                : named.Rule == Rule.Every ? operands.All(nullable => nullable)
                : operands.Any(nullable => nullable);
        }

        // Where an operand comes from: the source its form names, nullable
        // when it has no value, never nullable when the operator takes no
        // null there, a literal (Z a null one) or a parameter where nothing
        // else may stand, and a cell of an inline row in that place.
        private char Source(Slot slot)
        {
            char source = Sources(_form, slot.Index);
            bool missing = _case._operands[slot.Index].Text is null;

            source =
                slot.Fixed || _place == "inline rows"
                    ? source switch
                    {
                        'F' or 'N' => 'L',
                        _ => source,
                    }
                    : source;
            source = missing
                ? source switch
                {
                    'L' => 'Z',
                    'F' => 'N',
                    'P' => 'Q',
                    _ => source,
                }
                : source;

            return slot.Required
                ? source switch
                {
                    'N' => 'F',
                    'Q' => 'P',
                    _ => source,
                }
                : source;
        }

        private object Operand(Slot slot, string context)
        {
            (string type, string? text) = _case._operands[slot.Index];
            string name = $"v{slot.Index}";
            char source = Source(slot);
            string nullable = source is 'N' or 'Q' or 'Z' ? "Nullable" : "";
            string typed = Pascal(type) + nullable;
            bool cell = _place == "inline rows" && !slot.Fixed;
            object value = source is 'L' or 'Z' ? LiteralOf(type, text)
                : source is 'P' or 'Q'
                    ? Create(Model("Parameters", $"Param{typed}"), ("param", name))
                : Create(
                    Model("Fields", $"Field{typed}"),
                    ("source", "t.values"),
                    ("field", name)
                );

            if (source is 'P' or 'Q')
            {
                Parameters[name] = text is null
                    ? new TextParameter(new TextParameterType(type, true), "")
                    : new TextParameter(type, text);
            }

            if (cell)
            {
                if (_cells.All(item => item.Alias != name))
                {
                    _cells.Add(new RowItem(name, As<global::PureQL.CSharp.Model.Cell>(value)));
                }

                return Create(
                    Model("Fields", $"Field{typed}"),
                    ("source", "cells"),
                    ("field", name)
                );
            }

            if (source is 'F' or 'N' && context == Group)
            {
                if (_keys.All(key => key.Alias != name))
                {
                    _keys.Add(new GroupKey(name, As<ExprRow>(value)));
                }

                return Create(Model("Keys", $"Key{typed}"), ("key", name));
            }

            return value;
        }
    }
}
