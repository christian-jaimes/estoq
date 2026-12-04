using Estoq.Core.Feedback;
using Xunit;

namespace Estoq.Core.Tests;

public class SkeletonPolicyTests
{
    [Fact]
    public void FirstOpenOfAScreenShowsTheSkeleton()
    {
        var policy = new SkeletonPolicy();

        Assert.True(policy.ShouldShow("dashboard"));
    }

    [Fact]
    public void QuickLoadHidesTheSkeletonNextTime()
    {
        var policy = new SkeletonPolicy();

        policy.Record("sales", TimeSpan.FromMilliseconds(80));

        Assert.False(policy.ShouldShow("sales"));
    }

    [Fact]
    public void SlowLoadKeepsTheSkeletonNextTime()
    {
        var policy = new SkeletonPolicy();

        policy.Record("inventory", SkeletonPolicy.SlowAfter);

        Assert.True(policy.ShouldShow("inventory"));
    }

    [Fact]
    public void LoadJustUnderTheLimitIsQuick()
    {
        var policy = new SkeletonPolicy();

        policy.Record("movements", SkeletonPolicy.SlowAfter - TimeSpan.FromMilliseconds(1));

        Assert.False(policy.ShouldShow("movements"));
    }

    [Fact]
    public void LatestLoadWins()
    {
        var policy = new SkeletonPolicy();

        policy.Record("sales", TimeSpan.FromSeconds(1));
        policy.Record("sales", TimeSpan.FromMilliseconds(50));

        Assert.False(policy.ShouldShow("sales"));
    }

    [Fact]
    public void ScreensAreMeasuredSeparately()
    {
        var policy = new SkeletonPolicy();

        policy.Record("sales", TimeSpan.FromMilliseconds(10));

        Assert.False(policy.ShouldShow("sales"));
        Assert.True(policy.ShouldShow("movements"));
    }

    [Fact]
    public void ResetMakesEveryScreenColdAgain()
    {
        var policy = new SkeletonPolicy();
        policy.Record("sales", TimeSpan.FromMilliseconds(10));

        policy.Reset();

        Assert.True(policy.ShouldShow("sales"));
    }

    [Theory]
    [InlineData(0, 500)]
    [InlineData(200, 300)]
    [InlineData(499, 1)]
    [InlineData(500, 0)]
    [InlineData(900, 0)]
    public void SkeletonStaysUpAtLeastTheMinimum(int shownForMs, int expectedRemainingMs)
    {
        var remaining = SkeletonPolicy.RemainingVisible(TimeSpan.FromMilliseconds(shownForMs));

        Assert.Equal(TimeSpan.FromMilliseconds(expectedRemainingMs), remaining);
    }
}
