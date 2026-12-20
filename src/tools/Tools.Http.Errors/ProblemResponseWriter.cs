using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;

namespace Tools.Http.Errors;

public static class ProblemResponseWriter
{
    private static readonly JsonSerializerOptions problemJsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task WriteAsync(HttpContext context, int statusCode)
    {
        ArgumentNullException.ThrowIfNull(context);

        string? detail = statusCode == StatusCodes.Status400BadRequest ? "The request could not be read." : null;
        await WriteAsync(context, statusCode, "about:blank", ReasonPhrases.GetReasonPhrase(statusCode), detail);
    }

    internal static async Task WriteAsync(HttpContext context, int statusCode, string type, string title, string? detail = null)
    {
        HttpErrorProblem response = new(type, title, statusCode, context.TraceIdentifier, detail);
        await WriteBodyAsync(context, statusCode, response);
    }

    internal static async Task WriteValidationAsync(
        HttpContext context, string type, string title, IReadOnlyDictionary<string, string[]> errors)
    {
        HttpValidationErrorProblem response = new(type, title, StatusCodes.Status400BadRequest, context.TraceIdentifier, errors);
        await WriteBodyAsync(context, StatusCodes.Status400BadRequest, response);
    }

    private static async Task WriteBodyAsync<T>(HttpContext context, int statusCode, T response)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/problem+json";
        if (HttpMethods.IsHead(context.Request.Method))
        {
            return;
        }

        await context.Response.WriteAsJsonAsync(response, problemJsonOptions, contentType: "application/problem+json", cancellationToken: context.RequestAborted);
    }
}
