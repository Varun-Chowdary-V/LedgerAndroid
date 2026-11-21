using Microsoft.Extensions.Logging;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Models;
using Microsoft.Maui;
using Microsoft.Maui.Hosting;

namespace LedgerAndroid;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<AppShell>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
            });

        // Register services - these will be injected at build time
        // Register SQLite not needed since we use Excel parsing only

        // Register utility services
        builder.Services.AddSingleton<ILoggerFactory>(SLogFactory());
        builder.Services.AddSingleton<Logger>();

        // Register core services
        builder.Services.AddSingleton<IMailService, MailServiceImpl>();
        builder.Services.AddSingleton<IWorkbookParser, WorkbookParser>();
        builder.Services.AddSingleton<IWorkbookValidator, WorkbookValidator>();
        builder.Services.AddSingleton<ICacheService, CacheServiceImpl>();
        builder.Services.AddSingleton<IAliasService, AliasService>();
        builder.Services.AddSingleton<ISalesService, SalesService>();
        builder.Services.AddSingleton<IAuthService, AuthService>();
        builder.Services.AddSingleton<ISessionService, SessionServiceImpl>();

        // Register models
        builder.Services.AddSingleton<Role>();
        builder.Services.AddSingleton<PaymentStatus>();
        builder.Services.AddSingleton<DeliveryStatus>();
        builder.Services.AddSingleton<GrnRequired>();

        builder.Services.AddSingleton<User[]>(BuildConfig.Users);
        builder.Services.AddSingleton<Salesperson[]>(BuildConfig.Salespeople);

        return builder.Build();
    }

    private static ILoggerFactory SLogFactory()
    {
        var factory = LoggerFactory.Create(config =>
        {
            config.AddFilter("Microsoft", LogLevel.Warning);
            config.AddFilter("System", LogLevel.Warning);
            config.AddFilter("LedgerAndroid", LogLevel.Debug);
        });
        return factory;
    }
}