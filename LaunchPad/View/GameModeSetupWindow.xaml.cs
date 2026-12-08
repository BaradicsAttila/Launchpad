using System.Windows;
using System.Windows.Input;
using LaunchPad.Model;
using LaunchPad.Services;
using Microsoft.Extensions.DependencyInjection;

namespace LaunchPad.View
{
	/// <summary>
	/// Első indításkor (és a frissítés utáni első indításkor a régi felhasználóknál is): mi történjen a Play gombnál.
	/// A fejléc X-e is a Continue-t hívja, a kiválasztott állapot érvényes marad.
	/// </summary>
	public partial class GameModeSetupWindow : Window
	{
		private readonly SettingsService _settings;

		public GameModeSetupWindow()
		{
			InitializeComponent();

			_settings = App.ServiceProvider.GetRequiredService<SettingsService>();
		}

		/// <summary>Nincs rendszer-címsor, ezért a saját fejlécnél fogva húzható az ablak.</summary>
		private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
		{
			if (e.ButtonState == MouseButtonState.Pressed)
				DragMove();
		}

		private void Continue_Click(object sender, RoutedEventArgs e)
		{
			_settings.Current.GameModeBehavior =
				AutoRadio.IsChecked == true ? LaunchBehavior.Auto
				: AskRadio.IsChecked == true ? LaunchBehavior.Ask
				: LaunchBehavior.Off;

			_settings.Save();
			DialogResult = true;
		}
	}
}
