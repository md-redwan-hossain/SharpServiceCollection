namespace SharpServiceCollection.Interfaces;

public interface IServiceProviderOperation
{
    Task ExecuteAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken = default);
}

public interface IServiceProviderOperation<in TContext>
{
    Task ExecuteAsync(IServiceProvider serviceProvider, TContext context, CancellationToken cancellationToken = default);
}
