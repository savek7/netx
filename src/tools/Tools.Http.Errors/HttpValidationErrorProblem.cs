using System.Text.Json.Serialization;

namespace Tools.Http.Errors;

public sealed record HttpValidationErrorProblem(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("status")] int Status,
    [property: JsonPropertyName("traceId")] string TraceId,
    [property: JsonPropertyName("errors")] IReadOnlyDictionary<string, string[]> Errors);
