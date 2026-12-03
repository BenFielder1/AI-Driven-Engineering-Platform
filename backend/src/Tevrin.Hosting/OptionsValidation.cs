using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Tevrin.Hosting;

/// <summary>FR-431: options bound from configuration and validated when the host starts, so a bad value stops the host
/// with the setting's name instead of failing on first use.</summary>
public static class OptionsValidation
{
    /// <summary>Binds <typeparamref name="TOptions"/> to <paramref name="sectionName"/>, validates its data annotations and
    /// validates on start. Further <c>Validate</c> calls on the result run after the annotations.</summary>
    public static OptionsBuilder<TOptions> AddValidatedOptions<TOptions>(this IServiceCollection services, string sectionName)
        where TOptions : class
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionName);
        return services.AddOptions<TOptions>()
            .BindConfiguration(sectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
    }
}
