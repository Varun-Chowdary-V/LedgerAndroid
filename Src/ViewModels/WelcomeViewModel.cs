using System.Windows.Input;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using LedgerAndroid.Src.Utility;

namespace LedgerAndroid.Src.ViewModels;

public sealed class WelcomeViewModel : BaseViewModel
{
    private readonly ISessionService _sessionService;
    private readonly IAuthService _authService;
    private readonly IAliasService _aliasService;
    private readonly IDashboardPreloadService _preloadService;

    private string _greetingTitle = "Welcome!";
    private string _roleBadge = "Account Workspace";
    private string _statusMessage = "Preparing your dashboard...";
    private bool _hasFatalError;
    private bool _isLoadingData = true;
    private bool _isRunning;
    private bool _navigatedAway;
    private User? _currentUser;

    public string GreetingTitle
    {
        get => _greetingTitle;
        private set => SetProperty(ref _greetingTitle, value);
    }

    public string RoleBadge
    {
        get => _roleBadge;
        private set => SetProperty(ref _roleBadge, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public bool HasFatalError
    {
        get => _hasFatalError;
        private set => SetProperty(ref _hasFatalError, value);
    }

    public bool IsLoadingData
    {
        get => _isLoadingData;
        private set => SetProperty(ref _isLoadingData, value);
    }

    public ICommand RetryCommand { get; }
    public ICommand BackToLoginCommand { get; }

    public WelcomeViewModel(
        ISessionService sessionService,
        IAuthService authService,
        IAliasService aliasService,
        IDashboardPreloadService preloadService)
    {
        _sessionService = sessionService;
        _authService = authService;
        _aliasService = aliasService;
        _preloadService = preloadService;

        RetryCommand = new Command(async () => await StartAsync(forceRestart: true));
        BackToLoginCommand = new Command(async () =>
        {
            await _sessionService.ClearSessionAsync();
            _preloadService.Invalidate();
            if (Shell.Current is AppShell shell)
            {
                await shell.GoToAsync("//LoginPage");
                shell.ApplyRole(null);
            }
        });
    }

    public void ResetForEntry()
    {
        _navigatedAway = false;
        _isRunning = false;
        HasFatalError = false;
        ErrorMessage = null;
        IsLoadingData = true;
        StatusMessage = "Fetching latest records...";
    }

    public async Task StartAsync(bool forceRestart = false)
    {
        if (_isRunning || (_navigatedAway && !forceRestart))
            return;

        _isRunning = true;
        HasFatalError = false;
        ErrorMessage = null;
        IsLoadingData = true;

        try
        {
            var session = await _sessionService.RestoreSessionAsync();
            if (session == null)
            {
                if (Shell.Current is AppShell loginShell)
                {
                    await loginShell.GoToAsync("//LoginPage");
                    loginShell.ApplyRole(null);
                }
                return;
            }

            var liveUser = await _authService.GetUserAsync(session.Username) ?? session;
            if (!liveUser.IsActive)
            {
                await _sessionService.ClearSessionAsync();
                if (Shell.Current is AppShell inactiveShell)
                {
                    await inactiveShell.GoToAsync("//LoginPage");
                    inactiveShell.ApplyRole(null);
                }
                return;
            }

            _currentUser = liveUser;
            ApplyUserHeader(liveUser);

            var result = await _preloadService.PrepareAfterLoginAsync(liveUser);
            if (!result.Success)
            {
                HasFatalError = true;
                IsLoadingData = false;
                ErrorMessage = result.ErrorMessage ?? "Could not load dashboard data. Please try again.";
                StatusMessage = "Data sync interrupted";
                return;
            }

            if (_navigatedAway || _currentUser == null)
                return;

            _navigatedAway = true;
            if (Shell.Current is AppShell shell)
                await shell.NavigateToDashboardAsync(_currentUser);
        }
        catch (Exception ex)
        {
            Logger.Error("Welcome prefetch error", ex);
            HasFatalError = true;
            IsLoadingData = false;
            ErrorMessage = $"Unable to prepare dashboard: {ex.Message}";
            StatusMessage = "Could not complete startup sync";
        }
        finally
        {
            _isRunning = false;
        }
    }

    private void ApplyUserHeader(User user)
    {
        var displayName = !string.IsNullOrWhiteSpace(user.FullName)
            ? user.FullName.Trim()
            : user.Username.Trim();

        GreetingTitle = $"Welcome, {displayName}";

        if (user.Role == Role.Admin)
        {
            RoleBadge = "Admin Workspace · Company Overview";
        }
        else
        {
            var spId = IdGenerator.NormalizeSalespersonId(user.LinkedSalespersonId);
            var sp = !string.IsNullOrWhiteSpace(spId) ? _aliasService.GetSalespersonById(spId) : null;
            RoleBadge = sp != null
                ? $"Salesperson · {sp.Id}"
                : (!string.IsNullOrWhiteSpace(spId) ? $"Salesperson · {spId}" : "Salesperson Workspace");
        }
    }
}
