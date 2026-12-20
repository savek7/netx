using Microsoft.AspNetCore.Http;
using Tools.Results;

namespace Tools.Http.Errors;

public sealed record ProblemType(string Type, string Title);

public sealed class ErrorProblemResult(
    Error primaryError, IReadOnlyDictionary<string, ProblemType> problemTypes,
    IReadOnlyDictionary<string, string[]>? validationErrors = null) : IResult
{
    public Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(primaryError);
        ArgumentNullException.ThrowIfNull(problemTypes);

        if (!problemTypes.TryGetValue(primaryError.Code, out ProblemType? problemType))
        {
            throw new InvalidOperationException($"No HTTP problem type is registered for error '{primaryError.Code}'.");
        }

        int status = primaryError.Category switch
        {
            ErrorCategory.Validation => StatusCodes.Status400BadRequest,
            ErrorCategory.NotFound => StatusCodes.Status404NotFound,
            ErrorCategory.Conflict => StatusCodes.Status409Conflict,
            ErrorCategory.BusinessRule => StatusCodes.Status422UnprocessableEntity,
            _ => throw new InvalidOperationException("Unknown error category.")
        };

        return primaryError.Category == ErrorCategory.Validation && validationErrors is not null
            ? ProblemResponseWriter.WriteValidationAsync(httpContext, problemType.Type, problemType.Title, validationErrors)
            : ProblemResponseWriter.WriteAsync(httpContext, status, problemType.Type, problemType.Title);
    }
}
