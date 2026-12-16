using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LaunchPad.Helpers;
using LaunchPad.Model;
using LaunchPad.Services;
using LaunchPad.View;

namespace LaunchPad.ViewModel
{
	public partial class FontOption : ObservableObject
	{
		public string Name { get; }
		public FontFamily Family { get; }

		[ObservableProperty]
		private bool isSelected;

		public FontOption(string name)
		{
			Name = name;
			Family = new FontFamily(name);
		}
	}

	public partial class SettingsViewModel : ObservableObject
	{
		private static readonly string[] FontCandidates =
		{
			"Segoe UI", "Bahnschrift", "Calibri", "Arial", "Verdana",
			"Tahoma", "Trebuchet MS", "Georgia", "Consolas", "Cascadia Code"
		};

		private readonly SettingsService _settings;
		private readonly GameService _gameService;
		private readonly GameStorage _storage;
		private readonly GameInstallWatcher _installWatcher;
		private readonly UpdateService _updates;

		public ThemePickerViewModel ThemePicker { get; }
		public ObservableCollection<FontOption> FontChoices { get; } = new();
		public ObservableCollection<string> CustomGameFolders { get; } = new();

		public SettingsViewModel(
			SettingsService settingsService,
			GameService gameService,
			GameStorage storage,
			GameInstallWatcher installWatcher,
			UpdateService updates)
		{
			_settings = settingsService;
			_gameService = gameService;
			_storage = storage;
			_installWatcher = installWatcher;
			_updates = updates;

			ThemePicker = new ThemePickerViewModel(settingsService);

			BuildFonts();
			ReloadFolders();
			CustomGameFolders.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasNoFolders));
			BuildGameModes();
			// Gyenge feliratkozás: a Settings nézet minden megnyitáskor új VM-et kap, ez így nem tartja életben a régieket.
			PropertyChangedEventManager.AddHandler(_updates, OnUpdatesChanged, string.Empty);
		}

		private AppSettings S => _settings.Current;

		// -------------------------------------------------------------------
		// GAMING MODES
		// -------------------------------------------------------------------

		/// <summary>A felhasználó által felvett egyéni appok (exe-k).</summary>
		public ObservableCollection<CustomGameModeApp> CustomApps { get; } = new();

		public bool HasNoCustomApps => CustomApps.Count == 0;

		public bool GameModeAuto { get => S.GameModeBehavior == LaunchBehavior.Auto; set { if (value) SetGameMode(LaunchBehavior.Auto); } }
		public bool GameModeAsk { get => S.GameModeBehavior == LaunchBehavior.Ask; set { if (value) SetGameMode(LaunchBehavior.Ask); } }
		public bool GameModeOff { get => S.GameModeBehavior == LaunchBehavior.Off; set { if (value) SetGameMode(LaunchBehavior.Off); } }

		private void SetGameMode(LaunchBehavior behavior)
		{
			if (S.GameModeBehavior == behavior) return;

			S.GameModeBehavior = behavior;
			_settings.Save();

			OnPropertyChanged(nameof(GameModeAuto));
			OnPropertyChanged(nameof(GameModeAsk));
			OnPropertyChanged(nameof(GameModeOff));
		}

		private void BuildGameModes()
		{
			foreach (var app in S.CustomGameModeApps)
				CustomApps.Add(app);
			CustomApps.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasNoCustomApps));
		}

		[RelayCommand]
		private void OpenPerGameBehavior()
		{
			var window = new PerGameBehaviorWindow();
			if (Application.Current.MainWindow is { IsVisible: true } owner)
				window.Owner = owner;
			window.ShowDialog();
		}

		[RelayCommand]
		private void AddCustomApp()
		{
			var dialog = new Microsoft.Win32.OpenFileDialog
			{
				Title = "Select an app to start together with your games",
				Filter = "Applications (*.exe)|*.exe",
				CheckFileExists = true
			};

			if (dialog.ShowDialog() != true) return;

			string path = dialog.FileName;
			if (CustomApps.Any(a => string.Equals(a.Path, path, StringComparison.OrdinalIgnoreCase))) return;

			// Név: az exe leírása (pl. "Overwolf"), ennek hiányában a fájlnév.
			string name = System.IO.Path.GetFileNameWithoutExtension(path);
			try
			{
				var info = FileVersionInfo.GetVersionInfo(path);
				if (!string.IsNullOrWhiteSpace(info.FileDescription))
					name = info.FileDescription.Trim();
			}
			catch { }

			CustomApps.Add(new CustomGameModeApp { Name = name, Path = path });
			PersistCustomApps();
		}

		[RelayCommand]
		private void RemoveCustomApp(CustomGameModeApp? app)
		{
			if (app == null) return;

			CustomApps.Remove(app);
			PersistCustomApps();

			// A törölt appot a játékok listáiból is kivesszük.
			foreach (var game in _gameService.Games.Where(g => g.GameModeIds != null && g.GameModeIds.Contains(app.Id)).ToList())
				game.GameModeIds = game.GameModeIds!.Where(id => id != app.Id).ToList();
		}

		private void PersistCustomApps()
		{
			S.CustomGameModeApps = CustomApps.ToList();
			_settings.Save();
		}

		// -------------------------------------------------------------------
		// KINÉZET
		// -------------------------------------------------------------------

		private void BuildFonts()
		{
			FontChoices.Clear();

			var installed = new HashSet<string>(
				Fonts.SystemFontFamilies.Select(f => f.Source),
				StringComparer.OrdinalIgnoreCase);

			foreach (var name in FontCandidates)
			{
				if (name != "Segoe UI" && !installed.Contains(name)) continue;
				FontChoices.Add(new FontOption(name)
				{
					IsSelected = string.Equals(name, S.FontFamily, StringComparison.OrdinalIgnoreCase)
				});
			}
		}

		[RelayCommand]
		private void SelectFont(FontOption? option)
		{
			if (option == null) return;

			_settings.SetFont(option.Name);
			foreach (var f in FontChoices)
				f.IsSelected = ReferenceEquals(f, option);
		}

		// -------------------------------------------------------------------
		// INDULÁS ÉS ABLAK
		// -------------------------------------------------------------------

		public bool StartupOff { get => S.StartupMode == StartupMode.Off; set { if (value) SetStartup(StartupMode.Off); } }
		public bool StartupNormal { get => S.StartupMode == StartupMode.Normal; set { if (value) SetStartup(StartupMode.Normal); } }
		public bool StartupTray { get => S.StartupMode == StartupMode.Tray; set { if (value) SetStartup(StartupMode.Tray); } }

		private void SetStartup(StartupMode mode)
		{
			if (S.StartupMode == mode) return;

			S.StartupMode = mode;
			_settings.Save();
			StartupHelper.Apply(mode);

			OnPropertyChanged(nameof(StartupOff));
			OnPropertyChanged(nameof(StartupNormal));
			OnPropertyChanged(nameof(StartupTray));
		}

		public bool CloseToTray
		{
			get => S.CloseToTray;
			set
			{
				if (S.CloseToTray == value) return;
				S.CloseToTray = value;
				_settings.Save();
				OnPropertyChanged();
			}
		}

		public bool MinimizeToTray
		{
			get => S.MinimizeToTray;
			set
			{
				if (S.MinimizeToTray == value) return;
				S.MinimizeToTray = value;
				_settings.Save();
				OnPropertyChanged();
			}
		}

		public bool PlayKeepOpen { get => S.PlayWindowBehavior == GamePlayWindowBehavior.KeepOpen; set { if (value) SetPlayBehavior(GamePlayWindowBehavior.KeepOpen); } }
		public bool PlayHideToTray { get => S.PlayWindowBehavior == GamePlayWindowBehavior.HideToTray; set { if (value) SetPlayBehavior(GamePlayWindowBehavior.HideToTray); } }
		public bool PlayHideAndRestore { get => S.PlayWindowBehavior == GamePlayWindowBehavior.HideAndRestore; set { if (value) SetPlayBehavior(GamePlayWindowBehavior.HideAndRestore); } }

		private void SetPlayBehavior(GamePlayWindowBehavior behavior)
		{
			if (S.PlayWindowBehavior == behavior) return;

			S.PlayWindowBehavior = behavior;
			_settings.Save();

			OnPropertyChanged(nameof(PlayKeepOpen));
			OnPropertyChanged(nameof(PlayHideToTray));
			OnPropertyChanged(nameof(PlayHideAndRestore));
		}

		public bool ScanOnStartup
		{
			get => S.ScanOnStartup;
			set
			{
				if (S.ScanOnStartup == value) return;
				S.ScanOnStartup = value;
				_settings.Save();
				OnPropertyChanged();
			}
		}

		public bool PageHome { get => IsPage("Home"); set { if (value) SetPage("Home"); } }
		public bool PageLibrary { get => IsPage("Library"); set { if (value) SetPage("Library"); } }
		public bool PageStatistics { get => IsPage("Statistics"); set { if (value) SetPage("Statistics"); } }

		private bool IsPage(string name) => string.Equals(S.DefaultPage, name, StringComparison.OrdinalIgnoreCase);

		private void SetPage(string name)
		{
			if (IsPage(name)) return;

			S.DefaultPage = name;
			_settings.Save();

			OnPropertyChanged(nameof(PageHome));
			OnPropertyChanged(nameof(PageLibrary));
			OnPropertyChanged(nameof(PageStatistics));
		}

		// -------------------------------------------------------------------
		// KÖNYVTÁR (custom mappák)
		// -------------------------------------------------------------------

		public bool HasNoFolders => CustomGameFolders.Count == 0;

		private void ReloadFolders()
		{
			CustomGameFolders.Clear();
			foreach (var folder in S.CustomGameFolders)
				CustomGameFolders.Add(folder);
		}

		private void PersistFolders()
		{
			S.CustomGameFolders = CustomGameFolders.ToList();
			_settings.Save();
		}

		[RelayCommand]
		private async Task AddFolder()
		{
			var dialog = new Microsoft.Win32.OpenFolderDialog
			{
				Title = "Select a folder to scan for games"
			};

			if (dialog.ShowDialog() != true) return;

			string folder = dialog.FolderName;
			if (CustomGameFolders.Contains(folder, StringComparer.OrdinalIgnoreCase)) return;

			CustomGameFolders.Add(folder);
			PersistFolders();
			_installWatcher.WatchCustomFolder(folder);

			await RunWithProgressAsync(progress =>
				_gameService.DeepScanAndMergeAsync(new[] { folder }, progress));

			S.CustomFolderLastScanUtc[folder] = DateTime.UtcNow;
			_settings.Save();
		}

		[RelayCommand]
		private void RemoveFolder(string? folder)
		{
			if (string.IsNullOrEmpty(folder)) return;

			S.CustomFolderLastScanUtc.Remove(folder);
			CustomGameFolders.Remove(folder);
			PersistFolders();
		}

		[RelayCommand]
		private Task RescanLibrary() => RescanAsync();

		private async Task RescanAsync()
		{
			var folders = CustomGameFolders.ToList();

			await RunWithProgressAsync(async progress =>
			{
				await _gameService.ScanAndMergeAsync(progress);

				if (folders.Count > 0)
					await _gameService.DeepScanAndMergeAsync(folders, progress);

				_gameService.MarkMissingGamesAsDeleted();
			});

			foreach (var folder in folders)
				S.CustomFolderLastScanUtc[folder] = DateTime.UtcNow;
			_settings.Save();
		}

		private static async Task RunWithProgressAsync(Func<IProgress<string>, Task> work)
		{
			var window = new ScanProgressWindow();
			window.Show();
			try
			{
				await work(window);
			}
			finally
			{
				// Hiba esetén sem maradhat nyitva a haladásjelző ablak.
				window.Close();
			}
		}

		// -------------------------------------------------------------------
		// ADATOK
		// -------------------------------------------------------------------

		[RelayCommand]
		private void OpenGameDataEditor()
		{
			var editor = new GameDataEditorWindow();
			if (Application.Current.MainWindow is { IsVisible: true } owner)
				editor.Owner = owner;
			editor.ShowDialog();
		}

		[RelayCommand]
		private void ExportBackup()
		{
			var dialog = new Microsoft.Win32.SaveFileDialog
			{
				Title = "Export library backup",
				FileName = $"LaunchPad-Games-{DateTime.Now:yyyyMMdd}.json",
				Filter = "JSON files (*.json)|*.json"
			};

			if (dialog.ShowDialog() != true) return;

			try
			{
				_gameService.Save();
				File.Copy(_storage.GamesFilePath, dialog.FileName, overwrite: true);
			}
			catch (Exception ex)
			{
				Warn($"The backup could not be saved:\n{ex.Message}");
			}
		}

		[RelayCommand]
		private void ImportBackup()
		{
			var dialog = new Microsoft.Win32.OpenFileDialog
			{
				Title = "Import library backup",
				Filter = "JSON files (*.json)|*.json",
				CheckFileExists = true
			};

			if (dialog.ShowDialog() != true) return;

			List<Game> games;
			try
			{
				games = _storage.LoadGamesFrom(dialog.FileName);
			}
			catch (Exception ex)
			{
				Warn($"That file is not a valid LaunchPad library:\n{ex.Message}");
				return;
			}

			if (!Confirm($"Replace your current library with the {games.Count} game(s) from this file?\n\nThe current library will be overwritten."))
				return;

			_gameService.ReplaceAllGames(games);
			_gameService.MarkMissingGamesAsDeleted();
		}

		[RelayCommand]
		private void OpenDataFolder()
		{
			try
			{
				Directory.CreateDirectory(_storage.DataFolderPath);
				Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_storage.DataFolderPath}\"") { UseShellExecute = true });
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"[Settings] OpenDataFolder hiba: {ex.Message}");
			}
		}

		[RelayCommand]
		private async Task ResetLibrary()
		{
			if (!Confirm(
				"This deletes ALL games, playtime, sessions and favourites (Games.json) and then scans your launchers again.\n\n" +
				"Consider exporting a backup first. Continue?"))
				return;

			_gameService.ReplaceAllGames(Array.Empty<Game>());

			// A kizárt útvonalak a törölt rekordokhoz tartoztak: nélkülük a scan mindent újra megtalálhat.
			S.ExcludedGamePaths.Clear();
			S.CustomFolderLastScanUtc.Clear();
			_settings.Save();

			await RescanAsync();
		}

		[RelayCommand]
		private void RestoreDefaults()
		{
			if (!Confirm("Restore all settings to their defaults?\n\nTheme, font, startup and window behavior will be reset. Your games and custom folders stay."))
				return;

			_settings.ResetToDefaults();

			BuildFonts();
			ThemePicker.Rebuild();
			ReloadFolders();
			OnPropertyChanged(string.Empty);   // minden kötés frissül
		}

		// -------------------------------------------------------------------
		// INFÓ
		// -------------------------------------------------------------------

		public string VersionText =>
			$"LaunchPad v{_updates.CurrentVersionText}";

		public string DataFolderPath => _storage.DataFolderPath;

		// -------------------------------------------------------------------
		// FRISSÍTÉSEK
		// -------------------------------------------------------------------

		public bool AutoCheckForUpdates
		{
			get => S.AutoCheckForUpdates;
			set
			{
				if (S.AutoCheckForUpdates == value) return;
				S.AutoCheckForUpdates = value;
				_settings.Save();
				OnPropertyChanged();
			}
		}

		public string UpdateStatusText => _updates.StatusText;

		public string UpdateButtonText => _updates.State switch
		{
			UpdateState.ReadyToRestart => "Restart & update",
			UpdateState.Checking => "Checking...",
			UpdateState.Downloading => "Downloading...",
			_ => "Check for updates",
		};

		private bool CanRunUpdateAction() => _updates.State is not
			(UpdateState.Checking or UpdateState.Downloading or UpdateState.NotInstalled or UpdateState.NotConfigured);

		[RelayCommand(CanExecute = nameof(CanRunUpdateAction))]
		private async Task UpdateAction()
		{
			if (_updates.State == UpdateState.ReadyToRestart)
			{
				_updates.ApplyAndRestart();
				return;
			}

			await _updates.CheckAsync();
		}

		private void OnUpdatesChanged(object? sender, PropertyChangedEventArgs e)
		{
			OnPropertyChanged(nameof(UpdateStatusText));
			OnPropertyChanged(nameof(UpdateButtonText));
			UpdateActionCommand.NotifyCanExecuteChanged();
		}

		private static bool Confirm(string text) =>
			MessageBox.Show(Application.Current.MainWindow, text, "LaunchPad",
				MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

		private static void Warn(string text) =>
			MessageBox.Show(Application.Current.MainWindow, text, "LaunchPad",
				MessageBoxButton.OK, MessageBoxImage.Warning);
	}
}
