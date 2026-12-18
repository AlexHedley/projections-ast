namespace Store;

public interface IOrderService
{
    decimal CalculateTotal(decimal subtotal);
}

public sealed class OrderService : IOrderService
{
    public int DiscountPercent { get; set; }

    public decimal CalculateTotal(decimal subtotal)
    {
        return subtotal * (1 - DiscountPercent / 100m);
    }
}
