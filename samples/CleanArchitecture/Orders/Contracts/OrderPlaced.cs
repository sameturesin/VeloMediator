using VeloMediator;

namespace Shop.Orders.Contracts;

/// <summary>What the orders module tells the others. Published after the order was saved.</summary>
public sealed record OrderPlaced(int OrderId, string Product, int Count) : INotification;
