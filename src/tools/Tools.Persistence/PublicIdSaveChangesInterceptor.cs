using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Tools.Persistence;

public sealed class PublicIdSaveChangesInterceptor : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ApplyPublicIds(eventData);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ApplyPublicIds(eventData);
        return ValueTask.FromResult(result);
    }

    private static void ApplyPublicIds(DbContextEventData eventData)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is not DbContext context)
        {
            return;
        }

        foreach (EntityEntry<IHasPublicId> entry in context.ChangeTracker.Entries<IHasPublicId>())
        {
            if (entry.State == EntityState.Added && entry.Entity.PublicId == Guid.Empty)
            {
                entry.Entity.PublicId = Guid.NewGuid();
            }
            else if (entry.State == EntityState.Modified && entry.Property(entity => entity.PublicId).IsModified)
            {
                throw new InvalidOperationException("PublicId cannot be changed after the entity has been saved.");
            }
        }
    }
}
