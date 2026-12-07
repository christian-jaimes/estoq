namespace Estoq.Core.Scanning;

/// <summary>
/// Tells a barcode scanner from a person typing. USB and Bluetooth scanners act as keyboards: they type the whole code in a burst, far faster than
/// anyone types, usually followed by Enter or Tab (some send nothing). The detector is fed every change of a search field with the time it
/// happened and says whether the text so far is a scan in progress. It is plain C# so the timing rules are unit-tested.
/// </summary>
public sealed class ScanDetector
{
    /// <summary>Longest pause between two characters of a scan. People type at 100 ms or more per key; scanners at a few ms.</summary>
    public const int MaxGapMilliseconds = 50;

    /// <summary>Fewest characters in a scan. Shorter bursts are treated as typing.</summary>
    public const int MinLength = 4;

    /// <summary>How long after the last character a scan without an Enter or Tab suffix counts as finished.</summary>
    public const int IdleMilliseconds = 80;

    private long _lastChangeAt;
    private int _lastLength;
    private int _burstLength;

    /// <summary>Records that the field now holds <paramref name="text"/>, at <paramref name="nowMilliseconds"/> (any steady clock).</summary>
    public void Changed(long nowMilliseconds, string text)
    {
        text ??= string.Empty;
        if (text.Length == 0)
        {
            Reset();
            return;
        }

        // Exactly one character added quickly after the last change continues the burst. A paste (several characters at once), a deletion or a
        // slow key starts over; the character just typed is the first of a new burst.
        var oneAdded = text.Length == _lastLength + 1;
        if (oneAdded && _burstLength > 0 && nowMilliseconds - _lastChangeAt <= MaxGapMilliseconds)
        {
            _burstLength++;
        }
        else
        {
            _burstLength = oneAdded || _lastLength == 0 ? 1 : 0;
        }

        _lastChangeAt = nowMilliseconds;
        _lastLength = text.Length;
    }

    /// <summary>True when the whole text was typed in one burst, is long enough and has no spaces: a barcode or SKU, not a search phrase.</summary>
    public bool LooksLikeScan(string text) =>
        !string.IsNullOrEmpty(text)
        && _burstLength >= MinLength
        && _burstLength == text.Length
        && !text.Any(char.IsWhiteSpace);

    /// <summary>Forget the current burst (the field was cleared or the scan was handled).</summary>
    public void Reset()
    {
        _burstLength = 0;
        _lastLength = 0;
        _lastChangeAt = 0;
    }
}
