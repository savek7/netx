using Tools.Persistence;

namespace Modules.Defaults.Domain;

internal sealed class Example(string name) : IHasPublicId
{
    public long Id { get; private set; }
    public Guid PublicId { get; set; }
    public string Name { get; } = name;
}
