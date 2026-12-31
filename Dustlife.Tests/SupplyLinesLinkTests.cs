// Dustlife (A-Life for Kenshi) for Meitou. Author: PZA. Licence: GPLv3 or later.
using Dustlife.Game;

namespace Dustlife.Tests;

/// <summary>
/// SupplyLinesLink's "never throws" contract: mismatched EconomyApi member signatures, failing static initializers and
/// throwing delegate targets all fall back cleanly.
/// </summary>
public sealed class SupplyLinesLinkTests
{
    sealed class BadStockReturnApi
    {
        public const int Version = 1;
        public static bool Active => true;
        public static string Stock(string node, string good) => "plenty";
        public static bool TryConsume(string node, string good, double amount, string reason) => true;
    }

    sealed class BadTryConsumeReturnApi
    {
        public const int Version = 1;
        public static bool Active => true;
        public static double Stock(string node, string good) => 10;
        public static void TryConsume(string node, string good, double amount, string reason) { }
    }

    sealed class BadActiveTypeApi
    {
        public const int Version = 1;
        public static string Active => "yes";
        public static double Stock(string node, string good) => 10;
        public static bool TryConsume(string node, string good, double amount, string reason) => true;
    }

    sealed class BadFoodDaysReturnApi
    {
        public const int Version = 1;
        public static bool Active => true;
        public static double Stock(string node, string good) => 10;
        public static bool TryConsume(string node, string good, double amount, string reason) => true;
        public static string FoodDays(string node) => "five";
    }

    sealed class ThrowingVersionApi
    {
        public static readonly int Version = 1;
        static ThrowingVersionApi() => throw new InvalidOperationException("EconomyApi type initializer failed");
        public static bool Active => true;
        public static double Stock(string node, string good) => 10;
        public static bool TryConsume(string node, string good, double amount, string reason) => true;
    }

    [Theory]
    [InlineData(typeof(BadStockReturnApi))]
    [InlineData(typeof(BadTryConsumeReturnApi))]
    [InlineData(typeof(BadActiveTypeApi))]
    [InlineData(typeof(BadFoodDaysReturnApi))]
    [InlineData(typeof(ThrowingVersionApi))]
    public void Incompatible_EconomyApi_members_never_throw_and_leave_the_link_unbound(Type apiType)
    {
        var link = new SupplyLinesLink(() => apiType);

        for (int i = 0; i < 4; i++)
        {
            Assert.False(link.Active);
            Assert.False(link.Bound);
            Assert.False(link.Running);
            Assert.Equal(0, link.Stock("1-Test", "food"));
            Assert.Equal(-1, link.FoodDays("1-Test"));
            Assert.False(link.TryConsume("1-Test", "food", 5, "raise"));
        }

        Assert.Contains("not found", link.Summary());
    }

    sealed class ThrowingCallsApi
    {
        public const int Version = 1;
        public static bool Active => throw new InvalidOperationException("Active failed");
        public static double Stock(string node, string good) => throw new InvalidOperationException("Stock failed");
        public static bool TryConsume(string node, string good, double amount, string reason) => throw new InvalidOperationException("TryConsume failed");
        public static double FoodDays(string node) => throw new InvalidOperationException("FoodDays failed");
    }

    [Fact]
    public void Throwing_EconomyApi_calls_never_throw()
    {
        var link = new SupplyLinesLink(() => typeof(ThrowingCallsApi));

        Assert.False(link.Active);
        Assert.False(link.Running);
        Assert.Equal(0, link.Stock("1-Test", "food"));
        Assert.Equal(-1, link.FoodDays("1-Test"));
        Assert.False(link.TryConsume("1-Test", "food", 5, "raise"));
        Assert.True(link.Bound);
        Assert.Equal(5, link.Failed);
    }

    sealed class ThrowingEnabledApi
    {
        public const int Version = 1;
        public static bool Active => true;
        public static bool Enabled => throw new InvalidOperationException("Enabled failed");
        public static double Stock(string node, string good) => 10;
        public static bool TryConsume(string node, string good, double amount, string reason) => true;
    }

    [Fact]
    public void Throwing_Enabled_property_never_throws()
    {
        var link = new SupplyLinesLink(() => typeof(ThrowingEnabledApi));

        Assert.True(link.Active);
        Assert.False(link.Running);
        Assert.Equal(1, link.Failed);
    }

    sealed class NonFiniteApi
    {
        public const int Version = 1;
        public static bool Active => true;
        public static double Stock(string node, string good) => double.NaN;
        public static bool TryConsume(string node, string good, double amount, string reason) => true;
        public static double FoodDays(string node) => double.PositiveInfinity;
    }

    [Fact]
    public void Non_finite_delegate_answers_fall_back()
    {
        var link = new SupplyLinesLink(() => typeof(NonFiniteApi));

        Assert.True(link.Active);
        Assert.Equal(0, link.Stock("1-Test", "food"));
        Assert.Equal(-1, link.FoodDays("1-Test"));
        Assert.Equal(0, link.Stocked);
        Assert.Equal(0, link.FoodAnswers);
    }
}
