using Microsoft.AspNetCore.Http;

namespace Tools.Http.Errors;

public sealed class RequestValidationProblemResult(IReadOnlyDictionary<string, string[]> errors) : IResult
{
    public const string Type = "https://github.com/savek7/netx/blob/main/docs/http-problems/README.md#walidacja-zadania";
    public const string Title = "One or more validation errors occurred.";

    public Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(errors);

        return ProblemResponseWriter.WriteValidationAsync(httpContext, Type, Title, errors);
    }
}
