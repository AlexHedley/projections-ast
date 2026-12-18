namespace Store;

public interface IOrderService
{
    decimal CalculateTotal(decimal subtotal);
    bool CanCheckout(decimal subtotal);
}

public sealed class OrderService : IOrderService
{
    public decimal DiscountPercent { get; set; }

    public decimal CalculateTotal(decimal subtotal)
    {
        return subtotal * (1 - DiscountPercent / 100m) + 5m;
    }

    public bool CanCheckout(decimal subtotal) => subtotal > 0;
}
