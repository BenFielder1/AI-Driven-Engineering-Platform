using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tevrin.Infrastructure.Git;

namespace Tevrin.IntegrationTests.Support;

/// <summary>The real step checkouts, with <see cref="OnJoin"/> around every join.</summary>
public class InterceptedCheckouts : DispatchProxy
{
    private IStepCheckouts _inner = null!;

    public delegate Task<StepJoinResult> Join(IStepCheckouts inner, Func<Task<StepJoinResult>> join);

    private Join OnJoin { get; set; } = null!;

    public static void Use(IServiceCollection services, Join onJoin)
    {
        services.RemoveAll<IStepCheckouts>();
        services.AddSingleton(sp =>
        {
            var proxy = Create<IStepCheckouts, InterceptedCheckouts>();
            var self = (InterceptedCheckouts)(object)proxy;
            (self._inner, self.OnJoin) = ((IStepCheckouts)sp.GetRequiredService<IWorkingCopies>(), onJoin);
            return proxy;
        });
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        return targetMethod.Name == nameof(IStepCheckouts.JoinAsync)
            ? OnJoin(_inner, () => (Task<StepJoinResult>)targetMethod.Invoke(_inner, args)!)
            : targetMethod.Invoke(_inner, args);
    }
}

/// <summary>The real Git providers, except that publishing a branch fails.</summary>
public class UnpublishedBranches : DispatchProxy
{
    private IGitProvider _inner = null!;

    public static void Use(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var local = services.Single(d => d.ServiceType == typeof(IGitProvider) && d.ImplementationType?.Name == "LocalGitProvider");
        services.Remove(local);
        services.AddScoped(sp =>
        {
            var proxy = Create<IGitProvider, UnpublishedBranches>();
            ((UnpublishedBranches)(object)proxy)._inner = (IGitProvider)ActivatorUtilities.CreateInstance(sp, local.ImplementationType!);
            return proxy;
        });
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        return targetMethod.Name == nameof(IGitProvider.PublishBranchAsync)
            ? Task.FromResult(GitOutcome.Failed("The remote rejected the push.", transient: false))
            : targetMethod.Invoke(_inner, args);
    }
}

/// <summary>A disk with a set amount of free space.</summary>
public sealed class FixedDisk(long? free) : IWorkspaceDisk
{
    public long? Free { get; set; } = free;

    public long? FreeBytes() => Free;
}
