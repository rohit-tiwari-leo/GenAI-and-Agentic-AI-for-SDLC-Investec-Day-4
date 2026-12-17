namespace Investec.AgenticSdlc.UnitTests;

public class SyntheticPaymentReservationTests
{
    [Fact]
    public void ExpireTimedOutReservations_ReleasesHeldAmount()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
        var ledger = new SyntheticPaymentReservationLedger(clock);
        ledger.Reserve("request-1", 125.50m, TimeSpan.FromMinutes(2));

        clock.Advance(TimeSpan.FromMinutes(2));

        Assert.Equal(1, ledger.ExpireTimedOutReservations());
        Assert.Equal(SyntheticReservationState.Expired, ledger.GetReservation("request-1").State);
        Assert.Equal(0m, ledger.HeldAmount);
    }

    [Fact]
    public void ConcurrentDuplicateRequests_CreateOneReservationAndOneHold()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
        var ledger = new SyntheticPaymentReservationLedger(clock);
        var results = new SyntheticReservation[32];

        Parallel.For(0, results.Length, index =>
        {
            results[index] = ledger.Reserve("same-request", 80m, TimeSpan.FromMinutes(5));
        });

        Assert.Single(results.Select(reservation => reservation.ReservationId).Distinct());
        Assert.Equal(1, ledger.ReservationCount);
        Assert.Equal(80m, ledger.HeldAmount);
    }

    private sealed class ManualTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan duration) => _utcNow = _utcNow.Add(duration);
    }
}
