using Wayfinder.Services.Calculations;

namespace Wayfinder.Exchange.Tests.Support;

/// <summary>A one-function pack for tests: <c>demo.initials(name)</c>.</summary>
public sealed class InitialsPack(int version = 1) : ICalculationFunctionPack
{
    public string Name => "demo";

    public int Version { get; } = version;

    public IReadOnlyList<ICalculationFunction> Functions { get; } = [new Initials()];

    private sealed class Initials : ICalculationFunction
    {
        public string Name => "initials";

        public int MinArguments => 1;

        public int MaxArguments => 1;

        public string Description => "The initials of a name.";

        public object? Invoke(IReadOnlyList<object?> arguments) =>
            string.Concat((arguments[0] as string ?? throw new CalculationException("needs text."))
                .Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(part => part[0]));
    }
}
