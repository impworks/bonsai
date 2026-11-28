using Bonsai.Code.Infrastructure;
using Mapster;
using MapsterMapper;
using Microsoft.Extensions.DependencyInjection;

namespace Bonsai.Code.Config;

public partial class Startup
{
    /// <summary>
    /// Registers Mapster.
    /// </summary>
    private void ConfigureMapster(IServiceCollection services)
    {
        services.AddSingleton(CreateMapper());
    }

    /// <summary>
    /// Creates the mapper with all known mappings registered and compiled.
    /// </summary>
    public static IMapper CreateMapper()
    {
        var config = new TypeAdapterConfig
        {
            RequireExplicitMapping = true,
        };

        foreach (var map in RuntimeHelper.GetAllInstances<IMapped>())
            map.Configure(config);

        config.Compile();
        return new Mapper(config);
    }
}