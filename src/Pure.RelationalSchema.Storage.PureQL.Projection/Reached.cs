namespace Pure.RelationalSchema.Storage.PureQL.Projection;

// How an operand leads to what is evaluated after it: an if to a branch, an
// and or an or to its next condition, a coalesce to its next operand.
internal enum Leads
{
    True,
    NotTrue,
    Null,
}

// One step of the way to a window function: an operand evaluated before it,
// and what that operand must give for the function to be evaluated.
internal sealed record Step(object Operand, Leads When);

// The rows a window function of a plain query is evaluated for. Evaluation
// is lazy where the specification says so: if evaluates only the branch it
// takes, coalesce stops at its first non-null operand, and stops at the first
// false condition and or at the first true. The window functions are
// computed before the select that reads them, each by a pass over the rows,
// so a function written under one of those operators is computed only for
// the rows that reach it: those for which every step of a way down to it,
// from the column or the sort key it is written in, leads on. A function
// that some way reaches with no step is computed for every row.
//
// A step may read window functions itself, so the functions come in an order
// in which each follows those its steps read. Model nodes written once and
// used in several places may leave no such order; a function is then
// computed for every row, as one without steps is.
internal sealed class Reached
{
    private readonly Dictionary<object, List<IReadOnlyList<Step>>> _ways = [with(
        ReferenceEqualityComparer.Instance
    )];

    private readonly List<object> _found = [];

    private Reached() { }

    // The window functions of the expressions, in the order to compute them,
    // each with the ways that reach it, or with null when it is computed for
    // every row.
    public static IReadOnlyList<(
        object Function,
        IReadOnlyList<IReadOnlyList<Step>>? Ways
    )> In(IEnumerable<object> expressions)
    {
        Reached reached = new();

        foreach (
            object expression in expressions.Distinct(ReferenceEqualityComparer.Instance)
        )
        {
            reached.Walk(expression, []);
        }

        return reached.Ordered();
    }

    private void Walk(object node, IReadOnlyList<Step> way)
    {
        object leaf = ModelNode.Unwrap(node);

        if (Windows.IsFunction(leaf))
        {
            if (!_ways.TryGetValue(leaf, out List<IReadOnlyList<Step>>? ways))
            {
                _ways[leaf] = ways = [];
                _found.Add(leaf);
            }

            ways.Add(way);
            return;
        }

        switch (Operator.Name(leaf.GetType()))
        {
            case "If":
                object condition = ModelNode.Child(leaf, "Condition");
                Walk(condition, way);
                Walk(ModelNode.Child(leaf, "Then"), [.. way, new(condition, Leads.True)]);
                Walk(
                    ModelNode.Child(leaf, "Else"),
                    [.. way, new(condition, Leads.NotTrue)]
                );
                break;
            case "And":
                Walk(ModelNode.Children(leaf, "Conditions"), way, Leads.True);
                break;
            case "Or":
                Walk(ModelNode.Children(leaf, "Conditions"), way, Leads.NotTrue);
                break;
            case "Coalesce":
                Walk(ModelNode.Children(leaf, "Values"), way, Leads.Null);
                break;
            default:
                foreach (object operand in ModelNode.Operands(leaf))
                {
                    Walk(operand, way);
                }

                break;
        }
    }

    // Operands evaluated in turn, each only when every one before it leads on.
    private void Walk(IEnumerable<object> operands, IReadOnlyList<Step> way, Leads when)
    {
        List<Step> reached = [.. way];

        foreach (object operand in operands)
        {
            Walk(operand, [.. reached]);
            reached.Add(new Step(operand, when));
        }
    }

    private List<(object, IReadOnlyList<IReadOnlyList<Step>>?)> Ordered()
    {
        List<(object, IReadOnlyList<IReadOnlyList<Step>>?)> ordered = [];
        HashSet<object> placed = [with(ReferenceEqualityComparer.Instance)];
        HashSet<object> open = [with(ReferenceEqualityComparer.Instance)];

        void place(object function)
        {
            if (placed.Contains(function))
            {
                return;
            }

            List<IReadOnlyList<Step>> ways = _ways[function];
            bool always = ways.Any(way => way.Count == 0);
            _ = open.Add(function);

            foreach (object read in always ? [] : Read(ways))
            {
                if (open.Contains(read))
                {
                    always = true;
                    break;
                }

                place(read);
            }

            _ = open.Remove(function);
            _ = placed.Add(function);
            ordered.Add((function, always ? null : ways));
        }

        foreach (object function in _found)
        {
            place(function);
        }

        return ordered;
    }

    // The window functions the steps of the ways read.
    private static IEnumerable<object> Read(List<IReadOnlyList<Step>> ways)
    {
        return ways.SelectMany(way => way)
            .SelectMany(step =>
                ModelNode.Nodes(step.Operand, node => !Windows.IsFunction(node))
            )
            .Where(Windows.IsFunction)
            .Distinct(ReferenceEqualityComparer.Instance);
    }
}
