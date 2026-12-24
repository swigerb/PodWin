using System.Text.Json;
using System.Text.RegularExpressions;

namespace PodWin.Core.Tests.Catalog;

/// <summary>
/// Checks a JSON instance against the subset of JSON Schema 2020-12 that the catalog schema uses. A keyword outside that
/// subset throws, so the schema cannot start to rely on a rule that this check would silently skip.
/// </summary>
internal static class MiniJsonSchema
{
    public static IReadOnlyList<string> Validate(JsonElement schema, JsonElement instance)
    {
        var errors = new List<string>();
        Check(schema, instance, "$", errors);
        return errors;
    }

    private static void Check(JsonElement schema, JsonElement value, string path, List<string> errors)
    {
        foreach (var keyword in schema.EnumerateObject())
        {
            switch (keyword.Name)
            {
                case "$schema" or "$id" or "title" or "description":
                    break;
                case "type":
                    if (!TypeMatches(keyword.Value, value))
                        errors.Add($"{path}: type");
                    break;
                case "const":
                    if (!JsonEquals(keyword.Value, value))
                        errors.Add($"{path}: const");
                    break;
                case "enum":
                    if (!keyword.Value.EnumerateArray().Any(candidate => JsonEquals(candidate, value)))
                        errors.Add($"{path}: enum");
                    break;
                case "pattern":
                    if (value.ValueKind == JsonValueKind.String &&
                        !new Regex(keyword.Value.GetString()!, RegexOptions.ECMAScript).IsMatch(value.GetString()!))
                        errors.Add($"{path}: pattern");
                    break;
                case "minLength":
                    if (value.ValueKind == JsonValueKind.String && Length(value) < keyword.Value.GetInt32())
                        errors.Add($"{path}: minLength");
                    break;
                case "maxLength":
                    if (value.ValueKind == JsonValueKind.String && Length(value) > keyword.Value.GetInt32())
                        errors.Add($"{path}: maxLength");
                    break;
                case "minimum":
                    if (value.ValueKind == JsonValueKind.Number && value.GetDouble() < keyword.Value.GetDouble())
                        errors.Add($"{path}: minimum");
                    break;
                case "maximum":
                    if (value.ValueKind == JsonValueKind.Number && value.GetDouble() > keyword.Value.GetDouble())
                        errors.Add($"{path}: maximum");
                    break;
                case "required":
                    if (value.ValueKind == JsonValueKind.Object)
                        foreach (var name in keyword.Value.EnumerateArray().Select(element => element.GetString()!))
                            if (!value.TryGetProperty(name, out _))
                                errors.Add($"{path}: required {name}");
                    break;
                case "properties":
                    if (value.ValueKind == JsonValueKind.Object)
                        foreach (var property in keyword.Value.EnumerateObject())
                            if (value.TryGetProperty(property.Name, out var child))
                                Check(property.Value, child, $"{path}.{property.Name}", errors);
                    break;
                case "additionalProperties":
                    if (keyword.Value.ValueKind != JsonValueKind.False)
                        throw new NotSupportedException("additionalProperties other than false");
                    if (value.ValueKind == JsonValueKind.Object)
                    {
                        var known = schema.TryGetProperty("properties", out var declared)
                            ? declared.EnumerateObject().Select(property => property.Name).ToHashSet(StringComparer.Ordinal)
                            : [];
                        foreach (var property in value.EnumerateObject())
                            if (!known.Contains(property.Name))
                                errors.Add($"{path}: additional {property.Name}");
                    }
                    break;
                case "items":
                    if (value.ValueKind == JsonValueKind.Array)
                    {
                        var index = 0;
                        foreach (var element in value.EnumerateArray())
                            Check(keyword.Value, element, $"{path}[{index++}]", errors);
                    }
                    break;
                case "minItems":
                    if (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() < keyword.Value.GetInt32())
                        errors.Add($"{path}: minItems");
                    break;
                case "uniqueItems":
                    if (keyword.Value.ValueKind == JsonValueKind.True && value.ValueKind == JsonValueKind.Array)
                    {
                        var texts = value.EnumerateArray().Select(element => element.GetRawText()).ToArray();
                        if (texts.Distinct(StringComparer.Ordinal).Count() != texts.Length)
                            errors.Add($"{path}: uniqueItems");
                    }
                    break;
                case "dependentRequired":
                    if (value.ValueKind == JsonValueKind.Object)
                        foreach (var dependency in keyword.Value.EnumerateObject())
                            if (value.TryGetProperty(dependency.Name, out _))
                                foreach (var name in dependency.Value.EnumerateArray().Select(element => element.GetString()!))
                                    if (!value.TryGetProperty(name, out _))
                                        errors.Add($"{path}: {dependency.Name} requires {name}");
                    break;
                case "allOf":
                    foreach (var subschema in keyword.Value.EnumerateArray())
                        Check(subschema, value, path, errors);
                    break;
                case "if":
                    var condition = new List<string>();
                    Check(keyword.Value, value, path, condition);
                    if (condition.Count == 0 && schema.TryGetProperty("then", out var then))
                        Check(then, value, path, errors);
                    break;
                case "then":
                    if (!schema.TryGetProperty("if", out _))
                        throw new NotSupportedException("then without if");
                    break;
                default:
                    throw new NotSupportedException($"Schema keyword '{keyword.Name}' is not supported by this check.");
            }
        }
    }

    private static bool TypeMatches(JsonElement type, JsonElement value) =>
        type.ValueKind == JsonValueKind.Array
            ? type.EnumerateArray().Any(candidate => TypeMatches(candidate, value))
            : type.GetString() switch
            {
                "object" => value.ValueKind == JsonValueKind.Object,
                "array" => value.ValueKind == JsonValueKind.Array,
                "string" => value.ValueKind == JsonValueKind.String,
                "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
                "null" => value.ValueKind == JsonValueKind.Null,
                "number" => value.ValueKind == JsonValueKind.Number,
                "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
                var other => throw new NotSupportedException($"Schema type '{other}' is not supported by this check.")
            };

    private static bool JsonEquals(JsonElement expected, JsonElement actual) =>
        expected.ValueKind == actual.ValueKind &&
        expected.ValueKind switch
        {
            JsonValueKind.String => expected.GetString() == actual.GetString(),
            JsonValueKind.Number => expected.GetRawText() == actual.GetRawText(),
            JsonValueKind.Null or JsonValueKind.True or JsonValueKind.False => true,
            _ => throw new NotSupportedException("const and enum compare scalars only.")
        };

    private static int Length(JsonElement text) => text.GetString()!.EnumerateRunes().Count();
}
