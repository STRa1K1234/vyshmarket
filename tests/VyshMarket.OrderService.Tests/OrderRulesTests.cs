using VyshMarket.Contracts;
using VyshMarket.OrderService.Orders;

namespace VyshMarket.OrderService.Tests;

public class OrderRulesTests
{
    private static CreateOrderRequest ValidRequest() => new()
    {
        UserId = Guid.NewGuid(),
        CustomerName = "Ivan",
        Items = new List<CreateOrderItem>
        {
            new() { ProductName = "Book", Quantity = 2, UnitPrice = 100.50m },
        },
    };

    [Fact]
    public void Validate_EmptyUserId_ReturnsFalse()
    {
        var request = ValidRequest() with { UserId = Guid.Empty };

        var ok = OrderRules.Validate(request, out var error);

        Assert.False(ok);
        Assert.Equal("UserId is required.", error);
    }

    [Fact]
    public void Validate_ValidRequest_ReturnsTrue()
    {
        var ok = OrderRules.Validate(ValidRequest(), out var error);

        Assert.True(ok);
        Assert.Null(error);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public void Validate_EmptyCustomerName_ReturnsFalse(string? name)
    {
        var request = ValidRequest() with { CustomerName = name! };

        var ok = OrderRules.Validate(request, out var error);

        Assert.False(ok);
        Assert.Equal("CustomerName is required.", error);
    }

    [Fact]
    public void Validate_NoItems_ReturnsFalse()
    {
        var request = ValidRequest() with { Items = Array.Empty<CreateOrderItem>() };

        var ok = OrderRules.Validate(request, out var error);

        Assert.False(ok);
        Assert.Equal("At least one item is required.", error);
    }

    [Fact]
    public void Validate_EmptyProductName_ReturnsFalse()
    {
        var request = ValidRequest() with
        {
            Items = new List<CreateOrderItem>
            {
                new() { ProductName = " ", Quantity = 1, UnitPrice = 10m },
            },
        };

        var ok = OrderRules.Validate(request, out var error);

        Assert.False(ok);
        Assert.Equal("ProductName is required.", error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_NonPositiveQuantity_ReturnsFalse(int quantity)
    {
        var request = ValidRequest() with
        {
            Items = new List<CreateOrderItem>
            {
                new() { ProductName = "Book", Quantity = quantity, UnitPrice = 10m },
            },
        };

        var ok = OrderRules.Validate(request, out var error);

        Assert.False(ok);
        Assert.Equal("Quantity must be positive.", error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5.5)]
    public void Validate_NonPositiveUnitPrice_ReturnsFalse(decimal price)
    {
        var request = ValidRequest() with
        {
            Items = new List<CreateOrderItem>
            {
                new() { ProductName = "Book", Quantity = 1, UnitPrice = price },
            },
        };

        var ok = OrderRules.Validate(request, out var error);

        Assert.False(ok);
        Assert.Equal("UnitPrice must be positive.", error);
    }

    [Fact]
    public void CalculateTotal_SumsQuantityTimesPrice()
    {
        var request = new CreateOrderRequest
        {
            CustomerName = "Ivan",
            Items = new List<CreateOrderItem>
            {
                new() { ProductName = "Book", Quantity = 2, UnitPrice = 100.50m },
                new() { ProductName = "Pen", Quantity = 3, UnitPrice = 20m },
            },
        };

        Assert.Equal(261m, OrderRules.CalculateTotal(request));
    }

    [Fact]
    public void CalculateTotal_EmptyItems_ReturnsZero()
    {
        var request = new CreateOrderRequest { CustomerName = "Ivan" };

        Assert.Equal(0m, OrderRules.CalculateTotal(request));
    }
}