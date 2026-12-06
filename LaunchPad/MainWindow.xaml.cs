using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using LaunchPad.Services;
using Microsoft.Extensions.DependencyInjection;

namespace LaunchPad
{
	public partial class MainWindow : Window
	{
		public MainWindow()
		{
			InitializeComponent();

			Closing += MainWindow_Closing;
			StateChanged += MainWindow_StateChanged;
		}

		private void Grid_MouseDown(object sender, MouseButtonEventArgs e)
		{
			((UIElement)sender).Focus();
		}

		private static SettingsService? Settings =>
			App.ServiceProvider?.GetService<SettingsService>();

		/// <summary>
		/// Az X gomb: ha be van kapcsolva a "tray", az ablak csak eltűnik (az app fut tovább,
		/// a játékidő-követés is). A tényleges kilépés a tray menü "Exit" pontja.
		/// </summary>
		private void MainWindow_Closing(object? sender, CancelEventArgs e)
		{
			if (App.IsExiting) return;
			if (Settings?.Current.CloseToTray != true) return;

			e.Cancel = true;

			// A Closing eseményben tilos Hide()-ot hívni, ezért utána, külön üzenetként.
			Dispatcher.BeginInvoke(new Action(HideToTray), DispatcherPriority.Background);
		}

		private void MainWindow_StateChanged(object? sender, EventArgs e)
		{
			if (WindowState != WindowState.Minimized) return;
			if (Settings?.Current.MinimizeToTray != true) return;

			HideToTray();
		}

		private void HideToTray()
		{
			Hide();
			(Application.Current as App)?.OnWindowHiddenToTray();
		}
	}
}
