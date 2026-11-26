using Android.App;
using Android.Content.PM;
using Android.OS;
using AndroidX.Activity;

namespace LedgerAndroid;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    private SystemBackPressedCallback? _backCallback;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        _backCallback = new SystemBackPressedCallback(this);
        OnBackPressedDispatcher.AddCallback(this, _backCallback);
    }

    protected override void OnResume()
    {
        base.OnResume();
        if (_backCallback != null)
            _backCallback.Enabled = true;

        (Microsoft.Maui.Controls.Shell.Current as AppShell)?.ResetExitPrompt();
    }

    private sealed class SystemBackPressedCallback : OnBackPressedCallback
    {
        private readonly MainActivity _activity;

        public SystemBackPressedCallback(MainActivity activity) : base(true)
        {
            _activity = activity;
        }

        public override void HandleOnBackPressed()
        {
            if (Microsoft.Maui.Controls.Shell.Current is AppShell shell && shell.HandleSystemBack())
                return;

            // Second deliberate back press at root: temporarily yield to system exit.
            Enabled = false;
            try
            {
                _activity.OnBackPressedDispatcher.OnBackPressed();
            }
            catch
            {
                _activity.Finish();
            }
        }
    }
}
