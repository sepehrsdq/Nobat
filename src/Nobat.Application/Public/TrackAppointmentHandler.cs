using Microsoft.EntityFrameworkCore;
using Nobat.Application.Abstractions;
using Nobat.Application.Public;
using Nobat.Domain.Appointments;
using Nobat.Domain.Common;
using Nobat.Domain.Scheduling;

namespace Nobat.Application.Public;

public sealed record TrackLookupRequest(string Code, string Phone);

/// <summary>
/// What a patient sees on the tracking page. No phone, no tenant ids, no internal note —
/// the lookup key (code + phone) already proves who is asking.
/// </summary>
public sealed record TrackedAppointmentDto(
    string Code,
    string ClinicName,
    string ClinicSlug,
    string PatientName,
    string ServiceName,
    string StaffName,
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    int DurationMinutes,
    long PriceRial,
    string Status,
    string? CancellationReason);

/// <summary>
/// Patient self-service lookup. The key is the pair (tracking code, phone): the code alone is
/// only 8 hex chars, so a phone check is what keeps a guesser from reading a stranger's visit.
/// The tenant is resolved by slug from the URL, then set so the global filter applies.
/// </summary>
public sealed class TrackAppointmentHandler
{
    /// <summary>The appointment id is a Guid v7; the UI shows its first 8 hex chars as the code.</summary>
    public const int CodeLength = 8;

    private readonly IApplicationDbContext _db;
    private readonly ITenantResolver _tenantResolver;
    private readonly ITenantContextSetter _tenantContext;
    private readonly TimeProvider _clock;

    public TrackAppointmentHandler(
        IApplicationDbContext db,
        ITenantResolver tenantResolver,
        ITenantContextSetter tenantContext,
        TimeProvider clock)
    {
        _db = db;
        _tenantResolver = tenantResolver;
        _tenantContext = tenantContext;
        _clock = clock;
    }

    public async Task<TrackedAppointmentDto> HandleAsync(
        string slug,
        TrackLookupRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var tenant = await _tenantResolver.FindBySlugAsync(slug, cancellationToken)
            ?? throw new DomainRuleViolationException("tenant.not_found", "چنین مطبی وجود ندارد.");

        _tenantContext.SetTenant(tenant.Id);

        var phone = IranianPhone.Normalize(request.Phone);
        var code = NormalizeCode(request.Code);

        // Same-day window only: past and tomorrow's appointments are nobody's tracking business,
        // and the window keeps the index scan small. A tracked future visit is the common case.
        var now = _clock.GetUtcNow();
        var windowStart = now.AddDays(-14);
        var windowEnd = now.AddDays(60);

        var appointment = await _db.Appointments
            .AsNoTracking()
            .Where(candidate => candidate.PatientPhone == phone
                && candidate.StartUtc >= windowStart
                && candidate.StartUtc < windowEnd)
            .OrderByDescending(candidate => candidate.StartUtc)
            .ToListAsync(cancellationToken);

        var match = appointment.FirstOrDefault(candidate =>
            candidate.Id.ToString("N")[..CodeLength] == code);

        if (match is null)
        {
            // One message for "no such appointment" and "wrong phone": a difference would let
            // someone probe which codes exist.
            throw new DomainRuleViolationException(
                "appointment.track_not_found",
                "با این کد و شماره، نوبتی پیدا نشد. کد پیگیری و شمارهٔ همان نوبت را وارد کنید.");
        }

        var service = await _db.Services
            .AsNoTracking()
            .FirstOrDefaultAsync(candidate => candidate.Id == match.ServiceId, cancellationToken);

        var staff = await _db.Staff
            .AsNoTracking()
            .FirstOrDefaultAsync(candidate => candidate.Id == match.StaffId, cancellationToken);

        return new TrackedAppointmentDto(
            code,
            tenant.Name,
            tenant.Slug,
            match.PatientName,
            service?.Name ?? "—",
            staff?.DisplayName ?? "—",
            match.StartUtc,
            match.EndUtc,
            (int)(match.EndUtc - match.StartUtc).TotalMinutes,
            service?.PriceRial ?? 0,
            match.Status.ToString(),
            match.CancellationReason);
    }

    private static string NormalizeCode(string input)
    {
        var trimmed = input.Trim().ToLowerInvariant();

        if (trimmed.Length != CodeLength || trimmed.Any(character => !Uri.IsHexDigit(character)))
        {
            throw new DomainRuleViolationException(
                "appointment.track_invalid_code",
                "کد پیگیری هشت نویسهٔ لاتین است — همان چیزی که بعد از رزرو دیدید.");
        }

        return trimmed;
    }
}
