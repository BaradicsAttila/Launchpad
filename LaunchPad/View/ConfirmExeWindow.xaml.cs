using System.IO;
using System.Windows;
using LaunchPad.Helpers;
using LaunchPad.Model;

namespace LaunchPad.View
{
	/// <summary>
	/// Egy játék ELSŐ indításakor (az appból) felugró ablak: kiírja a jelenlegi exe nevét és helyét.
	/// Okézható (Launch), vagy átírható az exe ("Change exe path...") - ilyenkor a GameLauncher
	/// ugyanúgy cseréli le az exe-t, mintha a Libraryban nyomtunk volna a Change exe path-ra, és azzal indít.
	/// A bezárás / Cancel nem indítja el a játékot.
	/// </summary>
	public partial class ConfirmExeWindow : Window
	{
		private readonly Game _game;

		/// <summary>Ha a felhasználó másik exe-t választott: annak útvonala, különben null.</summary>
		public string? NewExePath { get; private set; }

		public ConfirmExeWindow(Game game, Window? owner)
		{
			InitializeComponent();

			_game = game;

			if (owner != null)
			{
				Owner = owner;
				WindowStartupLocation = WindowStartupLocation.CenterOwner;
			}
			else
			{
				// Nincs látható főablak: középre kerül, és a tálcán is látszik, hogy ne vesszen el.
				WindowStartupLocation = WindowStartupLocation.CenterScreen;
				ShowInTaskbar = true;
			}

			var exe = PathHelper.NormalizeFile(game.Source) ?? game.Source;

			TitleText.Text = $"Launch {game.Name}?";
			IconImage.Source = game.Icon;
			FileNameText.Text = Path.GetFileName(exe);
			FolderText.Text = Path.GetDirectoryName(exe) ?? string.Empty;
			FolderText.ToolTip = exe;
		}

		private void Launch_Click(object sender, RoutedEventArgs e)
		{
			DialogResult = true;
		}

		private void Change_Click(object sender, RoutedEventArgs e)
		{
			// Ha a választó megszakad, az ablak nyitva marad.
			var picked = ExePicker.Pick(_game, this);
			if (picked == null) return;

			NewExePath = picked;
			DialogResult = true;
		}

		private void Cancel_Click(object sender, RoutedEventArgs e)
		{
			DialogResult = false;
		}
	}
}
