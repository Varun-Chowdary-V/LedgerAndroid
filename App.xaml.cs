using LedgerAndroid.Src.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace LedgerAndroid;

public partial class App : Application
{
	public App()
	{
		InitializeComponent();
		SettingsViewModel.ApplySavedThemeOnStartup();
    }

	protected override Window CreateWindow(IActivationState? activationState)
	{
		var window = new Window(new AppShell())
		{
			Title = "Sri Indira Marketing Ledger"
		};

		if (DeviceInfo.Current.Idiom == DeviceIdiom.Desktop)
		{
			window.Width = 1280;
			window.Height = 840;
			window.MinimumWidth = 860;
			window.MinimumHeight = 620;
		}

		return window;
	}
}