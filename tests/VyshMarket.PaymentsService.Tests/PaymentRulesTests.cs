using VyshMarket.PaymentsService.Payments;

namespace VyshMarket.PaymentsService.Tests;

public class PaymentRulesTests
{
    [Fact]
    public void Process_PositiveAmount_Succeeds()
    {
        var (succeeded, reason) = PaymentRules.Process(150m, "Ivan");

        Assert.True(succeeded);
        Assert.Null(reason);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10.5)]
    public void Process_NonPositiveAmount_Fails(decimal amount)
    {
        var (succeeded, reason) = PaymentRules.Process(amount, "Ivan");

        Assert.False(succeeded);
        Assert.Equal("Amount must be positive.", reason);
    }

    [Theory]
    [InlineData("Decline Customer")]
    [InlineData("i DECLINE you")]
    public void Process_CustomerNameContainsDecline_Fails(string name)
    {
        var (succeeded, reason) = PaymentRules.Process(100m, name);

        Assert.False(succeeded);
        Assert.Equal("Payment declined by issuer.", reason);
    }

    [Fact]
    public void Process_NeutralCustomerName_Succeeds()
    {
        var (succeeded, reason) = PaymentRules.Process(100m, "Petr");

        Assert.True(succeeded);
        Assert.Null(reason);
    }
}