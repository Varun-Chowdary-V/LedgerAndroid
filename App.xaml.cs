using LedgerAndroid.Src.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace LedgerAndroid;

public partial class App : Application
{
	public App()
	{
		InitializeComponent();
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		var window = new Window(new AppShell())
		{
			Title = "Sri Indira Marketing Ledger"
		};

		if (DeviceInfo.Current.Idiom == DeviceIdiom.Desktop)
		{
			window.Width = 1360;
			window.Height = 860;
			window.MinimumWidth = 920;
			window.MinimumHeight = 640;
		}

		return window;
	}
}