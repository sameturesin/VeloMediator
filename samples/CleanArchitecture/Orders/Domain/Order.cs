namespace Shop.Orders.Domain;

/// <summary>Knows its rules and nothing about databases, HTTP or the mediator.</summary>
public sealed class Order
{
    private Order(string product, int count, decimal total) => (Product, Count, Total) = (product, count, total);

    public int Id { get; private set; }

    public string Product { get; private set; }

    public int Count { get; private set; }

    public decimal Total { get; private set; }

    public bool IsCancelled { get; private set; }

    public static Order Place(string product, int count, decimal price)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        return new Order(product, count, count * price);
    }

    /// <returns>False when it was cancelled before.</returns>
    public bool Cancel()
    {
        var changed = !IsCancelled;
        IsCancelled = true;
        return changed;
    }
}
