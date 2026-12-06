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

        await WriteAsync(context, statusCode, "about:blank", ReasonPhrases.GetReasonPhrase(statusCode));
    }

    internal static async Task WriteAsync(HttpContext context, int statusCode, string type, string title)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/problem+json";
        if (HttpMethods.IsHead(context.Request.Method))
        {
            return;
        }

        HttpErrorProblem response = new(type, title, statusCode, context.TraceIdentifier);
        await context.Response.WriteAsJsonAsync(response, problemJsonOptions, contentType: "application/problem+json", cancellationToken: context.RequestAborted);
    }
}
