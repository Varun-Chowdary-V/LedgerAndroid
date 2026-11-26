using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Utility;
#if ANDROID
using Android.App;
using Android.Content;
using AndroidX.Biometric;
using AndroidX.Core.Content;
using AndroidX.Fragment.App;
#endif

namespace LedgerAndroid.Src.Services;

public sealed class DeviceLockService : IDeviceLockService
{
    private const string PhoneLockPreferenceKey = "phone_lock_enabled";

#if ANDROID
    // Matches AndroidX.Biometric.BiometricManager.Authenticators bitmask values (BIOMETRIC_WEAK | DEVICE_CREDENTIAL).
    private const int AuthenticatorBiometricWeak = 0x00FF;
    private const int AuthenticatorDeviceCredential = 0x8000;
    private const int AllowedAuthenticatorsMask = AuthenticatorBiometricWeak | AuthenticatorDeviceCredential;
#endif

    public bool IsPhoneLockEnabled
    {
        get => Preferences.Default.Get(PhoneLockPreferenceKey, false);
        set => Preferences.Default.Set(PhoneLockPreferenceKey, value);
    }

    public Task<bool> IsDeviceLockAvailableAsync(CancellationToken ct = default)
    {
#if ANDROID
        try
        {
            var context = Platform.CurrentActivity ?? Android.App.Application.Context;
            if (context == null)
                return Task.FromResult(false);

            var manager = BiometricManager.From(context);
            var canAuth = manager.CanAuthenticate(AllowedAuthenticatorsMask);
            if (canAuth == BiometricManager.BiometricSuccess)
                return Task.FromResult(true);

            var keyguard = context.GetSystemService(Context.KeyguardService) as KeyguardManager;
            return Task.FromResult(keyguard?.IsDeviceSecure == true);
        }
        catch (Exception ex)
        {
            Logger.Warning($"Device lock availability check failed: {ex.Message}");
            return Task.FromResult(false);
        }
#else
        return Task.FromResult(false);
#endif
    }

    public async Task<OperationResult> AuthenticateAsync(string title, string subtitle, CancellationToken ct = default)
    {
#if ANDROID
        var activity = Platform.CurrentActivity as FragmentActivity;
        if (activity == null)
            return OperationResult.Fail("Screen lock prompt cannot open outside an active window.");

        var available = await IsDeviceLockAvailableAsync(ct);
        if (!available)
            return OperationResult.Fail("No phone PIN, pattern, or biometric lock is configured on this device.");

        var tcs = new TaskCompletionSource<OperationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var reg = ct.Register(() => tcs.TrySetResult(OperationResult.Fail("Authentication canceled.")));

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            try
            {
                var executor = ContextCompat.GetMainExecutor(activity);
                var callback = new PromptCallback(tcs);
                var prompt = new BiometricPrompt(activity, executor, callback);

                var infoBuilder = new BiometricPrompt.PromptInfo.Builder()
                    .SetTitle(string.IsNullOrWhiteSpace(title) ? "Verify Device Lock" : title)
                    .SetSubtitle(string.IsNullOrWhiteSpace(subtitle) ? "Use fingerprint, face, PIN, pattern, or password" : subtitle)
                    .SetAllowedAuthenticators(AllowedAuthenticatorsMask);

                prompt.Authenticate(infoBuilder.Build());
            }
            catch (Exception ex)
            {
                Logger.Error("BiometricPrompt launch failed", ex);
                tcs.TrySetResult(OperationResult.Fail($"Phone lock authentication failed: {ex.Message}"));
            }
        });

        return await tcs.Task;
#else
        return OperationResult.Fail("Phone lock authentication is only supported on Android.");
#endif
    }

#if ANDROID
    private sealed class PromptCallback : BiometricPrompt.AuthenticationCallback
    {
        private readonly TaskCompletionSource<OperationResult> _tcs;

        public PromptCallback(TaskCompletionSource<OperationResult> tcs)
        {
            _tcs = tcs;
        }

        public override void OnAuthenticationSucceeded(BiometricPrompt.AuthenticationResult result)
        {
            base.OnAuthenticationSucceeded(result);
            _tcs.TrySetResult(OperationResult.Ok("Phone lock verified."));
        }

        public override void OnAuthenticationError(int errorCode, Java.Lang.ICharSequence? errString)
        {
            base.OnAuthenticationError(errorCode, errString);
            var msg = errString?.ToString();
            _tcs.TrySetResult(OperationResult.Fail(string.IsNullOrWhiteSpace(msg) ? "Phone lock verification canceled." : msg));
        }

        public override void OnAuthenticationFailed()
        {
            base.OnAuthenticationFailed();
            // Do not complete here; Android keeps the prompt open for retry or PIN/Pattern fallback.
        }
    }
#endif
}