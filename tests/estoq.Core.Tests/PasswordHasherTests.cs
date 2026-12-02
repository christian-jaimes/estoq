using Estoq.Core.SignIn;
using Xunit;

namespace Estoq.Core.Tests;

public class PasswordHasherTests
{
    [Fact]
    public void ARightPasswordMatchesItsHash()
    {
        var stored = PasswordHasher.Hash("Estoq#Dev26");
        Assert.True(PasswordHasher.Verify("Estoq#Dev26", stored));
    }

    [Fact]
    public void AWrongPasswordDoesNotMatch() =>
        Assert.False(PasswordHasher.Verify("estoq#dev26", PasswordHasher.Hash("Estoq#Dev26")));

    [Fact]
    public void TheSamePasswordGetsADifferentHashEachTime() =>
        Assert.NotEqual(PasswordHasher.Hash("Estoq#Dev26"), PasswordHasher.Hash("Estoq#Dev26"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a hash")]
    [InlineData("pbkdf2-sha256$100000$!!$!!")]
    public void AnEmptyOrDamagedHashNeverMatches(string? stored) =>
        Assert.False(PasswordHasher.Verify("Estoq#Dev26", stored));

    [Fact]
    public void TheSeededDevelopmentHashesMatchTheDevelopmentPassword()
    {
        // The hash in data/dummy_staff.csv for Carlos Mendoza (owner); the development password is documented in docs/technical/data-model.md.
        const string seeded = "pbkdf2-sha256$100000$ZXN0b3EtZGV2LXNhbHQtMDE=$hsTIbNAgLa0F8XBjQbQFjuZKRqTz2jrDLbZmxeeKebc=";
        Assert.True(PasswordHasher.Verify("Estoq#Dev26", seeded));
    }
}
