using Tools.Persistence;

namespace Modules.Defaults.Domain;

internal sealed class Example(string name) : IHasPublicId
{
#pragma warning disable S1144 // EF Core uses the private setter to populate the generated key.
    public long Id { get; private set; }
#pragma warning restore S1144
    public Guid PublicId { get; set; }
    public string Name { get; } = name;
}
