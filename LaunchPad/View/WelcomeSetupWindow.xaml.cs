using System.Windows;
using System.Windows.Input;
using LaunchPad.Helpers;
using LaunchPad.Model;
using LaunchPad.Services;
using LaunchPad.ViewModel;
using Microsoft.Extensions.DependencyInjection;

namespace LaunchPad.View
{
	/// <summary>
	/// Első indításkor: téma, a bezárás viselkedése (tray / kilépés) és a Windows-indítás.
	/// A téma kiválasztás azonnal látszik (és mentődik); a többit a Continue / X menti.
	/// </summary>
	public partial class WelcomeSetupWindow : Window
	{
		private readonly SettingsService _settings;

		public WelcomeSetupWindow()
		{
			InitializeComponent();

			_settings = App.ServiceProvider.GetRequiredService<SettingsService>();
			ThemePickerControl.DataContext = new ThemePickerViewModel(_settings);

			// A felhasználó képernyőjénél ne legyen magasabb az ablak (a tartalom görgethető).
			MaxHeight = SystemParameters.WorkArea.Height;
		}

		/// <summary>Nincs rendszer-címsor, ezért a saját fejlécnél fogva húzható az ablak.</summary>
		private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
		{
			if (e.ButtonState == MouseButtonState.Pressed)
				DragMove();
		}

		// A fejléc X-e is ezt hívja: a kiválasztott állapot érvényes marad.
		private void Continue_Click(object sender, RoutedEventArgs e)
		{
			var settings = _settings.Current;

			settings.CloseToTray = CloseTrayRadio.IsChecked == true;
			settings.StartupMode = StartTrayRadio.IsChecked == true ? StartupMode.Tray
				: StartNormalRadio.IsChecked == true ? StartupMode.Normal
				: StartupMode.Off;

			_settings.Save();
			StartupHelper.Apply(settings.StartupMode);

			DialogResult = true;
		}
	}
}
