using System.Text.Json;
using System.Text.Json.Serialization;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;
using ADA_MKII_Core.Workshop;
using ADA_MKII_Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ADA_MKII_Data.Stores;

/// <summary>
/// Server-side <see cref="IDesignStore"/>. Every query filters by
/// <see cref="IAccountContext.AccountId"/>, as in <see cref="SqlNoteStore"/>.
/// </summary>
public sealed class SqlDesignStore(AdaDbContext db, IAccountContext account, TimeProvider clock) : IDesignStore
{
    /// <summary>How many steps back "undo" can go.</summary>
    private const int MaxUndoSteps = 20;

    private const int MaxTitleLength = 200;

    /// <summary>ADA and a person dragging a part can easily write in the same instant.</summary>
    private const int MaxAttempts = 4;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task<DesignDto> CreateAsync(string? title, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var entity = new DesignEntity
        {
            Id = Guid.CreateVersion7(),
            AccountId = account.AccountId,
            Title = CleanTitle(title) ?? "Untitled model",
            CreatedUtc = now,
            UpdatedUtc = now,
        };

        db.Designs.Add(entity);
        await db.SaveChangesAsync(cancellationToken);

        return ToDto(entity);
    }

    public async Task<DesignDto?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var entity = await db.Designs
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == id && d.AccountId == account.AccountId, cancellationToken);

        return entity is null ? null : ToDto(entity);
    }

    public async Task<IReadOnlyList<DesignSummaryDto>> ListAsync(int limit, CancellationToken cancellationToken) =>
        await db.Designs
            .AsNoTracking()
            .Where(d => d.AccountId == account.AccountId)
            .OrderByDescending(d => d.UpdatedUtc)
            .Take(Math.Clamp(limit, 1, 500))
            .Select(d => new DesignSummaryDto(d.Id, d.Title, d.PartCount, d.UpdatedUtc))
            .ToListAsync(cancellationToken);

    public async Task<DesignChangeResult?> ChangeAsync(Guid id, DesignChange change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);

        EditedParts? edited = null;

        var design = await UpdateAsync(
            id,
            entity =>
            {
                var before = Parts(entity.PartsJson);
                var title = CleanTitle(change.Title) ?? entity.Title;
                edited = DesignEditor.Apply(before, change);

                var partsJson = JsonSerializer.Serialize(edited.Parts, Json);

                if (partsJson == entity.PartsJson && title == entity.Title)
                {
                    return false;
                }

                var steps = Steps(entity);

                // Later calls of one request belong to the step its first call opened.
                if (change.Step is null || steps.LastOrDefault()?.Id != change.Step)
                {
                    steps.Add(new UndoStep(change.Step ?? Guid.NewGuid(), entity.Title, before));
                }

                entity.Title = title;
                Write(entity, partsJson, edited.Parts.Count, steps);
                return true;
            },
            cancellationToken);

        return design is null ? null : new DesignChangeResult(design, edited!.Problems, edited.Touched);
    }

    public Task<DesignDto?> UndoAsync(Guid id, CancellationToken cancellationToken) =>
        UpdateAsync(
            id,
            entity =>
            {
                var steps = Steps(entity);

                if (steps.Count == 0)
                {
                    return false;
                }

                var last = steps[^1];
                steps.RemoveAt(steps.Count - 1);

                entity.Title = last.Title;
                Write(entity, JsonSerializer.Serialize(last.Parts, Json), last.Parts.Count, steps);
                return true;
            },
            cancellationToken);

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var deleted = await db.Designs
            .Where(d => d.Id == id && d.AccountId == account.AccountId)
            .ExecuteDeleteAsync(cancellationToken);

        return deleted > 0;
    }

    /// <summary>
    /// Loads, changes and saves, starting again from what is there now when
    /// somebody else saved in between.
    /// </summary>
    /// <param name="change">Returns false when there is nothing to save.</param>
    private async Task<DesignDto?> UpdateAsync(Guid id, Func<DesignEntity, bool> change, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var entity = await db.Designs
                .FirstOrDefaultAsync(d => d.Id == id && d.AccountId == account.AccountId, cancellationToken);

            if (entity is null)
            {
                return null;
            }

            if (!change(entity))
            {
                return ToDto(entity);
            }

            entity.Version++;
            entity.UpdatedUtc = clock.GetUtcNow();

            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return ToDto(entity);
            }
            catch (DbUpdateConcurrencyException) when (attempt < MaxAttempts)
            {
                db.Entry(entity).State = EntityState.Detached;
            }
        }
    }

    private static void Write(DesignEntity entity, string partsJson, int count, List<UndoStep> steps)
    {
        entity.PartsJson = partsJson;
        entity.PartCount = count;
        entity.UndoJson = steps.Count == 0 ? null : JsonSerializer.Serialize(steps.TakeLast(MaxUndoSteps), Json);
    }

    private static List<DesignPart> Parts(string json) => JsonSerializer.Deserialize<List<DesignPart>>(json, Json) ?? [];

    private static List<UndoStep> Steps(DesignEntity entity) =>
        entity.UndoJson is null ? [] : JsonSerializer.Deserialize<List<UndoStep>>(entity.UndoJson, Json) ?? [];

    private static string? CleanTitle(string? title)
    {
        var clean = title?.Trim();
        return string.IsNullOrEmpty(clean) ? null : clean[..Math.Min(clean.Length, MaxTitleLength)];
    }

    private static DesignDto ToDto(DesignEntity e) =>
        new(e.Id, e.Title, Parts(e.PartsJson), e.Version, e.UndoJson is not null, e.CreatedUtc, e.UpdatedUtc);

    /// <summary>A design as it was before a step.</summary>
    private sealed record UndoStep(Guid Id, string Title, List<DesignPart> Parts);
}
