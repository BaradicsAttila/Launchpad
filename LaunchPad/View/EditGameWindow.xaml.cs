using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using LaunchPad.Helpers;
using LaunchPad.Model;

namespace LaunchPad.View
{
	public partial class EditGameWindow : Window
	{
		private readonly Game _game;

		// A felhasználó által most kiválasztott fájl (még nincs bemásolva az ikon-tárolóba).
		private string? _pickedFile;
		private string? _customIconPath;

		/// <summary>A mentett név (csak DialogResult == true esetén érvényes).</summary>
		public string GameName { get; private set; } = string.Empty;

		/// <summary>Null = automatikus platform-felismerés.</summary>
		public string? PlatformOverride { get; private set; }

		/// <summary>Null = az exe saját ikonja.</summary>
		public string? CustomIconPath => _customIconPath;

		public EditGameWindow(Game game)
		{
			InitializeComponent();
			_game = game;

			NameBox.Text = game.Name;
			NameBox.SelectAll();
			NameBox.Focus();

			_customIconPath = game.CustomIconPath;
			IconPreview.Source = game.Icon;

			DetectedText.Text = $"Detected from the exe path: {game.DetectedPlatform}";

			var current = string.IsNullOrWhiteSpace(game.PlatformOverride) ? "Auto" : game.PlatformOverride;
			var chip = PlatformPanel.Children.OfType<RadioButton>()
				.FirstOrDefault(r => string.Equals(r.Tag as string, current, StringComparison.OrdinalIgnoreCase))
				?? PlatformPanel.Children.OfType<RadioButton>().First();
			chip.IsChecked = true;
		}

		private void ChooseIcon_Click(object sender, RoutedEventArgs e)
		{
			var dialog = new Microsoft.Win32.OpenFileDialog
			{
				Title = "Select an image or an executable to use as the icon",
				Filter = "Images and executables|*.png;*.jpg;*.jpeg;*.bmp;*.ico;*.exe|All files|*.*",
				CheckFileExists = true
			};

			// Az ikon általában a játék exe-je mellett van: ott nyílik meg a választó.
			var startFolder = PathHelper.FindExistingFolder(_game.Source);
			if (startFolder != null) dialog.InitialDirectory = startFolder;

			if (dialog.ShowDialog(this) != true) return;

			var preview = IconHelper.GetCustomIcon(dialog.FileName, 128);
			if (preview == null)
			{
				MessageBox.Show(this,
					"That file could not be used as an icon.",
					"LaunchPad",
					MessageBoxButton.OK,
					MessageBoxImage.Warning);
				return;
			}

			_pickedFile = dialog.FileName;
			_customIconPath = dialog.FileName;
			IconPreview.Source = preview;
		}

		private void ResetIcon_Click(object sender, RoutedEventArgs e)
		{
			_pickedFile = null;
			_customIconPath = null;
			IconPreview.Source = IconHelper.GetIcon(_game.Source, 128) ?? IconHelper.CreatePlaceholder(_game.Name);
		}

		private void Cancel_Click(object sender, RoutedEventArgs e)
		{
			DialogResult = false;
		}

		private void Save_Click(object sender, RoutedEventArgs e)
		{
			var name = NameBox.Text.Trim();
			if (name.Length == 0)
			{
				NameBox.Focus();
				return;
			}

			GameName = name;

			var chosen = PlatformPanel.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true);
			var tag = chosen?.Tag as string;
			PlatformOverride = string.IsNullOrEmpty(tag) || tag == "Auto" ? null : tag;

			// A képet bemásoljuk az app saját mappájába, hogy ne törjön el, ha az eredeti fájlt
			// később áthelyezik / törlik. Exe-nél csak az útvonalat tároljuk (onnan olvassuk ki az ikont).
			if (_pickedFile != null && !_pickedFile.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
				_customIconPath = CopyToIconStore(_pickedFile) ?? _pickedFile;

			DialogResult = true;
		}

		private static string? CopyToIconStore(string sourceFile)
		{
			try
			{
				var folder = Path.Combine(
					Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
					"LaunchPad", "Icons");
				Directory.CreateDirectory(folder);

				var target = Path.Combine(folder, $"{Guid.NewGuid():N}{Path.GetExtension(sourceFile)}");
				File.Copy(sourceFile, target);
				return target;
			}
			catch
			{
				return null;
			}
		}
	}
}
