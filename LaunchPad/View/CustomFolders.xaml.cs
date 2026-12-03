using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;

namespace LaunchPad.View
{
	public partial class CustomFolders : Window
	{
		public ObservableCollection<string> SelectedFolders { get; } = new();

		/// <summary>A fejlécben pirulaként megjelenő, automatikusan szkennelt platformok.</summary>
		public string[] Platforms { get; } = { "Steam", "Epic", "GOG", "Ubisoft", "EA", "Battle.net" };

		public bool WantsScan { get; private set; }

		public CustomFolders()
		{
			InitializeComponent();
			DataContext = this;
		}

		/// <summary>Nincs rendszer-címsor, ezért a saját fejlécnél fogva húzható az ablak.</summary>
		private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
		{
			if (e.ButtonState == MouseButtonState.Pressed)
				DragMove();
		}

		private void AddFolder_Click(object sender, RoutedEventArgs e)
		{
			var dialog = new Microsoft.Win32.OpenFolderDialog
			{
				Title = "Select a folder to scan for games"
			};

			if (dialog.ShowDialog(this) == true && !SelectedFolders.Contains(dialog.FolderName))
			{
				SelectedFolders.Add(dialog.FolderName);
			}
		}

		/// <summary>A sor saját X gombja: a gomb DataContext-je maga a mappa útvonala.</summary>
		private void RemoveFolder_Click(object sender, RoutedEventArgs e)
		{
			if (sender is FrameworkElement { DataContext: string folder })
				SelectedFolders.Remove(folder);
		}

		// A fejléc X-e is ezt hívja: bezárás = kihagyás.
		private void Skip_Click(object sender, RoutedEventArgs e)
		{
			WantsScan = false;
			DialogResult = true;
		}

		private void Continue_Click(object sender, RoutedEventArgs e)
		{
			WantsScan = true;
			DialogResult = true;
		}
	}
}
