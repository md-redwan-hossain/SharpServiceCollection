using Microsoft.Extensions.DependencyInjection;

namespace SharpServiceCollection.Interfaces;

public interface IServiceRegistration
{
    Task RegisterAsync(IServiceCollection services, CancellationToken cancellationToken = default);
}

public interface IServiceRegistration<in TContext>
{
    Task RegisterAsync(IServiceCollection services, TContext context, CancellationToken cancellationToken = default);
}
