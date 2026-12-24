using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Alerts;
using ADA_MKII_Core.Contracts;
using ADA_MKII_Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ADA_MKII_Data.Stores;

/// <summary>Server-side <see cref="IAlarmStore"/>, scoped to the current account.</summary>
public sealed class SqlAlarmStore(AdaDbContext db, IAccountContext account, TimeProvider clock) : IAlarmStore
{
    /// <summary>How long a one-off alarm nobody answered is kept, to be shown as missed.</summary>
    private static readonly TimeSpan MissedFor = TimeSpan.FromDays(1);

    private const int MaxListed = 200;

    public async Task<AlarmDto> CreateAsync(CreateAlarmRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var now = clock.GetUtcNow();

        // The only place old ones are cleared away. Nothing else needs them gone.
        db.Alarms.RemoveRange(await Mine
            .Where(a => a.Days == AlarmDays.None && a.DueUtc < now - MissedFor)
            .ToListAsync(cancellationToken));

        var entity = new AlarmEntity
        {
            Id = Guid.CreateVersion7(),
            AccountId = account.AccountId,
            Kind = request.Kind,
            Label = string.IsNullOrWhiteSpace(request.Label) ? null : request.Label.Trim(),
            DueUtc = request.DueUtc.ToUniversalTime(),
            Days = request.Days & AlarmDays.All,
            TimeZoneId = request.TimeZoneId,
            CreatedUtc = now,
        };

        db.Alarms.Add(entity);
        await db.SaveChangesAsync(cancellationToken);

        return ToDto(entity, now);
    }

    public async Task<IReadOnlyList<AlarmDto>> ListAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();

        var entities = await Mine
            .AsNoTracking()
            .Where(a => a.Days != AlarmDays.None || a.DueUtc >= now - MissedFor)
            .OrderBy(a => a.DueUtc)
            .Take(MaxListed)
            .ToListAsync(cancellationToken);

        return [.. entities.Select(a => ToDto(a, now)).OrderBy(a => a.DueUtc)];
    }

    public async Task<bool> DismissAsync(Guid id, DateTimeOffset dueUtc, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var entity = await Mine.FirstOrDefaultAsync(a => a.Id == id, cancellationToken);

        if (entity is null || ToDto(entity, now).DueUtc != dueUtc)
        {
            return false;
        }

        if (entity.Days == AlarmDays.None)
        {
            db.Alarms.Remove(entity);
        }
        else
        {
            entity.DueUtc = AlarmSchedule.Next(dueUtc, entity.Days, entity.TimeZoneId, dueUtc > now ? dueUtc : now);
        }

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var entity = await Mine.FirstOrDefaultAsync(a => a.Id == id, cancellationToken);

        if (entity is null)
        {
            return false;
        }

        db.Alarms.Remove(entity);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private IQueryable<AlarmEntity> Mine => db.Alarms.Where(a => a.AccountId == account.AccountId);

    private static AlarmDto ToDto(AlarmEntity e, DateTimeOffset now)
    {
        // A repeating alarm that rang to an empty room is not still ringing.
        var due = e.Days != AlarmDays.None && now - e.DueUtc > AlarmSchedule.Grace
            ? AlarmSchedule.Next(e.DueUtc, e.Days, e.TimeZoneId, now - AlarmSchedule.Grace)
            : e.DueUtc;

        return new AlarmDto(e.Id, e.Kind, e.Label, due, e.Days, e.TimeZoneId, e.CreatedUtc);
    }
}
