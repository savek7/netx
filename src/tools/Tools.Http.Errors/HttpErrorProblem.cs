namespace Tools.Http.Errors;

public sealed record HttpErrorProblem(string Type, string Title, int Status, string TraceId);
