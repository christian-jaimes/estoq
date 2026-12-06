using Estoq.Core.Backup;
using Xunit;

namespace Estoq.Core.Tests;

public class BackupRulesTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, 3)]
    [InlineData(6, 5)]
    [InlineData(7, 7)]
    [InlineData(1000, 30)]
    public void ALocalSettingIsAlwaysOneOfTheChoices(int stored, int expected) =>
        Assert.Equal(expected, BackupRules.Nearest(BackupRules.LocalChoices, stored));

    [Fact]
    public void TheDefaultsAreAmongTheChoices()
    {
        Assert.Contains(BackupRules.LocalRetention, BackupRules.LocalChoices);
        Assert.Contains(BackupRules.CloudRetention, BackupRules.CloudChoices);
    }

    private static readonly DateTime Now = new(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void FirstBackupIsAlwaysDue() => Assert.True(BackupRules.IsDue(null, BackupSchedule.Monthly, Now));

    [Theory]
    [InlineData(BackupSchedule.Daily, 23, false)]
    [InlineData(BackupSchedule.Daily, 24, true)]
    [InlineData(BackupSchedule.Weekly, 24 * 6, false)]
    [InlineData(BackupSchedule.Weekly, 24 * 7, true)]
    [InlineData(BackupSchedule.Monthly, 24 * 29, false)]
    [InlineData(BackupSchedule.Monthly, 24 * 30, true)]
    public void DueOnceAnIntervalHasPassed(BackupSchedule schedule, int hoursAgo, bool due) =>
        Assert.Equal(due, BackupRules.IsDue(Now.AddHours(-hoursAgo), schedule, Now));

    [Fact]
    public void StaleAfterTwoIntervals()
    {
        Assert.False(BackupRules.IsStale(Now.AddHours(-47), Now.AddDays(-100), BackupSchedule.Daily, Now));
        Assert.True(BackupRules.IsStale(Now.AddHours(-49), Now.AddDays(-100), BackupSchedule.Daily, Now));
    }

    [Fact]
    public void NeverBackedUpCountsFromWhenBackupWasEnabled()
    {
        Assert.False(BackupRules.IsStale(null, Now.AddDays(-1), BackupSchedule.Daily, Now));
        Assert.True(BackupRules.IsStale(null, Now.AddDays(-3), BackupSchedule.Daily, Now));
        Assert.Equal(3, BackupRules.DaysSince(null, Now.AddDays(-3), Now));
    }

    [Fact]
    public void ExcessKeepsTheNewest()
    {
        var items = Enumerable.Range(0, 10).Select(i => Now.AddDays(-i)).OrderBy(_ => Guid.NewGuid()).ToList();
        var excess = BackupRules.Excess(items, 7, d => d);
        Assert.Equal(3, excess.Count);
        Assert.All(excess, d => Assert.True(d <= Now.AddDays(-7)));
        Assert.Empty(BackupRules.Excess(items, 10, d => d));
    }

    [Fact]
    public void FileNamesRoundTrip()
    {
        var name = BackupFileName.Create(new DateTime(2026, 12, 5, 10, 30, 0, DateTimeKind.Utc));
        Assert.Equal("estoq-backup-20261205-103000.estoqbak", name);
        Assert.True(BackupFileName.TryParse(name, out var utc));
        Assert.Equal(new DateTime(2026, 12, 5, 10, 30, 0, DateTimeKind.Utc), utc);
        Assert.Equal(DateTimeKind.Utc, utc.Kind);
    }

    [Theory]
    [InlineData("notes.txt")]
    [InlineData("estoq-backup-yesterday.estoqbak")]
    [InlineData("estoq-backup-20261205-103000.zip")]
    public void ForeignNamesAreRejected(string name) => Assert.False(BackupFileName.TryParse(name, out _));
}

public class RecoveryKeyTests
{
    [Fact]
    public void GeneratedKeysAreValidAndDifferent()
    {
        var a = RecoveryKey.Generate();
        Assert.Equal(29, a.Length);
        Assert.True(RecoveryKey.IsValid(a));
        Assert.NotEqual(a, RecoveryKey.Generate());
    }

    [Fact]
    public void NormalizeIgnoresCaseDashesAndSpaces()
    {
        Assert.Equal("ABCD2345", RecoveryKey.Normalize("abcd-2345"));
        Assert.Equal("ABCD2345", RecoveryKey.Normalize(" ab cd 2345 "));
    }

    [Theory]
    [InlineData("")]
    [InlineData("ABCD-EFGH")]
    [InlineData("0000-0000-0000-0000-0000-0000")]
    public void InvalidKeysAreRejected(string text) => Assert.False(RecoveryKey.IsValid(text));

    [Fact]
    public void DerivedKeyIsStableAndDependsOnKeyAndSalt()
    {
        var key = RecoveryKey.Generate();
        var salt = RecoveryKey.NewSalt();
        var first = RecoveryKey.DeriveBackupKey(key, salt);
        Assert.Equal(64, first.Length);
        Assert.Equal(first, RecoveryKey.DeriveBackupKey(key.ToLowerInvariant().Replace("-", " ", StringComparison.Ordinal), salt));
        Assert.NotEqual(first, RecoveryKey.DeriveBackupKey(key, RecoveryKey.NewSalt()));
        Assert.NotEqual(first, RecoveryKey.DeriveBackupKey(RecoveryKey.Generate(), salt));
    }

    [Fact]
    public void DerivingFromAnInvalidKeyThrows() =>
        Assert.Throws<ArgumentException>(() => RecoveryKey.DeriveBackupKey("nope", RecoveryKey.NewSalt()));
}
