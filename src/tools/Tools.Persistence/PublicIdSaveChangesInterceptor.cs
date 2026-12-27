using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Tools.Persistence;

public sealed class PublicIdSaveChangesInterceptor : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        foreach (PropertyEntry<IHasPublicId, Guid> property in PreparePublicIds(eventData))
        {
            PreservePublicId(property, property.EntityEntry.GetDatabaseValues());
        }

        return result;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        foreach (PropertyEntry<IHasPublicId, Guid> property in PreparePublicIds(eventData))
        {
            PropertyValues? databaseValues = await property.EntityEntry.GetDatabaseValuesAsync(cancellationToken);
            PreservePublicId(property, databaseValues);
        }

        return result;
    }

    private static List<PropertyEntry<IHasPublicId, Guid>> PreparePublicIds(DbContextEventData eventData)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (eventData.Context is not DbContext context)
        {
            return [];
        }

        List<PropertyEntry<IHasPublicId, Guid>> modifiedPublicIds = [];
        foreach (EntityEntry<IHasPublicId> entry in context.ChangeTracker.Entries<IHasPublicId>())
        {
            if (entry.State == EntityState.Added && entry.Entity.PublicId == Guid.Empty)
            {
                entry.Entity.PublicId = Guid.NewGuid();
            }
            else if (entry.State == EntityState.Modified)
            {
                PropertyEntry<IHasPublicId, Guid> property = entry.Property(entity => entity.PublicId);
                if (property.IsModified)
                {
                    modifiedPublicIds.Add(property);
                }
            }
        }

        return modifiedPublicIds;
    }

    private static void PreservePublicId(PropertyEntry<IHasPublicId, Guid> property, PropertyValues? databaseValues)
    {
        if (databaseValues is null)
        {
            throw new DbUpdateConcurrencyException("The entity with a public identifier no longer exists.");
        }

        Guid savedPublicId = databaseValues.GetValue<Guid>(nameof(IHasPublicId.PublicId));
        if (property.CurrentValue != savedPublicId)
        {
            throw new InvalidOperationException("PublicId cannot be changed after the entity has been saved.");
        }

        property.OriginalValue = savedPublicId;
        property.IsModified = false;
    }
}
