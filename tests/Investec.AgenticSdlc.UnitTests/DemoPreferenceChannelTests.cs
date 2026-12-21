using Investec.AgenticSdlc.Domain;

namespace Investec.AgenticSdlc.UnitTests;

public class DemoPreferenceChannelTests
{
    [Theory]
    [InlineData(" Email ", "email")]
    [InlineData("SMS", "sms")]
    public void Normalize_TrimsAndNormalizesChannel(string input, string expected)
    {
        Assert.Equal(expected, DemoPreferenceChannel.Normalize(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Normalize_RejectsMissingChannel(string? input)
    {
        Assert.Throws<ArgumentException>(() => DemoPreferenceChannel.Normalize(input));
    }
}
