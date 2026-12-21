namespace Investec.AgenticSdlc.Domain;

/// <summary>
/// A deliberately small Day 4 demo artifact for the Developer Agent and test handoff.
/// Participants can replace this sample rule with the behavior they want to explore.
/// </summary>
public static class DemoPreferenceChannel
{
    public static string Normalize(string? channel)
    {
        if (string.IsNullOrWhiteSpace(channel))
        {
            throw new ArgumentException("A preference channel is required.", nameof(channel));
        }

        return channel.Trim().ToLowerInvariant();
    }
}
