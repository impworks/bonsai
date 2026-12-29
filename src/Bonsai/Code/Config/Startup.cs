using System;
using Bonsai.Code.Services;
using Bonsai.Code.Services.Config;
using JetBrains.Annotations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ModelContextProtocol.AspNetCore;
using OpenIddict.Validation.AspNetCore;
using Serilog;

namespace Bonsai.Code.Config;

[UsedImplicitly]
public partial class Startup
{
    public Startup(IWebHostEnvironment env, IConfiguration config)
    {
        // the host configuration already includes appsettings.json, appsettings.{env}.json,
        // environment variables and command line arguments (and allows tests to override them)
        Configuration = config.Get<StaticConfig>();
        Environment = env;

        ConfigValidator.EnsureValid(Configuration);
        LocaleProvider.SetLocale(Configuration.Locale);
    }

    private StaticConfig Configuration { get; }
    private IWebHostEnvironment Environment { get; }

    /// <summary>
    /// Registers all required services in the dependency injection container.
    /// </summary>
    public void ConfigureServices(IServiceCollection services)
    {
        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
        AppContext.SetSwitch("Npgsql.DisableDateTimeInfinityConversions", true);
        AppContext.SetSwitch("System.Drawing.EnableUnixSupport", true);

        // order is crucial
        ConfigureMvcServices(services);
        ConfigureDatabaseServices(services);
        ConfigureAuthServices(services);
        ConfigureSearchServices(services);
        ConfigureMapster(services);
        ConfigureAppServices(services);
        ConfigureMcpServices(services);
    }

    /// <summary>
    /// Configures the web framework pipeline.
    /// </summary>
    public void Configure(IApplicationBuilder app)
    {
        var startupService = app.ApplicationServices.GetService<StartupService>();

        if (Environment.IsDevelopment())
        {
            app.UseBrowserLink();
            app.UseSerilogRequestLogging();
        }

        if (Configuration.WebServer.RequireHttps)
            app.UseHttpsRedirection();

        if (Configuration.Debug.DetailedExceptions)
            app.UseDeveloperExceptionPage();
            
        InitDatabase(app);
            
        app.UseForwardedHeaders(GetforwardedHeadersOptions())
           .UseStatusCodePagesWithReExecute("/error/{0}")
           .UseStaticFiles()
           .UseRequestLocalization(LocaleProvider.GetLocaleCode())
           .Use(startupService.RenderLoadingPage)
           .UseRouting()
           .UseAuthentication()
           .UseAuthorization()
           .UseSession()
           .UseCookiePolicy()
           .UseEndpoints(x =>
           {
               x.MapAreaControllerRoute("admin", "Admin", "admin/{controller}/{action}/{id?}");
               x.MapAreaControllerRoute("mcp-area", "Mcp", "mcp/{controller}/{action}/{id?}");
               x.MapControllers();

               // MCP server endpoint (SSE/HTTP transport) - requires OAuth authentication
               x.MapMcp("/mcp/server")
                   .RequireAuthorization(policy =>
                       policy.AddAuthenticationSchemes(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)
                             .RequireAuthenticatedUser())
                   // clients need the original 401 to re-authenticate, not the re-executed error page
                   .WithMetadata(new SkipStatusCodePagesAttribute());
           });
    }

    /// <summary>
    /// Configures the options for header forwarding.
    /// </summary>
    private ForwardedHeadersOptions GetforwardedHeadersOptions()
    {
        var opts = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.All,
        };
        opts.KnownProxies.Clear();
        opts.KnownIPNetworks.Clear();
        return opts;
    }
}