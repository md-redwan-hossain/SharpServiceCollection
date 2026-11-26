using SharpServiceCollection.Enums;
using SharpServiceCollection.Interfaces.Internal;

namespace SharpServiceCollection.Attributes;

[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public sealed class InjectableDependencyAttribute : Attribute, IServiceLifetime, IServiceKey, ITryAddService, IServicePriority
{
    public InstanceLifetime Lifetime { get; }
    public ResolveBy ResolveBy { get; }
    public string Key { get; set; }
    public int Priority { get; set; }

    private bool _tryAdd;
    public bool TryAdd
    {
        get => _tryAdd;
        set
        {
            if (!value && _enumerable)
            {
                throw new InvalidOperationException(
                    $"{nameof(Enumerable)} can't be true when {nameof(TryAdd)} is false");
            }

            _tryAdd = value;
        }
    }

    private bool _enumerable;
    public bool Enumerable
    {
        get => _enumerable;
        set
        {
            if (!_tryAdd && value)
            {
                throw new InvalidOperationException(
                    $"{nameof(Enumerable)} can't be true when {nameof(TryAdd)} is false");
            }

            _enumerable = value;
        }
    }

    public InjectableDependencyAttribute(InstanceLifetime lifetime, ResolveBy resolveBy)
    {
        Lifetime = lifetime;
        ResolveBy = resolveBy;
        Key = string.Empty;
        _tryAdd = true;
        _enumerable = false;
    }
}

[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public sealed class InjectableDependencyAttribute<T> : Attribute, IServiceLifetime, IServiceKey, ITryAddService, IServicePriority
{
    public InstanceLifetime Lifetime { get; }
    public string Key { get; set; }
    public int Priority { get; set; }

    private bool _tryAdd;
    public bool TryAdd
    {
        get => _tryAdd;
        set
        {
            if (!value && _enumerable)
            {
                throw new InvalidOperationException(
                    $"{nameof(Enumerable)} can't be true when {nameof(TryAdd)} is false");
            }

            _tryAdd = value;
        }
    }

    private bool _enumerable;
    public bool Enumerable
    {
        get => _enumerable;
        set
        {
            if (!_tryAdd && value)
            {
                throw new InvalidOperationException(
                    $"{nameof(Enumerable)} can't be true when {nameof(TryAdd)} is false");
            }

            _enumerable = value;
        }
    }

    public InjectableDependencyAttribute(InstanceLifetime lifetime)
    {
        Lifetime = lifetime;
        Key = string.Empty;
        _tryAdd = true;
        _enumerable = false;
    }
}
