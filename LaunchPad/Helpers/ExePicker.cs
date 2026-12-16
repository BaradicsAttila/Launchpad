using System.Windows;
using LaunchPad.Model;

namespace LaunchPad.Helpers
{
	/// <summary>
	/// Közös "válassz egy exe-t a játékhoz" fájlválasztó (Library "Change exe path" és az első indításkori ablak).
	/// A választó a játék jelenlegi exe-jének mappájában nyílik meg.
	/// </summary>
	public static class ExePicker
	{
		/// <summary>A kiválasztott exe teljes útvonala, vagy null, ha a felhasználó megszakította.</summary>
		public static string? Pick(Game game, Window? owner)
		{
			var dialog = new Microsoft.Win32.OpenFileDialog
			{
				Title = "Select the executable to launch for this game",
				Filter = "Executable files (*.exe)|*.exe",
				CheckFileExists = true
			};

			var folder = PathHelper.FindExistingFolder(game.Source);
			if (folder != null) dialog.InitialDirectory = folder;

			bool? result = (owner is { IsVisible: true }) ? dialog.ShowDialog(owner) : dialog.ShowDialog();
			return result == true ? dialog.FileName : null;
		}
	}
}
