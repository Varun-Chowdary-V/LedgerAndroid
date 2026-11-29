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
        var adminHash = AuthService.HashPassword("Admin@@", out var adminSalt);
        var adminAnswerHash = AuthService.HashPassword("2026", out var adminAnswerSalt);
        BuildConfig.Users[0] = new User
        {
            Username = "admin",
            Role = Role.Admin,
            FullName = "Administrator",
            Email = "admin@sriindiramarketing.in",
            Phone = "9800000001",
            PasswordHash = adminHash,
            Salt = adminSalt,
            SecurityQuestion = "Default recovery PIN",
            SecurityAnswerHash = adminAnswerHash,
            SecurityAnswerSalt = adminAnswerSalt,
            UpdatedAt = AuthService.BaselineProvisionedUtc
        };

        var salesHash = AuthService.HashPassword("SMN00001", out var salesSalt);
        var salesAnswerHash = AuthService.HashPassword("0001", out var salesAnswerSalt);
        BuildConfig.Users[1] = new User
        {
            Username = "SMN00001",
            Role = Role.Salesperson,
            LinkedSalespersonId = "SMN00001",
            FullName = "Chodi Sandeep Kumar Dora",
            Email = "sales1@sriindiramarketing.in",
            Phone = "9800000002",
            PasswordHash = salesHash,
            Salt = salesSalt,
            SecurityQuestion = "Default recovery PIN",
            SecurityAnswerHash = salesAnswerHash,
            SecurityAnswerSalt = salesAnswerSalt,
            UpdatedAt = AuthService.BaselineProvisionedUtc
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
        // Register SQLite not needed since we use Excel parsing + Central Google Drive Hub

        // Register utility services
        builder.Services.AddSingleton(SLogFactory());

        // Register core services
        builder.Services.AddSingleton<ICloudHubService, CloudHubService>();
        builder.Services.AddSingleton<IMailService, CentralHubMailService>();
        builder.Services.AddSingleton<IWorkbookParser, WorkbookParser>();
        builder.Services.AddSingleton<IWorkbookValidator, WorkbookValidator>();
        builder.Services.AddSingleton<ICacheService, CacheServiceImpl>();
        builder.Services.AddSingleton<IAliasService>(s => new AliasService(BuildConfig.Salespeople));
        builder.Services.AddSingleton<ISalesService, SalesService>();
        builder.Services.AddSingleton<IAuthService>(s => new AuthService(
            BuildConfig.Users,
            s.GetRequiredService<IAliasService>().GetAllSalespeople(),
            s.GetRequiredService<ICloudHubService>()));
        builder.Services.AddSingleton<ISessionService, SessionServiceImpl>();
        builder.Services.AddSingleton<IReportExportService, ReportExportService>();
        builder.Services.AddSingleton<IDashboardPreloadService, DashboardPreloadService>();

        builder.Services.AddTransient<MainPage>();

        builder.Services.AddTransient<WelcomeViewModel>();
        builder.Services.AddTransient<WelcomePage>();
        builder.Services.AddTransient<LoginViewModel>();
        builder.Services.AddTransient<LoginPage>();
        builder.Services.AddTransient<AdminDashboardViewModel>();
        builder.Services.AddTransient<AdminDashboardPage>();
        builder.Services.AddTransient<SalespersonDashboardViewModel>();
        builder.Services.AddTransient<SalespersonDashboardPage>();
        builder.Services.AddTransient<DataEntryViewModel>();
        builder.Services.AddTransient<DataEntryPage>();
        builder.Services.AddTransient<TransactionDetailViewModel>();
        builder.Services.AddTransient<TransactionDetailPage>();
        builder.Services.AddTransient<ProfileViewModel>();
        builder.Services.AddTransient<ProfilePage>();
        builder.Services.AddTransient<ResetPasswordViewModel>();
        builder.Services.AddTransient<ResetPasswordPage>();
        builder.Services.AddTransient<ForgotPasswordViewModel>();
        builder.Services.AddTransient<ForgotPasswordPage>();
        builder.Services.AddTransient<SettingsViewModel>();
        builder.Services.AddTransient<SettingsPage>();
        builder.Services.AddTransient<ManageAccountsViewModel>();
        builder.Services.AddTransient<ManageAccountsPage>();
        builder.Services.AddTransient<UploadExcelViewModel>();
        builder.Services.AddTransient<UploadExcelPage>();
        builder.Services.AddTransient<AnalyticsViewModel>();
        builder.Services.AddTransient<AnalyticsPage>();
        builder.Services.AddTransient<PartyRulesViewModel>();
        builder.Services.AddTransient<PartyRulesPage>();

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