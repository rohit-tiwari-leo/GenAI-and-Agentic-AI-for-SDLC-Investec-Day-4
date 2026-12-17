namespace Investec.AgenticSdlc.UnitTests;

internal sealed class SyntheticPaymentReservationLedger(TimeProvider timeProvider)
{
    private readonly object _sync = new();
    private readonly Dictionary<string, SyntheticReservation> _reservations =
        new(StringComparer.Ordinal);

    public SyntheticReservation Reserve(string idempotencyKey, decimal amount, TimeSpan lifetime)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lifetime, TimeSpan.Zero);

        lock (_sync)
        {
            if (_reservations.TryGetValue(idempotencyKey, out var existing))
            {
                return existing;
            }

            var reservation = new SyntheticReservation(
                Guid.NewGuid(),
                idempotencyKey,
                amount,
                timeProvider.GetUtcNow().Add(lifetime),
                SyntheticReservationState.Held);
            _reservations.Add(idempotencyKey, reservation);
            return reservation;
        }
    }

    public int ExpireTimedOutReservations()
    {
        lock (_sync)
        {
            var now = timeProvider.GetUtcNow();
            var expiredKeys = _reservations
                .Where(pair => pair.Value.State == SyntheticReservationState.Held
                    && pair.Value.ExpiresAt <= now)
                .Select(pair => pair.Key)
                .ToArray();

            foreach (var key in expiredKeys)
            {
                _reservations[key] = _reservations[key] with
                {
                    State = SyntheticReservationState.Expired
                };
            }

            return expiredKeys.Length;
        }
    }

    public SyntheticReservation GetReservation(string idempotencyKey)
    {
        lock (_sync)
        {
            return _reservations.TryGetValue(idempotencyKey, out var reservation)
                ? reservation
                : throw new KeyNotFoundException($"Synthetic reservation '{idempotencyKey}' was not found.");
        }
    }

    public int ReservationCount
    {
        get
        {
            lock (_sync)
            {
                return _reservations.Count;
            }
        }
    }

    public decimal HeldAmount
    {
        get
        {
            lock (_sync)
            {
                return _reservations.Values
                    .Where(reservation => reservation.State == SyntheticReservationState.Held)
                    .Sum(reservation => reservation.Amount);
            }
        }
    }
}

internal sealed record SyntheticReservation(
    Guid ReservationId,
    string IdempotencyKey,
    decimal Amount,
    DateTimeOffset ExpiresAt,
    SyntheticReservationState State);

internal enum SyntheticReservationState
{
    Held,
    Expired
}
