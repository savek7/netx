using Tools.Http.Errors;
using Modules.Defaults.Application;

namespace Modules.Defaults.Presentation;

internal static class ExampleProblemTypes
{
    public const string NotFoundType = "https://github.com/savek7/netx/blob/main/docs/http-problems/default.md#brak-obiektu-example";

    public static readonly IReadOnlyDictionary<string, ProblemType> ByCode = new Dictionary<string, ProblemType>(StringComparer.Ordinal)
    {
        [ExampleErrors.NotFound.Code] = new(
            NotFoundType,
            "Example not found"),
        [ExampleErrors.InvalidName.Code] = new(
            "https://github.com/savek7/netx/blob/main/docs/http-problems/default.md#niepoprawna-nazwa-example",
            "Invalid example name")
    };
}
