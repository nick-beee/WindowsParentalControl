using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ParentalControl.Tests.Shared;

/// <summary>The status and the body of one answer of an admin route.</summary>
public sealed record ParityAnswer(int Status, string Body);

/// <summary>
/// One API test set for the policy routes of the web admin on its two hosts (central-policy-server task 10.3; spec
/// "The same Admin API as the PC"). The cases are in <c>admin-api-cases.json</c> next to this file. Each host runs the
/// same cases with the same request bodies:
/// <list type="bullet">
/// <item>the PC (Local Mode) in <c>tests/ParentalControl.Tests</c>, with the base <c>/api/admin</c>;</item>
/// <item>the Policy Server in <c>tests/ParentalControl.Server.Tests</c>, with the base <c>/api/admin/devices/{deviceId}</c>.</item>
/// </list>
/// The two runs happen on different machines, so the file holds the expected shapes and each host checks its answers
/// against them. The check compares the status, the keys and the JSON kinds, not the values: the texts of the PC are
/// English or Indonesian and the texts of the server are German. A null value fits each kind, because a limit can be
/// a number or null. A key that only one host sends is an error, except a key that the case names in <c>extraKeys</c>.
/// </summary>
public static class AdminApiParity
{
    public const string CasesFile = "admin-api-cases.json";

    /// <summary>Sends one request: the method, the path below the base of the host, and the JSON body or null.</summary>
    public delegate Task<ParityAnswer> Send(string method, string path, string? body);

    /// <summary>The cases of the shared file, from the output folder of the test project.</summary>
    public static JsonArray LoadCases()
    {
        var path = Path.Combine(AppContext.BaseDirectory, CasesFile);
        var root = JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8)) ?? throw new InvalidDataException(CasesFile + " is empty.");
        return root["cases"]?.AsArray() ?? throw new InvalidDataException(CasesFile + " has no cases.");
    }

    /// <summary>
    /// Runs each case in order and returns the differences (an empty list if the host fits each case).
    /// <paramref name="variables"/> holds the values of the host (for example <c>userId</c>, <c>tomorrow</c>); a case can
    /// add a value with <c>capture</c>.
    /// </summary>
    public static async Task<IReadOnlyList<string>> RunAsync(Send send, IDictionary<string, string> variables)
    {
        var errors = new List<string>();
        foreach (var node in LoadCases())
        {
            var testCase = node!.AsObject();
            var name = (string)testCase["name"]!;
            var method = (string)testCase["method"]!;
            var path = Interpolate((string)testCase["path"]!, variables);
            var body = testCase["body"] is { } bodyTemplate ? Substitute(bodyTemplate, variables)!.ToJsonString() : null;
            var expectedStatus = (int)testCase["status"]!;

            ParityAnswer answer;
            try
            {
                answer = await send(method, path, body);
            }
            catch (Exception ex)
            {
                errors.Add($"{name}: the request failed: {ex.Message}");
                continue;
            }
            if (answer.Status != expectedStatus)
            {
                errors.Add($"{name}: status {answer.Status}, expected {expectedStatus}. Body: {Shorten(answer.Body)}");
                continue;
            }

            JsonNode? actual;
            try
            {
                actual = answer.Body.Length == 0 ? null : JsonNode.Parse(answer.Body);
            }
            catch (JsonException)
            {
                errors.Add($"{name}: the body is not JSON: {Shorten(answer.Body)}");
                continue;
            }

            var extraKeys = testCase["extraKeys"]?.AsArray().Select(k => (string)k!).ToHashSet(StringComparer.Ordinal) ?? [];
            if (testCase["response"] is { } expected)
                CompareShape(expected, actual, "$", extraKeys, errors, name);

            if (testCase["capture"] is JsonObject captures)
            {
                foreach (var (variable, selector) in captures)
                {
                    var value = Select(actual, Interpolate((string)selector!, variables));
                    if (value is null)
                        errors.Add($"{name}: no value at {selector} for {variable}. Body: {Shorten(answer.Body)}");
                    else
                        variables[variable] = ValueText(value);
                }
            }
            if (testCase["expect"] is JsonObject expectations)
            {
                foreach (var (variable, value) in expectations)
                {
                    var wanted = Interpolate(ValueText(value!), variables);
                    if (!variables.TryGetValue(variable, out var got) || got != wanted)
                        errors.Add($"{name}: {variable} is {got ?? "missing"}, expected {wanted}");
                }
            }
        }
        return errors;
    }

    /// <summary>
    /// Compares the kinds: an object needs the same keys (plus the allowed extra keys), an array with a sample item
    /// needs each item to fit the sample, a value needs the same kind. A null on either side fits.
    /// </summary>
    public static void CompareShape(JsonNode? expected, JsonNode? actual, string at, IReadOnlySet<string> extraKeys, List<string> errors, string name)
    {
        if (expected is null || actual is null)
            return;
        switch (expected)
        {
            case JsonObject expectedObject:
                if (actual is not JsonObject actualObject)
                {
                    errors.Add($"{name}: {at} is {actual.GetValueKind()}, expected an object");
                    return;
                }
                foreach (var (key, value) in expectedObject)
                {
                    if (!actualObject.ContainsKey(key))
                        errors.Add($"{name}: {at}.{key} is missing");
                    else
                        CompareShape(value, actualObject[key], $"{at}.{key}", extraKeys, errors, name);
                }
                foreach (var (key, _) in actualObject)
                {
                    if (!expectedObject.ContainsKey(key) && !extraKeys.Contains(key))
                        errors.Add($"{name}: {at}.{key} is not in the shape of the cases");
                }
                return;
            case JsonArray expectedArray:
                if (actual is not JsonArray actualArray)
                {
                    errors.Add($"{name}: {at} is {actual.GetValueKind()}, expected an array");
                    return;
                }
                if (expectedArray.Count > 0)
                {
                    for (var i = 0; i < actualArray.Count; i++)
                        CompareShape(expectedArray[0], actualArray[i], $"{at}[{i}]", extraKeys, errors, name);
                }
                return;
            default:
                var want = Kind(expected.GetValueKind());
                var got = Kind(actual.GetValueKind());
                if (want != got && got != "null")
                    errors.Add($"{name}: {at} is {got}, expected {want}");
                return;
        }

        static string Kind(JsonValueKind kind) => kind switch
        {
            JsonValueKind.True or JsonValueKind.False => "boolean",
            JsonValueKind.Number => "number",
            JsonValueKind.String => "string",
            JsonValueKind.Null => "null",
            _ => kind.ToString(),
        };
    }

    /// <summary>
    /// A value of the answer: names split by dots; <c>name[key=value]</c> selects the item of the array <c>name</c>
    /// whose <c>key</c> has that value (an empty name selects in the root array).
    /// </summary>
    public static JsonNode? Select(JsonNode? root, string selector)
    {
        var current = root;
        foreach (var part in selector.Split('.'))
        {
            if (current is null)
                return null;
            var open = part.IndexOf('[', StringComparison.Ordinal);
            var name = open < 0 ? part : part[..open];
            if (name.Length > 0)
                current = current is JsonObject obj && obj.TryGetPropertyValue(name, out var child) ? child : null;
            if (open >= 0 && current is not null)
            {
                var filter = part[(open + 1)..^1];
                var eq = filter.IndexOf('=', StringComparison.Ordinal);
                var key = filter[..eq];
                var value = filter[(eq + 1)..];
                current = current is JsonArray array
                    ? array.FirstOrDefault(item => item is JsonObject o && o[key] is { } v && ValueText(v) == value)
                    : null;
            }
        }
        return current;
    }

    private static string ValueText(JsonNode node) => node.GetValueKind() switch
    {
        JsonValueKind.String => (string)node!,
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => node.ToJsonString(),
    };

    /// <summary>Replaces each <c>{name}</c> of the text with the value of the variable.</summary>
    public static string Interpolate(string text, IDictionary<string, string> variables)
    {
        foreach (var (name, value) in variables)
            text = text.Replace("{" + name + "}", value, StringComparison.Ordinal);
        return text;
    }

    /// <summary>
    /// A copy of the body template with the variables: a string that is only <c>{name}</c> of a whole number becomes that
    /// number (for example <c>"{userId}"</c>); another string gets the values in its text.
    /// </summary>
    private static JsonNode? Substitute(JsonNode? node, IDictionary<string, string> variables)
    {
        switch (node)
        {
            case null:
                return null;
            case JsonObject obj:
                var copy = new JsonObject();
                foreach (var (key, value) in obj)
                    copy[key] = Substitute(value, variables);
                return copy;
            case JsonArray array:
                var items = new JsonArray();
                foreach (var item in array)
                    items.Add(Substitute(item, variables));
                return items;
            default:
                if (node.GetValueKind() != JsonValueKind.String)
                    return node.DeepClone();
                var text = (string)node!;
                if (text.Length > 2 && text[0] == '{' && text[^1] == '}' && variables.TryGetValue(text[1..^1], out var whole)
                    && long.TryParse(whole, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
                    return JsonValue.Create(number);
                return JsonValue.Create(Interpolate(text, variables));
        }
    }

    private static string Shorten(string text) => text.Length <= 300 ? text : text[..300] + "…";
}
