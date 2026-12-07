using Estoq.Core.Scanning;
using Xunit;

namespace Estoq.Core.Tests;

public class ScanDetectorTests
{
    private static ScanDetector Feed(string code, int gap, long start = 1000)
    {
        var detector = new ScanDetector();
        for (var i = 1; i <= code.Length; i++)
        {
            detector.Changed(start + (long)gap * i, code[..i]);
        }

        return detector;
    }

    [Fact]
    public void FastBurstIsAScan() => Assert.True(Feed("2000000000017", 5).LooksLikeScan("2000000000017"));

    [Fact]
    public void ScannerAtTheSlowLimitIsStillAScan() => Assert.True(Feed("ABC-123", ScanDetector.MaxGapMilliseconds).LooksLikeScan("ABC-123"));

    [Fact]
    public void TypingIsNotAScan() => Assert.False(Feed("2000000000017", 120).LooksLikeScan("2000000000017"));

    [Fact]
    public void TooShortIsNotAScan() => Assert.False(Feed("123", 5).LooksLikeScan("123"));

    [Fact]
    public void PastedTextIsNotAScan()
    {
        var detector = new ScanDetector();
        detector.Changed(1000, "2000000000017");
        Assert.False(detector.LooksLikeScan("2000000000017"));
    }

    [Fact]
    public void TextWithSpacesIsNotAScan() => Assert.False(Feed("red shirt", 5).LooksLikeScan("red shirt"));

    [Fact]
    public void ScanTypedIntoExistingTextIsNotAScan()
    {
        var detector = Feed("ab", 150);
        for (var i = 3; i <= 10; i++)
        {
            detector.Changed(2000 + i * 5, new string('x', i));
        }

        Assert.False(detector.LooksLikeScan(new string('x', 10)));
    }

    [Fact]
    public void ClearingTheFieldStartsOver()
    {
        var detector = Feed("2000000000017", 5);
        detector.Changed(5000, string.Empty);
        Assert.False(detector.LooksLikeScan("2000000000017"));
        for (var i = 1; i <= 8; i++)
        {
            detector.Changed(6000 + i * 5, "12345678"[..i]);
        }

        Assert.True(detector.LooksLikeScan("12345678"));
    }

    [Fact]
    public void ADeletionBreaksTheBurst()
    {
        var detector = Feed("1234567", 5);
        detector.Changed(1100, "123456");
        Assert.False(detector.LooksLikeScan("123456"));
    }
}
