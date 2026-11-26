using System.Windows.Input;
using LedgerAndroid.Src.Services;

namespace LedgerAndroid.Src.ViewModels;

public sealed class ResetPasswordViewModel : BaseViewModel, IQueryAttributable
{
    public const string Route = "ResetPasswordPage";
    public const string VerifiedUsernameQueryKey = "VerifiedUsername";
    public const string IsRecoveryQueryKey = "IsRecovery";

    private readonly IAuthService _authService;
    private readonly ISessionService _sessionService;

    private string _targetUsername = string.Empty;
    private bool _isRecoveryMode;
    private string _currentPassword = string.Empty;
    private string _newPassword = string.Empty;
    private string _confirmPassword = string.Empty;
    private bool _hideCurrentPassword = true;
    private bool _hideNewPassword = true;
    private bool _hideConfirmPassword = true;
    private string? _successMessage;
    private string? _statusErrorMessage;

    public string TargetUsername
    {
        get => _targetUsername;
        private set => SetProperty(ref _targetUsername, value);
    }

    public bool IsRecoveryMode
    {
        get => _isRecoveryMode;
        private set
        {
            if (SetProperty(ref _isRecoveryMode, value))
                OnPropertyChanged(nameof(PageHeading));
        }
    }

    public string PageHeading => IsRecoveryMode ? "Create New Password" : "Reset Password";

    public string CurrentPassword
    {
        get => _currentPassword;
        set => SetProperty(ref _currentPassword, value);
    }

    public string NewPassword
    {
        get => _newPassword;
        set
        {
            if (SetProperty(ref _newPassword, value))
            {
                OnPropertyChanged(nameof(HasMinLength));
                OnPropertyChanged(nameof(HasMixedCharacters));
                OnPropertyChanged(nameof(PasswordsMatch));
            }
        }
    }

    public string ConfirmPassword
    {
        get => _confirmPassword;
        set
        {
            if (SetProperty(ref _confirmPassword, value))
                OnPropertyChanged(nameof(PasswordsMatch));
        }
    }

    public bool HideCurrentPassword
    {
        get => _hideCurrentPassword;
        private set
        {
            if (SetProperty(ref _hideCurrentPassword, value))
                OnPropertyChanged(nameof(CurrentToggleLabel));
        }
    }

    public bool HideNewPassword
    {
        get => _hideNewPassword;
        private set
        {
            if (SetProperty(ref _hideNewPassword, value))
                OnPropertyChanged(nameof(NewToggleLabel));
        }
    }

    public bool HideConfirmPassword
    {
        get => _hideConfirmPassword;
        private set
        {
            if (SetProperty(ref _hideConfirmPassword, value))
                OnPropertyChanged(nameof(ConfirmToggleLabel));
        }
    }

    public string CurrentToggleLabel => HideCurrentPassword ? "Show" : "Hide";
    public string NewToggleLabel => HideNewPassword ? "Show" : "Hide";
    public string ConfirmToggleLabel => HideConfirmPassword ? "Show" : "Hide";

    public bool HasMinLength => !string.IsNullOrEmpty(NewPassword) && NewPassword.Length >= 6;
    public bool HasMixedCharacters => !string.IsNullOrEmpty(NewPassword) && NewPassword.Any(char.IsLetter) && NewPassword.Any(char.IsDigit);
    public bool PasswordsMatch => !string.IsNullOrEmpty(NewPassword) && NewPassword == ConfirmPassword;

    public string? SuccessMessage
    {
        get => _successMessage;
        private set => SetProperty(ref _successMessage, value);
    }

    public string? StatusErrorMessage
    {
        get => _statusErrorMessage;
        private set => SetProperty(ref _statusErrorMessage, value);
    }

    public ICommand SubmitCommand { get; }
    public ICommand ToggleCurrentPasswordCommand { get; }
    public ICommand ToggleNewPasswordCommand { get; }
    public ICommand ToggleConfirmPasswordCommand { get; }
    public ICommand GoBackCommand { get; }

    public ResetPasswordViewModel(IAuthService authService, ISessionService sessionService)
    {
        _authService = authService;
        _sessionService = sessionService;

        SubmitCommand = new Command(async () => await SubmitAsync());
        ToggleCurrentPasswordCommand = new Command(() => HideCurrentPassword = !HideCurrentPassword);
        ToggleNewPasswordCommand = new Command(() => HideNewPassword = !HideNewPassword);
        ToggleConfirmPasswordCommand = new Command(() => HideConfirmPassword = !HideConfirmPassword);
        GoBackCommand = new Command(async () => await NavigateBackAsync());
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue(IsRecoveryQueryKey, out var recObj) && recObj is bool recBool)
            IsRecoveryMode = recBool;
        else
            IsRecoveryMode = false;

        if (query.TryGetValue(VerifiedUsernameQueryKey, out var userObj) && userObj is string userStr)
            TargetUsername = userStr;
    }

    public async Task InitializeAsync()
    {
        if (!string.IsNullOrWhiteSpace(TargetUsername))
            return;

        var sessionUser = await _sessionService.RestoreSessionAsync();
        if (sessionUser != null)
            TargetUsername = sessionUser.Username;
    }

    private async Task SubmitAsync()
    {
        SuccessMessage = null;
        StatusErrorMessage = null;

        if (string.IsNullOrWhiteSpace(TargetUsername))
        {
            StatusErrorMessage = "Account not identified.";
            return;
        }

        if (!IsRecoveryMode && string.IsNullOrEmpty(CurrentPassword))
        {
            StatusErrorMessage = "Enter your current password.";
            return;
        }

        if (!HasMinLength)
        {
            StatusErrorMessage = "New password must be at least 6 characters.";
            return;
        }

        if (!PasswordsMatch)
        {
            StatusErrorMessage = "New password and confirmation do not match.";
            return;
        }

        IsBusy = true;
        try
        {
            var result = IsRecoveryMode
                ? await _authService.ResetPasswordAsync(TargetUsername, NewPassword)
                : await _authService.ChangePasswordAsync(TargetUsername, CurrentPassword, NewPassword);

            if (!result.Success)
            {
                StatusErrorMessage = result.ErrorMessage;
                return;
            }

            if (!IsRecoveryMode)
            {
                var refreshed = await _authService.GetUserAsync(TargetUsername);
                if (refreshed != null)
                    await _sessionService.SaveSessionAsync(refreshed);
            }

            CurrentPassword = string.Empty;
            NewPassword = string.Empty;
            ConfirmPassword = string.Empty;
            SuccessMessage = result.Message;

            await Task.Delay(900);
            await NavigateBackAsync();
        }
        catch (Exception ex)
        {
            StatusErrorMessage = $"Password update failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task NavigateBackAsync()
    {
        if (IsRecoveryMode)
            await Shell.Current.GoToAsync("//LoginPage");
        else
            await Shell.Current.GoToAsync("..");
    }
}