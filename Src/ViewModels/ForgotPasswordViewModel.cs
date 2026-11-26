using System.Security.Cryptography;
using System.Windows.Input;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;

namespace LedgerAndroid.Src.ViewModels;

public sealed class ForgotPasswordViewModel : BaseViewModel
{
    public const string Route = "ForgotPasswordPage";

    private readonly IAuthService _authService;
    private readonly IMailService _mailService;

    private string _identifier = string.Empty;
    private User? _matchedUser;
    private string _securityAnswerInput = string.Empty;
    private string _verificationCodeInput = string.Empty;
    private string? _activeOtpCode;
    private DateTime _otpExpiresAtUtc;
    private string? _generatedCodeNotice;
    private string? _statusErrorMessage;
    private string _loadingText = "Verifying...";

    public string LoadingText
    {
        get => _loadingText;
        private set => SetProperty(ref _loadingText, value);
    }

    public string Identifier
    {
        get => _identifier;
        set => SetProperty(ref _identifier, value);
    }

    public bool HasFoundAccount => _matchedUser != null;

    public string MatchedUsername => _matchedUser?.Username ?? string.Empty;
    public string MatchedDisplayName => _matchedUser?.DisplayName ?? string.Empty;
    public string MatchedRoleDisplay => _matchedUser?.RoleDisplay ?? string.Empty;

    public string MaskedContactSummary
    {
        get
        {
            if (_matchedUser == null)
                return string.Empty;

            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(_matchedUser.Email))
                parts.Add(MaskEmail(_matchedUser.Email));
            if (!string.IsNullOrWhiteSpace(_matchedUser.Phone))
                parts.Add(MaskPhone(_matchedUser.Phone));
            if (!string.IsNullOrWhiteSpace(_matchedUser.LinkedSalespersonId))
                parts.Add(_matchedUser.LinkedSalespersonId);

            return parts.Count > 0 ? string.Join(" · ", parts) : "Registered account";
        }
    }

    public bool HasSecurityQuestion =>
        _matchedUser != null &&
        !string.IsNullOrWhiteSpace(_matchedUser.SecurityAnswerHash);

    public string SecurityQuestionText =>
        string.IsNullOrWhiteSpace(_matchedUser?.SecurityQuestion)
            ? "Security PIN / Answer"
            : _matchedUser.SecurityQuestion;

    public string SecurityAnswerInput
    {
        get => _securityAnswerInput;
        set => SetProperty(ref _securityAnswerInput, value);
    }

    public string VerificationCodeInput
    {
        get => _verificationCodeInput;
        set => SetProperty(ref _verificationCodeInput, value);
    }

    public string? GeneratedCodeNotice
    {
        get => _generatedCodeNotice;
        private set => SetProperty(ref _generatedCodeNotice, value);
    }

    public string? StatusErrorMessage
    {
        get => _statusErrorMessage;
        private set => SetProperty(ref _statusErrorMessage, value);
    }

    public ICommand FindAccountCommand { get; }
    public ICommand ChangeAccountCommand { get; }
    public ICommand VerifySecurityCommand { get; }
    public ICommand SendCodeCommand { get; }
    public ICommand VerifyCodeCommand { get; }
    public ICommand BackToLoginCommand { get; }

    public ForgotPasswordViewModel(IAuthService authService, IMailService mailService)
    {
        _authService = authService;
        _mailService = mailService;

        FindAccountCommand = new Command(async () => await FindAccountAsync());
        ChangeAccountCommand = new Command(ResetLookupState);
        VerifySecurityCommand = new Command(async () => await VerifySecurityAsync());
        SendCodeCommand = new Command(async () => await SendVerificationCodeAsync());
        VerifyCodeCommand = new Command(async () => await VerifyOneTimeCodeAsync());
        BackToLoginCommand = new Command(async () => await Shell.Current.GoToAsync(".."));
    }

    private async Task FindAccountAsync()
    {
        StatusErrorMessage = null;
        GeneratedCodeNotice = null;
        LoadingText = "Finding account...";

        if (string.IsNullOrWhiteSpace(Identifier))
        {
            StatusErrorMessage = "Enter username, email, phone, or salesperson ID.";
            return;
        }

        IsBusy = true;
        try
        {
            var found = await _authService.FindUserForRecoveryAsync(Identifier);
            if (found == null)
            {
                StatusErrorMessage = "No matching account found.";
                return;
            }

            if (!found.IsActive)
            {
                StatusErrorMessage = "This account is inactive and cannot sign in or reset password. Contact an Admin.";
                return;
            }

            SetMatchedUser(found);
        }
        catch (Exception ex)
        {
            StatusErrorMessage = $"Account lookup failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void SetMatchedUser(User? user)
    {
        _matchedUser = user;
        _activeOtpCode = null;
        SecurityAnswerInput = string.Empty;
        VerificationCodeInput = string.Empty;
        GeneratedCodeNotice = null;
        StatusErrorMessage = null;

        OnPropertyChanged(nameof(HasFoundAccount));
        OnPropertyChanged(nameof(MatchedUsername));
        OnPropertyChanged(nameof(MatchedDisplayName));
        OnPropertyChanged(nameof(MatchedRoleDisplay));
        OnPropertyChanged(nameof(MaskedContactSummary));
        OnPropertyChanged(nameof(HasSecurityQuestion));
        OnPropertyChanged(nameof(SecurityQuestionText));
    }

    private void ResetLookupState()
    {
        SetMatchedUser(null);
    }

    private async Task VerifySecurityAsync()
    {
        StatusErrorMessage = null;
        if (_matchedUser == null)
            return;

        if (string.IsNullOrWhiteSpace(SecurityAnswerInput))
        {
            StatusErrorMessage = "Enter your recovery answer or PIN.";
            return;
        }

        LoadingText = "Verifying recovery PIN...";
        IsBusy = true;
        try
        {
            var ok = await _authService.VerifySecurityAnswerAsync(_matchedUser.Username, SecurityAnswerInput);
            if (!ok)
            {
                StatusErrorMessage = "Incorrect recovery answer or PIN.";
                return;
            }

            await NavigateToResetAsync();
        }
        catch (Exception ex)
        {
            StatusErrorMessage = $"Verification failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SendVerificationCodeAsync()
    {
        StatusErrorMessage = null;
        GeneratedCodeNotice = null;
        _activeOtpCode = null;

        if (_matchedUser == null)
            return;

        if (string.IsNullOrWhiteSpace(_matchedUser.Email) || !_matchedUser.Email.Contains('@') || !_matchedUser.Email.Contains('.'))
        {
            StatusErrorMessage = "This account does not have a registered email address. Ask an administrator to add an email or reset your password.";
            return;
        }

        LoadingText = "Sending verification code to email...";
        IsBusy = true;

        try
        {
            var otpCode = RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString();
            var sendResult = await _mailService.SendVerificationCodeAsync(
                _matchedUser.Email,
                _matchedUser.DisplayName,
                otpCode);

            if (!sendResult.Success)
            {
                _activeOtpCode = null;
                GeneratedCodeNotice = null;
                StatusErrorMessage = sendResult.ErrorMessage ?? "Verification email could not be sent. Please try again later.";
                return;
            }

            _activeOtpCode = otpCode;
            _otpExpiresAtUtc = DateTime.UtcNow.AddMinutes(10);
            GeneratedCodeNotice = $"Verification code sent to {MaskEmail(_matchedUser.Email)}. Check your inbox or spam folder (valid 10 min).";
        }
        catch (Exception ex)
        {
            _activeOtpCode = null;
            GeneratedCodeNotice = null;
            StatusErrorMessage = $"Failed to send verification email: {ex.Message}";
            Utility.Logger.Error("ForgotPassword email send exception", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task VerifyOneTimeCodeAsync()
    {
        StatusErrorMessage = null;
        if (_matchedUser == null)
            return;

        if (string.IsNullOrEmpty(_activeOtpCode))
        {
            StatusErrorMessage = "Send a verification code to your email first.";
            return;
        }

        if (DateTime.UtcNow > _otpExpiresAtUtc)
        {
            StatusErrorMessage = "Verification code expired. Send a new code.";
            _activeOtpCode = null;
            return;
        }

        if (!string.Equals(VerificationCodeInput.Trim(), _activeOtpCode, StringComparison.Ordinal))
        {
            StatusErrorMessage = "Invalid verification code.";
            return;
        }

        try
        {
            await NavigateToResetAsync();
        }
        catch (Exception ex)
        {
            StatusErrorMessage = $"Failed to open reset screen: {ex.Message}";
        }
    }

    private async Task NavigateToResetAsync()
    {
        if (_matchedUser == null)
            return;

        await Shell.Current.GoToAsync(ResetPasswordViewModel.Route, new Dictionary<string, object>
        {
            [ResetPasswordViewModel.VerifiedUsernameQueryKey] = _matchedUser.Username,
            [ResetPasswordViewModel.IsRecoveryQueryKey] = true
        });
    }

    private static string MaskEmail(string email)
    {
        var atIndex = email.IndexOf('@');
        if (atIndex <= 1)
            return email;

        return $"{email[0]}***{email[(atIndex - 1)..]}";
    }

    private static string MaskPhone(string phone)
    {
        var digits = new string(phone.Where(char.IsDigit).ToArray());
        if (digits.Length < 4)
            return phone;

        return $"******{digits[^4..]}";
    }
}