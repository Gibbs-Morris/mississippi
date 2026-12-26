using Mississippi.Inlet.Generators.Abstractions;


namespace TestApp.Domain.Aggregates.Order.Commands;

[GenerateCommand(Route = "create")]
internal sealed record CreateOrder(string Product);
