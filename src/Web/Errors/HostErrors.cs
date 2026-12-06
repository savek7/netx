using Tools.Http.Errors;

namespace Web.Errors;

internal static class HostErrors
{
    public static void RegisterServices(IServiceCollection services)
    {
        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
    }

    public static void Configure(WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            try
            {
                await next(context);
            }
            catch (BadHttpRequestException exception) when (!context.Response.HasStarted)
            {
                context.Response.Clear();
                await ProblemResponseWriter.WriteAsync(context, exception.StatusCode);
            }
            catch (Exception exception) when (!context.Response.HasStarted)
            {
                string traceId = context.TraceIdentifier;
                app.Logger.LogError(exception, "Unhandled exception for traceId {TraceId}", traceId);
                context.Response.Clear();
                await ProblemResponseWriter.WriteAsync(context, StatusCodes.Status500InternalServerError);
            }
        });

        app.UseStatusCodePages(async statusContext =>
        {
            HttpContext context = statusContext.HttpContext;
            await ProblemResponseWriter.WriteAsync(context, context.Response.StatusCode);
        });
    }
}
