using Microsoft.EntityFrameworkCore;
using Nobat.Application.Abstractions;
using Nobat.Application.Public;
using Nobat.Domain.Appointments;

namespace Nobat.Application.Appointments;

/// <summary>
/// One Tehran day of appointments for the signed-in clinic. The tenant comes from the cookie and
/// the global query filter; nothing here accepts a tenant id from the caller. A non-empty
/// <paramref name="search"/> filters the already-read day in memory on name or phone digits —
/// the day is small, so a second query would cost more than it saves.
/// </summary>
public sealed class ListAppointmentsHandler
{
    private readonly IApplicationDbContext _db;
    private readonly TimeProvider _clock;

    public ListAppointmentsHandler(IApplicationDbContext db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<DayAppointmentsDto> HandleAsync(
        DateOnly? date,
        Guid? staffId,
        string? search,
        CancellationToken cancellationToken = default)
    {
        var localDate = date ?? SlotLookup.LocalDateOf(_clock.GetUtcNow());
        var (dayStartUtc, dayEndUtc) = SlotLookup.LocalDayBounds(localDate);

        var query = _db.Appointments
            .AsNoTracking()
            .Where(appointment => appointment.StartUtc >= dayStartUtc
                && appointment.StartUtc < dayEndUtc);

        if (staffId.HasValue)
        {
            query = query.Where(appointment => appointment.StaffId == staffId.Value);
        }

        var appointments = await query
            .OrderBy(appointment => appointment.StartUtc)
            .ToListAsync(cancellationToken);

        var needle = NormalizeSearch(search);

        if (needle.Length > 0)
        {
            appointments = appointments
                .Where(appointment =>
                    appointment.PatientName.Contains(needle, StringComparison.OrdinalIgnoreCase)
                    || appointment.PatientPhone.Contains(needle, StringComparison.Ordinal))
                .ToList();
        }

        return new DayAppointmentsDto(
            localDate,
            await AppointmentProjection.MapAsync(_db, appointments, cancellationToken));
    }

    /// <summary>
    /// Persian digits in the search box must find the Latin digits stored on the row, so both
    /// sides are normalised before comparing.
    /// </summary>
    private static string NormalizeSearch(string? search)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return string.Empty;
        }

        var trimmed = search.Trim();

        var hasPersianDigit = trimmed.Any(character => character is >= '۰' and <= '۹');

        return hasPersianDigit
            ? new string(trimmed.Select(character =>
                character is >= '۰' and <= '۹' ? (char)('0' + (character - '۰')) : character).ToArray())
            : trimmed;
    }
}
