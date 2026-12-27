using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ErpStandIn;

public sealed class ODataException(string message) : Exception(message);

/// <summary>One entity: plain properties, and the lists that $expand can ask for.</summary>
public sealed record Entity(string Type, string Key, Dictionary<string, object?> Properties, Dictionary<string, List<Entity>> Children);

/// <summary>
/// The small part of OData V2 that the stand-in speaks: $filter with comparisons joined by "and", $orderby, $top, $skip,
/// $expand, $inlinecount and the JSON format. Anything else is refused, so that the portal cannot come to rely on it.
/// </summary>
public static partial class OData
{
    private static readonly string[] Options = ["$filter", "$orderby", "$top", "$skip", "$expand", "$inlinecount", "$format", "sap-client"];

    [GeneratedRegex(@"^\s*(\w+)\s+(eq|ne|gt|ge|lt|le)\s+(datetimeoffset'[^']*'|datetime'[^']*'|'(?:[^']|'')*')\s*(?:and\s+|$)")]
    private static partial Regex Comparison();

    public static JsonObject List(IEnumerable<Entity> all, IQueryCollection query, string serviceUrl, string set, int maxPageSize)
    {
        foreach (string option in query.Keys.Where(k => !Options.Contains(k)))
        {
            throw new ODataException($"System query option '{option}' is not supported");
        }

        var entities = Filter(all, query["$filter"]).ToList();
        int count = entities.Count;
        entities = Order(entities, query["$orderby"]);
        entities = entities.Skip(Number(query["$skip"], 0)).Take(Math.Min(Number(query["$top"], int.MaxValue), maxPageSize)).ToList();

        var result = new JsonObject
        {
            ["results"] = new JsonArray(entities.Select(e => (JsonNode)Render(e, serviceUrl, set, Paths(query["$expand"]))).ToArray()),
        };
        if (query["$inlinecount"] == "allpages")
        {
            result["__count"] = count.ToString(CultureInfo.InvariantCulture);
        }

        return new JsonObject { ["d"] = result };
    }

    public static JsonObject Single(Entity entity, IQueryCollection query, string serviceUrl, string set) =>
        new() { ["d"] = Render(entity, serviceUrl, set, Paths(query["$expand"])) };

    private static List<string[]> Paths(string? expand) =>
        string.IsNullOrEmpty(expand) ? [] : expand.Split(',').Select(p => p.Trim().Split('/')).ToList();

    private static JsonObject Render(Entity entity, string serviceUrl, string set, List<string[]> expand)
    {
        string uri = $"{serviceUrl}/{set}({entity.Key})";
        var json = new JsonObject
        {
            ["__metadata"] = new JsonObject { ["id"] = uri, ["uri"] = uri, ["type"] = entity.Type },
        };
        foreach (var (name, value) in entity.Properties)
        {
            json[name] = value switch
            {
                null => null,
                string text => text,
                // Decimals travel as strings in OData V2, so that nobody reads them into a float.
                decimal number => number.ToString(CultureInfo.InvariantCulture),
                DateOnly date => $"/Date({Milliseconds(new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero))})/",
                DateTimeOffset time => $"/Date({Milliseconds(time)}+0000)/",
                _ => throw new InvalidOperationException($"No rendering for {value.GetType()}"),
            };
        }

        foreach (string wanted in expand.Select(p => p[0]).Where(p => !entity.Children.ContainsKey(p)))
        {
            throw new ODataException($"Invalid navigation property '{wanted}'");
        }

        foreach (var (name, children) in entity.Children)
        {
            var below = expand.Where(p => p[0] == name).ToList();
            json[name] = below.Count == 0
                ? new JsonObject { ["__deferred"] = new JsonObject { ["uri"] = $"{uri}/{name}" } }
                : new JsonObject
                {
                    ["results"] = new JsonArray(children
                        .Select(c => (JsonNode)Render(c, serviceUrl, c.Type.Split('.')[1].Replace("Type", ""),
                            below.Where(p => p.Length > 1).Select(p => p[1..]).ToList()))
                        .ToArray()),
                };
        }

        return json;
    }

    private static long Milliseconds(DateTimeOffset time) => time.ToUnixTimeMilliseconds();

    private static int Number(string? text, int fallback) =>
        string.IsNullOrEmpty(text) ? fallback
        : int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value
        : throw new ODataException($"'{text}' is not a number");

    private static List<Entity> Order(List<Entity> entities, string? orderBy)
    {
        if (string.IsNullOrEmpty(orderBy))
        {
            return entities;
        }

        IOrderedEnumerable<Entity>? sorted = null;
        foreach (string part in orderBy.Split(','))
        {
            string[] words = part.Trim().Split(' ');
            string name = words[0];
            bool down = words.Length > 1 && words[1] == "desc";
            object? Value(Entity e) => e.Properties.TryGetValue(name, out object? v) ? v : throw new ODataException($"Unknown property '{name}'");
            var by = Comparer<object?>.Create(Compare);
            sorted = sorted is null
                ? down ? entities.OrderByDescending(Value, by) : entities.OrderBy(Value, by)
                : down ? sorted.ThenByDescending(Value, by) : sorted.ThenBy(Value, by);
        }

        return sorted!.ToList();
    }

    private static IEnumerable<Entity> Filter(IEnumerable<Entity> entities, string? filter)
    {
        string rest = filter ?? "";
        while (rest.Trim() != "")
        {
            var match = Comparison().Match(rest);
            if (!match.Success)
            {
                throw new ODataException($"Cannot read this part of $filter: {rest}");
            }

            string name = match.Groups[1].Value, op = match.Groups[2].Value;
            object literal = Literal(match.Groups[3].Value);
            entities = entities.Where(e =>
            {
                if (!e.Properties.TryGetValue(name, out object? value))
                {
                    throw new ODataException($"Unknown property '{name}'");
                }

                if (value is null)
                {
                    return op == "ne";
                }

                if (value.GetType() != literal.GetType())
                {
                    throw new ODataException($"'{name}' cannot be compared with that kind of value");
                }

                int c = Compare(value, literal);
                return op switch { "eq" => c == 0, "ne" => c != 0, "gt" => c > 0, "ge" => c >= 0, "lt" => c < 0, _ => c <= 0 };
            });
            rest = rest[match.Length..];
        }

        return entities;
    }

    private static object Literal(string text)
    {
        string inner = text[(text.IndexOf('\'') + 1)..^1];
        try
        {
            return text[0] == '\'' ? inner.Replace("''", "'")
                : text.StartsWith("datetimeoffset", StringComparison.Ordinal)
                    ? DateTimeOffset.Parse(inner, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal)
                    : DateOnly.FromDateTime(DateTime.Parse(inner, CultureInfo.InvariantCulture));
        }
        catch (FormatException)
        {
            throw new ODataException($"Invalid value {text}");
        }
    }

    private static int Compare(object? a, object? b) => (a, b) switch
    {
        (string x, string y) => string.CompareOrdinal(x, y),
        (null, null) => 0,
        (null, _) => -1,
        (_, null) => 1,
        _ => ((IComparable)a).CompareTo(b),
    };
}
