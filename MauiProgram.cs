using Microsoft.Extensions.Logging;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Utility;
using LedgerAndroid.Src.ViewModels;
using LedgerAndroid.Src.Views;
using Microsoft.Maui;
using Microsoft.Maui.Hosting;

namespace LedgerAndroid;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var salt = "";
        BuildConfig.Users[0] = new User
        {
            Username = "admin",
            Role = Role.Admin,
            PasswordHash = AuthService.HashPassword("Admin@@", out salt),
            Salt = salt
        };

        var builder = MauiApp.CreateBuilder();
        _ = builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
            });

        // Register services - these will be injected at build time
        // Register SQLite not needed since we use Excel parsing only

        // Register utility services
        builder.Services.AddSingleton(SLogFactory());

        // Register core services
        //builder.Services.AddSingleton<IMailService>(s => new MailServiceImpl(BuildConfig.ImapUsername, BuildConfig.ImapPassword));
        builder.Services.AddSingleton<IMailService>(s => new DemoFileMailServiceImpl());
        builder.Services.AddSingleton<IWorkbookParser, WorkbookParser>();
        builder.Services.AddSingleton<IWorkbookValidator, WorkbookValidator>();
        builder.Services.AddSingleton<ICacheService, CacheServiceImpl>();
        builder.Services.AddSingleton<IAliasService>(s => new AliasService(BuildConfig.Salespeople));
        builder.Services.AddSingleton<ISalesService, SalesService>();
        builder.Services.AddSingleton<IAuthService>(s => new AuthService(BuildConfig.Users));
        builder.Services.AddSingleton<ISessionService, SessionServiceImpl>();

        builder.Services.AddTransient<LoginViewModel>();
        builder.Services.AddTransient<AdminDashboardViewModel>();
        builder.Services.AddTransient<SalespersonDashboardViewModel>();
        builder.Services.AddTransient<DataEntryViewModel>();
        builder.Services.AddTransient<DataEntryPage>();
        builder.Services.AddTransient<TransactionDetailViewModel>();
        builder.Services.AddTransient<TransactionDetailPage>();

        SmoothScrollHelper.ConfigureAndroidScrollHandlers();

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