using VeloMediator;

namespace Shop.Orders.Contracts;

/// <summary>What the orders module tells the others. Its handlers run in the transaction of the command.</summary>
public sealed record OrderPlaced(int OrderId, string Product, int Count) : IDomainEvent;
