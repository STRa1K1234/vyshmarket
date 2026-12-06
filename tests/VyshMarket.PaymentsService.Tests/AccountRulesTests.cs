using VyshMarket.PaymentsService.Payments;

namespace VyshMarket.PaymentsService.Tests;

public class AccountRulesTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(100.5)]
    public void ValidateInitialBalance_NonNegative_ReturnsTrue(decimal balance)
    {
        var ok = AccountRules.ValidateInitialBalance(balance, out var error);

        Assert.True(ok);
        Assert.Null(error);
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(-100)]
    public void ValidateInitialBalance_Negative_ReturnsFalse(decimal balance)
    {
        var ok = AccountRules.ValidateInitialBalance(balance, out var error);

        Assert.False(ok);
        Assert.Equal("InitialBalance must be non-negative.", error);
    }

    [Theory]
    [InlineData(0.01)]
    [InlineData(100)]
    public void ValidateDepositAmount_Positive_ReturnsTrue(decimal amount)
    {
        var ok = AccountRules.ValidateDepositAmount(amount, out var error);

        Assert.True(ok);
        Assert.Null(error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5.5)]
    public void ValidateDepositAmount_NonPositive_ReturnsFalse(decimal amount)
    {
        var ok = AccountRules.ValidateDepositAmount(amount, out var error);

        Assert.False(ok);
        Assert.Equal("Deposit amount must be positive.", error);
    }

    [Theory]
    [InlineData(100, 50, true)]
    [InlineData(100, 100, true)]   // ровно в ноль — можно
    [InlineData(100, 100.01, false)]
    [InlineData(0, 1, false)]
    [InlineData(50, 0, false)]     // нулевое списание запрещено
    [InlineData(50, -10, false)]
    public void CanDebit_ChecksBalanceAndAmount(decimal balance, decimal amount, bool expected)
    {
        Assert.Equal(expected, AccountRules.CanDebit(balance, amount));
    }
}