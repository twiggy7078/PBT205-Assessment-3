namespace Pbt205.Tracing.Tests;

public sealed class LogIdsTests
{
    [Fact]
    public void Short_is_the_first_8_hex_characters()
    {
        var id = Guid.Parse("5dd68d47-1234-4abc-9def-0123456789ab");
        Assert.Equal("5dd68d47", LogIds.Short(id));
    }

    [Fact]
    public void Short_of_an_empty_id_is_zeros()
    {
        Assert.Equal("00000000", LogIds.Short(Guid.Empty));
    }

    [Fact]
    public void Redelivered_suffix_only_when_redelivered()
    {
        Assert.Equal(" (redelivered)", LogIds.RedeliveredSuffix(true));
        Assert.Equal(string.Empty, LogIds.RedeliveredSuffix(false));
    }
}
