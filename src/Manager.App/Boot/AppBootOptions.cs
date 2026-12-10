using Microsoft.Extensions.DependencyInjection;

namespace Manager.App.Boot;

public sealed record AppBootOptions
{
    public string? DataDirectory { get; init; }

    public Action<IServiceCollection>? ConfigureServices { get; init; }
}