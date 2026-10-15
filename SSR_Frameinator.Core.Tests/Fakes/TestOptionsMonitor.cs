using Microsoft.Extensions.Options;

namespace SSR_Frameinator.Core.Tests.Fakes;

/// <summary>An <see cref="IOptionsMonitor{TOptions}"/> whose value tests can swap, like a settings.json reload.</summary>
internal sealed class TestOptionsMonitor<T>(T value) : IOptionsMonitor<T>
{
    public T CurrentValue { get; set; } = value;

    public T Get(string? name) => CurrentValue;

    public IDisposable? OnChange(Action<T, string?> listener) => null;
}
