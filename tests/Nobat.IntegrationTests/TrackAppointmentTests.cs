using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Nobat.Application.Public;
using Nobat.Domain.Appointments;
using Nobat.Domain.Scheduling;
using Nobat.IntegrationTests.Infrastructure;

namespace Nobat.IntegrationTests;

/// <summary>
/// The patient's self-service tracking page: POST /api/public/{slug}/track with the
/// (code, phone) pair shown after booking. The pair is the identity — no OTP replay.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class TrackAppointmentTests
{
    private const string PatientPhone = "09121234567";

    private readonly SqlServerDatabaseFixture _database;

    public TrackAppointmentTests(SqlServerDatabaseFixture database)
    {
        _database = database;
    }

    [Fact]
    public async Task Track_WithCodeAndPhone_ReturnsTheAppointment()
    {
        using var clinic = await BookableClinicAsync();
        var tracked = await BookOneAsync(clinic);

        var response = await clinic.Client.PostAsJsonAsync(
            $"/api/public/{clinic.Slug}/track",
            new { code = tracked.Code, phone = PatientPhone });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var found = await response.Content.ReadFromJsonAsync<TrackedResponse>();
        found.ShouldNotBeNull();
        found.Code.ShouldBe(tracked.Code);
        found.PatientName.ShouldBe("مریم احمدی");
        found.ServiceName.ShouldBe("ویزیت");
        found.StaffName.ShouldBe("دکتر رضایی");
        found.Status.ShouldBe("Booked");
        found.StartUtc.ShouldBe(tracked.StartUtc);
    }

    [Fact]
    public async Task Track_WithTheWrongPhone_IsNotFound()
    {
        using var clinic = await BookableClinicAsync();
        var tracked = await BookOneAsync(clinic);

        var response = await clinic.Client.PostAsJsonAsync(
            $"/api/public/{clinic.Slug}/track",
            new { code = tracked.Code, phone = "09120001122" });

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Type
            .ShouldBe("appointment.track_not_found");
    }

    [Fact]
    public async Task Track_WithTheWrongCode_IsNotFound()
    {
        using var clinic = await BookableClinicAsync();
        await BookOneAsync(clinic);

        var response = await clinic.Client.PostAsJsonAsync(
            $"/api/public/{clinic.Slug}/track",
            new { code = "00000000", phone = PatientPhone });

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Type
            .ShouldBe("appointment.track_not_found");
    }

    /// <summary>The code alone must not be enough — a guesser cannot read a stranger's visit.</summary>
    [Fact]
    public async Task Track_WithAnUnknownPhone_SaysNotFound_EvenForARealCode()
    {
        using var clinic = await BookableClinicAsync();
        var tracked = await BookOneAsync(clinic);

        // A made-up phone for a code that exists: same "not found" as anything else.
        var response = await clinic.Client.PostAsJsonAsync(
            $"/api/public/{clinic.Slug}/track",
            new { code = tracked.Code, phone = "09139876543" });

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Track_WithAMalformedCode_IsRejectedAsInvalid()
    {
        using var clinic = await BookableClinicAsync();

        var response = await clinic.Client.PostAsJsonAsync(
            $"/api/public/{clinic.Slug}/track",
            new { code = "short!", phone = PatientPhone });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Type
            .ShouldBe("appointment.track_invalid_code");
    }

    [Fact]
    public async Task Track_ForAnotherClinicsAppointment_IsNotFound()
    {
        using var clinicA = await BookableClinicAsync();
        using var clinicB = await BookableClinicAsync();
        var tracked = await BookOneAsync(clinicA);

        var response = await clinicB.Client.PostAsJsonAsync(
            $"/api/public/{clinicB.Slug}/track",
            new { code = tracked.Code, phone = PatientPhone });

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Track_AfterCancel_ShowsCancelledWithReason()
    {
        using var clinic = await BookableClinicAsync();
        var tracked = await BookOneAsync(clinic);

        var cancel = await clinic.Client.PostAsJsonAsync(
            $"/api/appointments/{tracked.Id}/cancel",
            new { reason = "بیمار تماس گرفت" });
        cancel.StatusCode.ShouldBe(HttpStatusCode.OK);

        var response = await clinic.Client.PostAsJsonAsync(
            $"/api/public/{clinic.Slug}/track",
            new { code = tracked.Code, phone = PatientPhone });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var found = await response.Content.ReadFromJsonAsync<TrackedResponse>();
        found.ShouldNotBeNull();
        found.Status.ShouldBe("Cancelled");
        found.CancellationReason.ShouldBe("بیمار تماس گرفت");
    }

    private async Task<TrackedSeed> BookOneAsync(BookableClinic clinic)
    {
        var slots = await clinic.Client.GetFromJsonAsync<List<SlotResponse>>(
            $"/api/public/{clinic.Slug}/slots?serviceId={clinic.ServiceId}&staffId={clinic.StaffId}&date={clinic.Date:yyyy-MM-dd}");

        slots.ShouldNotBeNull();
        slots.ShouldNotBeEmpty();
        var slot = slots[0];

        var otp = await clinic.Client.PostAsJsonAsync(
            $"/api/public/{clinic.Slug}/otp", new { phone = PatientPhone });
        otp.StatusCode.ShouldBe(HttpStatusCode.OK);

        var otpPayload = await otp.Content.ReadFromJsonAsync<OtpResponse>();
        otpPayload.ShouldNotBeNull();
        otpPayload.DevCode.ShouldNotBeNullOrWhiteSpace();

        var booking = await clinic.Client.PostAsJsonAsync(
            $"/api/public/{clinic.Slug}/appointments",
            new
            {
                serviceId = clinic.ServiceId,
                staffId = clinic.StaffId,
                startUtc = slot.StartUtc,
                patientName = "مریم احمدی",
                phone = PatientPhone,
                code = otpPayload.DevCode,
            });

        booking.StatusCode.ShouldBe(HttpStatusCode.Created);

        var booked = await booking.Content.ReadFromJsonAsync<BookedResponse>();
        booked.ShouldNotBeNull();

        return new TrackedSeed(
            booked.Id,
            booked.Id.ToString("N")[..TrackAppointmentHandler.CodeLength],
            booked.StartUtc);
    }

    private async Task<BookableClinic> BookableClinicAsync()
    {
        var factory = new NobatApiFactory(_database.ConnectionString);
        var client = factory.CreateClient();
        var slug = await ApiHelpers.RegisterClinicAsync(client);

        var staffResponse = await client.PostAsJsonAsync("/api/staff", new
        {
            displayName = "دکتر رضایی",
            title = "اطفال",
        });
        staffResponse.StatusCode.ShouldBe(HttpStatusCode.Created);

        var serviceResponse = await client.PostAsJsonAsync("/api/services", new
        {
            name = "ویزیت",
            durationMinutes = 30,
            priceRial = 500_000,
        });
        serviceResponse.StatusCode.ShouldBe(HttpStatusCode.Created);

        var staffId = (await staffResponse.Content.ReadFromJsonAsync<IdResponse>())!.Id;
        var serviceId = (await serviceResponse.Content.ReadFromJsonAsync<IdResponse>())!.Id;

        var date = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(14);
        await SetWorkingHoursAsync(client, staffId, date.DayOfWeek);

        return new BookableClinic(client, slug, staffId, serviceId, date);
    }

    private static async Task SetWorkingHoursAsync(HttpClient client, Guid staffId, DayOfWeek day)
    {
        var response = await client.PutAsJsonAsync($"/api/staff/{staffId}/working-hours", new
        {
            ranges = new object[]
            {
                new
                {
                    dayOfWeek = day.ToString(),
                    startTime = "09:00:00",
                    endTime = "12:00:00",
                },
            },
        });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private sealed record TrackedSeed(Guid Id, string Code, DateTimeOffset StartUtc);

    private sealed record IdResponse(Guid Id);

    private sealed record SlotResponse(DateTimeOffset StartUtc, DateTimeOffset EndUtc);

    private sealed record OtpResponse(int ExpiresInSeconds, string? DevCode);

    private sealed record BookedResponse(
        Guid Id,
        DateTimeOffset StartUtc,
        DateTimeOffset EndUtc,
        string StaffName,
        string ServiceName,
        int DurationMinutes,
        long PriceRial);

    private sealed record TrackedResponse(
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

    private sealed record BookableClinic(
        HttpClient Client,
        string Slug,
        Guid StaffId,
        Guid ServiceId,
        DateOnly Date) : IDisposable
    {
        public void Dispose() => Client.Dispose();
    }
}
